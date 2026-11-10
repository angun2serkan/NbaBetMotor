using System.Data;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Models;

internal sealed class SecondHalfMinutesActualsReader(NbaDbContext db, SecondHalfMinutesHalftimeReader halftime)
    : ISecondHalfMinutesActualsReader
{
    private const short Third = 3;
    private const short Fourth = 4;
    private const int QuarterSeconds = 720;
    private const int TeamQuarterSeconds = QuarterSeconds * 5;
    private const int BasketballReferenceTolerance = 10;
    private const string Valid = "valid";
    private const string Missing = "missing";
    private const string Played = "played";
    private const string AppearedZero = "appeared_zero";
    private const string DidNotPlay = "did_not_play";

    public Task<SecondHalfMinutesActuals> ReadAsync(long gameId, long datasetId, string expectedManifestHash,
        CancellationToken cancellationToken) => ReadAsync(gameId, datasetId, expectedManifestHash, null, cancellationToken);

    public Task<SecondHalfMinutesActuals> ReadForReplayAsync(SecondHalfMinutesHalftimeInput frozenInput,
        CancellationToken cancellationToken) =>
        ReadAsync(frozenInput.GameId, frozenInput.DatasetId, frozenInput.ManifestHash, frozenInput, cancellationToken);

    private async Task<SecondHalfMinutesActuals> ReadAsync(long gameId, long datasetId, string expectedManifestHash,
        SecondHalfMinutesHalftimeInput? frozenInput, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var binding = await SecondHalfMinutesGameBinding.ReadForActualsAsync(db, gameId, datasetId,
            expectedManifestHash, cancellationToken);
        if (frozenInput is not null && binding.Cutoff != frozenInput.GameDate)
            throw new HistoricalReadConflictException("historical_game_date_mismatch", "Gerçekleşen sürelerin maç tarihi sabit devre girdisiyle eşleşmiyor.");

        var reasons = new SortedSet<string>(StringComparer.Ordinal);
        if (binding.CurrentReviewExcluded) reasons.Add("open_review");
        if (binding.FrozenReviewExcluded) reasons.Add("frozen_review_exclusion");
        if (reasons.Count > 0)
            return new(gameId, binding.Cutoff, datasetId, expectedManifestHash, "review_excluded", reasons.ToArray(), []);

        var teams = await (from gameTeam in db.GameTeams.AsNoTracking()
            join team in db.TeamSeasons.AsNoTracking() on gameTeam.TeamSeasonId equals team.TeamSeasonId
            where gameTeam.GameId == gameId
            orderby gameTeam.Side
            select new TeamSource(team.TeamSeasonId, team.BrefCode, team.Name, gameTeam.Side))
            .ToArrayAsync(cancellationToken);
        if (!teams.Select(t => t.Side).SequenceEqual(new[] { GameSides.Away, GameSides.Home }))
            return new(gameId, binding.Cutoff, datasetId, expectedManifestHash, Missing, ["actuals_teams_missing"], []);

        var firstHalf = frozenInput?.Teams;
        if (firstHalf is not null && !firstHalf.Select(t => (t.TeamSeasonId, t.Side)).SequenceEqual(teams.Select(t => (t.Id, t.Side))))
            throw new HistoricalReadConflictException("historical_replay_teams_mismatch", "Gerçekleşen sürelerin takımları sabit devre girdisiyle eşleşmiyor.");
        if (frozenInput is null)
        {
            // Standalone actuals still determine membership before reading any Q3/Q4 data.
            try
            {
                firstHalf = await halftime.ReadFirstHalfAsync(gameId, binding, [], cancellationToken);
            }
            catch (HistoricalReadConflictException e) when (e.Code == "historical_halftime_player_team_conflict")
            {
                reasons.Add("candidate_roster_unavailable");
            }
        }

        var scopes = await db.GameScopes.AsNoTracking()
            .Where(s => s.GameId == gameId && (s.ScopeNo == Third || s.ScopeNo == Fourth))
            .ToDictionaryAsync(s => s.ScopeNo, s => s.DurationSeconds, cancellationToken);
        var coverage = await db.BoxScoreCoverage.AsNoTracking()
            .Where(c => c.GameId == gameId && (c.ScopeNo == Third || c.ScopeNo == Fourth)
                && c.Dataset == BoxScoreDatasets.PlayerBasic)
            .Select(c => new Coverage(c.TeamSeasonId, c.ScopeNo, c.State, db.SourceSnapshots
                .Where(s => s.SnapshotId == c.SourceSnapshotId).Select(s => s.Provider).FirstOrDefault()))
            .ToDictionaryAsync(c => (c.TeamId, c.Quarter), cancellationToken);
        var periods = await (from row in db.PlayerBoxScores.AsNoTracking()
            join snapshot in db.SourceSnapshots.AsNoTracking() on row.SourceSnapshotId equals snapshot.SnapshotId
            where row.GameId == gameId && (row.ScopeNo == Third || row.ScopeNo == Fourth)
            select new PeriodRow(row.TeamSeasonId, row.PlayerId, row.ScopeNo, row.ParticipatedInScope,
                row.SecondsPlayed, snapshot.Provider)).TagWith("SecondHalfMinutes/actualRegulationSecondHalf")
            .ToArrayAsync(cancellationToken);
        var roster = await (from member in db.GamePlayers.AsNoTracking()
            join player in db.Players.AsNoTracking() on member.PlayerId equals player.PlayerId
            where member.GameId == gameId
            select new RosterMember(member.TeamSeasonId, member.PlayerId, player.FullName, member.ParticipationStatus))
            .ToArrayAsync(cancellationToken);

        var rowsByTeam = periods.ToLookup(p => p.TeamId);
        var rosterByTeam = roster.ToLookup(p => p.TeamId);
        var results = teams.Select(team =>
        {
            var halftimePlayers = firstHalf?.Single(t => t.TeamSeasonId == team.Id).Players;
            var candidates = halftimePlayers?.Where(p => p.IsCandidate).ToDictionary(p => p.PlayerId, p => p.Name);
            var observedInFirstHalf = halftimePlayers?.Where(p => p.Played == true).Select(p => p.PlayerId).ToHashSet();
            var members = rosterByTeam[team.Id].ToDictionary(p => p.PlayerId);
            var rows = rowsByTeam[team.Id].ToDictionary(p => (p.PlayerId, p.Quarter));
            var third = ReadQuarter(Third, scopes, coverage.GetValueOrDefault((team.Id, Third)), members,
                rowsByTeam[team.Id].Where(p => p.Quarter == Third).ToArray());
            var fourth = ReadQuarter(Fourth, scopes, coverage.GetValueOrDefault((team.Id, Fourth)), members,
                rowsByTeam[team.Id].Where(p => p.Quarter == Fourth).ToArray());

            // Actual participants are kept even when their team/player pair was absent from the candidate roster.
            var playerIds = rows.Values.Where(p => p.Participated == true).Select(p => p.PlayerId)
                .Concat(candidates?.Keys.AsEnumerable() ?? []).Distinct().Order();
            var players = playerIds.Select(id =>
            {
                var member = members.GetValueOrDefault(id);
                var confirmedNonparticipant = KnownNonparticipant(member) && observedInFirstHalf?.Contains(id) == false;
                var q3 = PlayerQuarter(third, rows.GetValueOrDefault((id, Third)), confirmedNonparticipant);
                var q4 = PlayerQuarter(fourth, rows.GetValueOrDefault((id, Fourth)), confirmedNonparticipant);
                var total = q3.SecondsPlayed + q4.SecondsPlayed;
                return new SecondHalfMinutesActualsPlayer(id, member?.Name ?? candidates![id], candidates?.ContainsKey(id),
                    q3, q4, total, PlayerStatus(total, Appeared(q3.Status) || Appeared(q4.Status)));
            }).ToArray();
            var outside = players.Where(p => p.IsCandidate == false && Appeared(p.Status)).ToArray();
            var canCountOutside = candidates is not null && third.Status == Valid && fourth.Status == Valid;
            return new SecondHalfMinutesActualsTeam(team.Id, team.Code, team.Name, team.Side, [third, fourth], players,
                canCountOutside ? outside.Length : null, canCountOutside ? outside.Sum(p => p.SecondsPlayed) : null);
        }).ToArray();

        var quarterReasons = results.SelectMany(t => t.Quarters).SelectMany(q => q.ReasonCodes).ToArray();
        reasons.UnionWith(quarterReasons);
        var missingPlayer = results.Any(t => t.Quarters.All(q => q.Status == Valid) && t.Players.Any(p => p.Status == Missing));
        if (missingPlayer) reasons.Add("missing_player_actuals");
        await transaction.CommitAsync(cancellationToken);
        return new(gameId, binding.Cutoff, datasetId, expectedManifestHash,
            quarterReasons.Length > 0 || missingPlayer ? Missing : Valid, reasons.ToArray(), results);
    }

    private static SecondHalfMinutesActualsQuarter ReadQuarter(short quarter, IReadOnlyDictionary<short, int?> scopes,
        Coverage? coverage, IReadOnlyDictionary<long, RosterMember> members, PeriodRow[] rows)
    {
        if (!scopes.TryGetValue(quarter, out var duration))
            return new(quarter, Missing, null, null, ["missing_quarter_scope"]);
        if (duration != QuarterSeconds)
            return new(quarter, Missing, null, null, ["invalid_quarter_duration"]);
        if (coverage?.State != BoxScoreCoverageStates.Available)
            return new(quarter, Missing, null, null, ["player_coverage_missing"]);

        var appearances = rows.Where(p => p.Participated == true).ToArray();
        var idsWithRows = rows.Select(p => p.PlayerId).ToHashSet();
        if (appearances.Length < 5 || rows.Any(p => p.Participated is null || p.Participated == false && p.Seconds is > 0)
            || appearances.Any(p => p.Seconds is not (>= 0 and <= QuarterSeconds) || KnownNonparticipant(members[p.PlayerId]))
            || members.Values.Any(p => p.Status == ParticipationStatuses.Played && !idsWithRows.Contains(p.PlayerId)))
            return new(quarter, Missing, null, null, ["invalid_player_rows"]);

        var seconds = appearances.Sum(p => p.Seconds.GetValueOrDefault());
        var delta = seconds - TeamQuarterSeconds;
        if (coverage.Provider != SourceProviders.BasketballReference || rows.Any(p => p.Provider != coverage.Provider))
            return new(quarter, Missing, seconds, delta, ["unsupported_h2_source"]);
        if (Math.Abs(delta) > BasketballReferenceTolerance)
            return new(quarter, Missing, seconds, delta, ["h2_seconds_outside_tolerance"]);
        return new(quarter, Valid, seconds, delta, []);
    }

    private static SecondHalfMinutesPlayerQuarter PlayerQuarter(SecondHalfMinutesActualsQuarter quarter,
        PeriodRow? row, bool confirmedNonparticipant)
    {
        if (quarter.Status != Valid) return new(null, Missing);
        if (row?.Participated == true) return new(row.Seconds, PlayerStatus(row.Seconds, appeared: true));
        return row?.Participated == false || confirmedNonparticipant ? new(0, DidNotPlay) : new(null, Missing);
    }

    private static string PlayerStatus(int? seconds, bool appeared) => seconds switch
    {
        null => Missing,
        > 0 => Played,
        _ => appeared ? AppearedZero : DidNotPlay
    };

    private static bool Appeared(string status) => status is Played or AppearedZero;

    private static bool KnownNonparticipant(RosterMember? member) =>
        member?.Status is ParticipationStatuses.Dnp or ParticipationStatuses.Dnd or ParticipationStatuses.Inactive;

    private sealed record TeamSource(long Id, string? Code, string Name, string Side);
    private sealed record Coverage(long TeamId, short Quarter, string State, string? Provider);
    private sealed record PeriodRow(long TeamId, long PlayerId, short Quarter, bool? Participated, int? Seconds, string Provider);
    private sealed record RosterMember(long TeamId, long PlayerId, string Name, string Status);
}
