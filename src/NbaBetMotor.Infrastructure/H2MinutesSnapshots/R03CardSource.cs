using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.PlayerCards;

namespace NbaBetMotor.Infrastructure.H2MinutesSnapshots;

/// <summary>A season reader pins publications once. The cutoff is the NBA game date, exclusive.</summary>
public sealed partial class R03CardSource
{
    private sealed record AnnualReference(long PublicationId, long? CardId, string Hash, SeasonCardResult Value, R03CardWindow Summary);
    private sealed record Dataset(long Id, long SourceId, long SnapshotId, string Manifest, string Profile, long ReferencePublicationId);
    private sealed class PlayerHistory(PlayerCardPrefix prefix)
    {
        public PlayerCardPrefix Prefix { get; } = prefix;
        public DateOnly ReadThroughExclusive { get; set; } = DateOnly.MinValue;
        public string RowDigest { get; set; } = "";
    }

    private readonly NbaDbContext db;
    private readonly int year;
    private readonly Dataset? dataset;
    private readonly long? snapshotId;
    private readonly HashSet<long> excluded;
    private readonly IReadOnlyDictionary<long, DateOnly> eligibleDates;
    private readonly Dictionary<long, DateOnly> dirtyAfter;
    private readonly Dictionary<long, AnnualReference> annuals;
    private readonly Dictionary<long, PlayerHistory> histories = [];
    private readonly Dictionary<long, DateOnly> firstObserved;
    private readonly HashSet<long> missingFrozenGames;

    private R03CardSource(NbaDbContext db, int year, Dataset? dataset, long? snapshotId,
        HashSet<long> excluded, IReadOnlyDictionary<long, DateOnly> eligibleDates, Dictionary<long, DateOnly> dirtyAfter,
        Dictionary<long, AnnualReference> annuals, Dictionary<long, DateOnly> firstObserved, HashSet<long> missingFrozenGames)
    {
        this.db = db;
        this.year = year;
        this.dataset = dataset;
        this.snapshotId = snapshotId;
        this.excluded = excluded;
        this.eligibleDates = eligibleDates;
        this.dirtyAfter = dirtyAfter;
        this.annuals = annuals;
        this.firstObserved = firstObserved;
        this.missingFrozenGames = missingFrozenGames;
    }

    public static async Task<R03CardSource> LoadAsync(NbaDbContext db, int seasonEndYear,
        IReadOnlyCollection<long> excludedGameIds, CancellationToken ct = default)
    {
        var excluded = excludedGameIds.Concat(await db.DataReviewCases.AsNoTracking()
            .Where(r => r.IsCurrent && r.Status != "approved").Select(r => r.GameId).Distinct().ToArrayAsync(ct)).ToHashSet();
        var seasonGames = await (from g in db.Games.AsNoTracking() join s in db.Seasons on g.SeasonId equals s.SeasonId
            where s.EndYear == seasonEndYear && g.Status == "final" && g.CountsTowardRegularSeason && g.GameType == "regular_season"
            select new { g.GameId, g.GameDate }).ToDictionaryAsync(g => g.GameId, g => g.GameDate, ct);
        var eligible = seasonGames.Keys.Except(excluded).ToHashSet();
        var ids = eligible.ToArray();
        var roster = await db.GamePlayers.AsNoTracking().Where(p => ids.Contains(p.GameId))
            .Select(p => new { p.PlayerId, p.GameId }).ToArrayAsync(ct);
        var first = roster.GroupBy(p => p.PlayerId).ToDictionary(g => g.Key, g => g.Min(p => seasonGames[p.GameId]));
        var selected = await (from d in db.HistoricalPlayerDatasets.AsNoTracking()
            join s in db.HistoricalCardSources on d.SourceId equals s.SourceId
            join p in db.CardProfiles on d.ProfileId equals p.ProfileId
            where d.SeasonEndYear == seasonEndYear && d.Status == "published" && d.ManifestHash != null
                && s.SeasonEndYear == seasonEndYear && s.Status == "ready" && s.ExclusionPolicy == HistoricalExclusionPolicy.Full
                && p.CalculatorVersion == CardCalculationProfile.CalculatorVersion
            orderby d.PublishedAt descending, d.DatasetId descending
            select new Dataset(d.DatasetId, d.SourceId, s.SnapshotId, d.ManifestHash!, p.Version, d.ReferencePublicationId))
            .FirstOrDefaultAsync(ct);
        if (selected is not null && !CardCalculationProfile.IsSupportedDailyVersion(selected.Profile)) selected = null;
        long? snapshotId = selected?.SnapshotId ?? await FullAnnualPublications(db, seasonEndYear)
            .Select(p => (long?)p.SnapshotId).FirstOrDefaultAsync(ct);
        var frozenGames = snapshotId.HasValue
            ? await db.CardInputRows.AsNoTracking().Where(r => r.SnapshotId == snapshotId.Value)
                .GroupBy(r => new { r.GameId, r.GameDate }).Select(g => new { g.Key.GameId, g.Key.GameDate })
                .ToArrayAsync(ct) : [];
        var frozenGameDates = frozenGames.ToLookup(r => r.GameId, r => r.GameDate);
        var missingFrozenGames = eligible.Where(id => !frozenGameDates[id].SequenceEqual([seasonGames[id]])).ToHashSet();
        var dirty = new Dictionary<long, DateOnly>();
        if (selected is not null)
        {
            var sourceGames = await db.HistoricalCardSourceGames.AsNoTracking().Where(g => g.SourceId == selected.SourceId)
                .Select(g => new { g.GameId, g.GameDate, g.IsExcluded, g.RosterPlayerIds }).ToArrayAsync(ct);
            var included = sourceGames.Where(g => !g.IsExcluded).ToDictionary(g => g.GameId);
            var canonicalRosters = roster.ToLookup(r => r.GameId, r => r.PlayerId);
            var mismatched = eligible.Where(id => missingFrozenGames.Contains(id) || !included.TryGetValue(id, out var g)
                || g.GameDate != seasonGames[id] || !canonicalRosters[id].Order().SequenceEqual(g.RosterPlayerIds.Order())).ToHashSet();
            missingFrozenGames.UnionWith(mismatched);
            foreach (var g in included.Values.Where(g => !eligible.Contains(g.GameId) || mismatched.Contains(g.GameId)))
                foreach (var pid in g.RosterPlayerIds) MarkDirty(pid, g.GameDate);
            foreach (var row in roster.Where(row => mismatched.Contains(row.GameId))) MarkDirty(row.PlayerId, seasonGames[row.GameId]);

            void MarkDirty(long pid, DateOnly date)
            {
                if (!dirty.TryGetValue(pid, out var existing) || date < existing) dirty[pid] = date;
            }
        }
        var annuals = await LoadAnnualsAsync(db, seasonEndYear - 1, selected?.ReferencePublicationId, excluded, ct);
        return new(db, seasonEndYear, selected, snapshotId, excluded,
            seasonGames.Where(p => eligible.Contains(p.Key)).ToDictionary(), dirty, annuals, first,
            missingFrozenGames);
    }

    private static IOrderedQueryable<CardPublicationRecord> FullAnnualPublications(NbaDbContext db, int year) =>
        db.CardPublications.AsNoTracking().Where(p => p.SeasonEndYear == year && p.Kind == "annual"
            && p.Status == "published" && p.PublicationScope == "full").OrderByDescending(p => p.PublishedAt)
            .ThenByDescending(p => p.PublicationId);

    public async Task<IReadOnlyDictionary<long, R03CardInput>> ReadDayAsync(DateOnly cutoff,
        IReadOnlyCollection<long> playerIds, CancellationToken ct = default)
    {
        if (cutoff < new DateOnly(year - 1, 10, 1) || cutoff >= new DateOnly(year, 10, 1))
            throw new ArgumentOutOfRangeException(nameof(cutoff));
        var ids = playerIds.Distinct().Order().ToArray();
        var publishedIds = ids.Where(id => !dirtyAfter.TryGetValue(id, out var date) || date >= cutoff).ToArray();
        var result = await PublishedAsync(cutoff, publishedIds, ct);
        var missing = ids.Where(id => !result.ContainsKey(id)).ToArray();
        var withHistory = missing.Where(id => firstObserved.TryGetValue(id, out var date) && date < cutoff).ToArray();
        if (withHistory.Length > 0) await AdvanceAsync(cutoff, withHistory, ct);
        foreach (var id in missing)
        {
            annuals.TryGetValue(id, out var annual);
            var hasHistory = firstObserved.TryGetValue(id, out var first) && first < cutoff;
            var state = hasHistory ? histories[id].Prefix.At(cutoff)
                : new PlayerCardPrefix(id, year, annual?.Value).At(cutoff);
            if (hasHistory && state.SeasonToDate.GamesObserved == 0)
                throw new InvalidDataException($"Eligible history missing for player {id} at {cutoff}.");
            var source = hasHistory ? "derived_prior_games" : annual is null ? "no_prior_history" : "previous_annual_only";
            var windows = new[] { Window(state.SeasonToDate) }.Concat(Sizes.Skip(1).Select(size => Window(state.Windows[size]))).ToArray();
            var hash = CardStorageJson.Hash(new { id, year, cutoff, source, state.ProfileVersion,
                annual = annual?.Hash, prefix = hasHistory ? histories[id].RowDigest : "" });
            result.Add(id, new(source, cutoff, state.ProfileVersion, hasHistory ? snapshotId : null, null, null,
                null, hash, annual?.PublicationId, annual?.CardId, annual?.Hash, annual?.Summary, windows, state.Status));
        }
        return result;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed class FrozenObservation
    {
        public long GameId { get; set; }
        public long PlayerId { get; set; }
        public DateOnly GameDate { get; set; }
        public string InputJson { get; set; } = "";
        public string ProvenanceJson { get; set; } = "";
        public string RowHash { get; set; } = "";
    }

    private async Task AdvanceAsync(DateOnly cutoff, long[] ids, CancellationToken ct)
    {
        foreach (var id in ids)
            if (!histories.TryGetValue(id, out var history) || history.ReadThroughExclusive > cutoff)
                histories[id] = new(new(id, year, annuals.GetValueOrDefault(id)?.Value));
        var min = ids.Min(id => histories[id].ReadThroughExclusive);
        if (min == cutoff) return;
        var rows = new List<(CardGameInput Game, string Hash)>();
        if (snapshotId is { } snapshot)
        {
            var dates = ids.Select(id => histories[id].ReadThroughExclusive).ToArray();
            var frozen = await db.Database.SqlQuery<FrozenObservation>($"""
                SELECT r.game_id AS "GameId", r.player_id AS "PlayerId", r.game_date AS "GameDate",
                  r.input_json::text AS "InputJson", r.provenance_json::text AS "ProvenanceJson", r.row_hash AS "RowHash"
                FROM ml.card_input_rows r JOIN unnest({ids}, {dates}) AS wanted(player_id, start_date)
                  ON r.player_id = wanted.player_id AND r.game_date >= wanted.start_date
                WHERE r.snapshot_id = {snapshot} AND r.game_date < {cutoff}
                """).ToArrayAsync(ct);
            foreach (var r in frozen.Where(r => eligibleDates.ContainsKey(r.GameId) && !missingFrozenGames.Contains(r.GameId)))
            {
                var input = CardStorageJson.Canonicalize(r.InputJson);
                var provenance = CardStorageJson.Canonicalize(r.ProvenanceJson);
                if (CardStorageJson.Hash(new { input, provenance }) != r.RowHash)
                    throw new InvalidDataException("Frozen card input digest mismatch.");
                var g = JsonSerializer.Deserialize<CardGameInput>(input, Json) ?? throw new InvalidDataException("Empty card observation.");
                if (g.PlayerId != r.PlayerId || g.GameId != r.GameId || g.GameDate != r.GameDate || eligibleDates[g.GameId] != g.GameDate)
                    throw new InvalidDataException("Frozen card observation identity mismatch.");
                rows.Add((g, r.RowHash));
            }
        }
        if (missingFrozenGames.Count > 0)
        {
            var current = await new CardInputReader(db, TimeProvider.System).ReadAsync(new("daily", year, cutoff,
                ids, ReviewPolicy: "exclude_pending_reviews_v1"), ct);
            foreach (var g in current.Rows.Select(row => row.Game).Where(g => missingFrozenGames.Contains(g.GameId)
                && !excluded.Contains(g.GameId) && histories[g.PlayerId].ReadThroughExclusive <= g.GameDate))
                rows.Add((g, CardStorageJson.Hash(g)));
        }
        var byPlayer = rows.ToLookup(r => r.Game.PlayerId);
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            var history = histories[id];
            var additions = byPlayer[id].OrderBy(r => r.Game.GameDate).ThenByDescending(r => r.Game.GameId).ToArray();
            history.Prefix.Append(additions.Select(r => r.Game));
            foreach (var row in additions) history.RowDigest = CardStorageJson.HashText(history.RowDigest + row.Hash);
            history.ReadThroughExclusive = cutoff;
        }
    }
}
