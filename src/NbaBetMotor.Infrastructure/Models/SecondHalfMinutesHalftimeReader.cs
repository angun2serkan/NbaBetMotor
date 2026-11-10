using System.Data;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Models;

internal sealed class SecondHalfMinutesHalftimeReader(NbaDbContext db, ISecondHalfMinutesCardReader cards)
    : ISecondHalfMinutesHalftimeReader
{
    private static readonly short[] FirstHalf = [1, 2];

    public async Task<SecondHalfMinutesHalftimeInput> ReadAsync(long gameId, long datasetId, string expectedManifestHash,
        CancellationToken cancellationToken)
    {
        SecondHalfMinutesGameBinding binding;
        SecondHalfMinutesHalftimeTeam[] teams;
        // The pilot has archived box scores but no independently timed active-list feed.
        var warnings = new SortedSet<string>(StringComparer.Ordinal) { "timed_roster_unavailable" };
        await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken))
        {
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
            binding = await SecondHalfMinutesGameBinding.ReadAsync(db, gameId, datasetId, expectedManifestHash, cancellationToken);
            if (!CardCalculationProfile.IsSupportedDailyVersion(binding.ProfileVersion))
                throw new HistoricalReadConflictException("historical_card_profile_unsupported", "Bu kart profili süre modeli tarafından desteklenmiyor.");
            teams = await ReadFirstHalfAsync(gameId, binding, warnings, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        // Candidate membership is fixed before attaching the already-published pregame histories.
        var candidateIds = teams.SelectMany(team => team.Players).Where(player => player.IsCandidate)
            .Select(player => player.PlayerId).Order().ToArray();
        var byPlayer = new Dictionary<long, SecondHalfMinutesPlayerCard>();
        foreach (var ids in candidateIds.Chunk(ISecondHalfMinutesCardReader.MaxPlayerIds))
        {
            var batch = await cards.ReadAsync(gameId, datasetId, expectedManifestHash, ids, cancellationToken);
            foreach (var player in batch.Players) byPlayer.Add(player.PlayerId, player);
        }
        var withCards = teams.Select(team => team with
        {
            Players = team.Players.Select(player => player with { Card = byPlayer.GetValueOrDefault(player.PlayerId) }).ToArray()
        }).ToArray();

        var awayScore = HalfScore(teams.Single(t => t.Side == GameSides.Away));
        var homeScore = HalfScore(teams.Single(t => t.Side == GameSides.Home));
        return new(gameId, binding.Cutoff, binding.SeasonEndYear, datasetId, expectedManifestHash,
            binding.ReferencePublicationId, binding.ProfileVersion, awayScore, homeScore, homeScore - awayScore,
            withCards, warnings.ToArray());
    }

    internal async Task<SecondHalfMinutesHalftimeTeam[]> ReadFirstHalfAsync(long gameId, SecondHalfMinutesGameBinding binding,
        SortedSet<string> warnings, CancellationToken token)
    {
        var teams = await (from gameTeam in db.GameTeams.AsNoTracking()
            join team in db.TeamSeasons.AsNoTracking() on gameTeam.TeamSeasonId equals team.TeamSeasonId
            where gameTeam.GameId == gameId
            orderby gameTeam.Side
            select new TeamSource(team.TeamSeasonId, team.Name, gameTeam.Side)).ToArrayAsync(token);
        if (!teams.Select(t => t.Side).SequenceEqual(new[] { GameSides.Away, GameSides.Home }))
            throw new HistoricalReadConflictException("historical_halftime_teams_missing", "Maçın ev ve deplasman takımları doğrulanamadı.");

        // A synthetic nonappearance row can depend on the full-game result, so only positive Q1/Q2 evidence is read.
        var appearances = await db.PlayerBoxScores.AsNoTracking().Where(p => p.GameId == gameId
                && p.ScopeNo >= 1 && p.ScopeNo <= 2 && p.ParticipatedInScope == true)
            .Select(p => new Appearance(p.PlayerId, p.TeamSeasonId, p.ScopeNo, p.SecondsPlayed, p.Pts, p.Pf))
            .TagWith("SecondHalfMinutes/positiveFirstHalf").ToArrayAsync(token);
        var byPlayer = appearances.ToLookup(p => p.PlayerId);
        if (byPlayer.Any(rows => rows.Select(p => p.TeamSeasonId).Distinct().Count() != 1))
            throw new HistoricalReadConflictException("historical_halftime_player_team_conflict", "İlk yarı oyuncu kayıtlarında takım çelişkisi var.");

        // Scope 0 here identifies only the source of the roster table. No full-game box-score values are read.
        var coverage = await db.BoxScoreCoverage.AsNoTracking().Where(c => c.GameId == gameId
                && c.ScopeNo >= 0 && c.ScopeNo <= 2 && c.Dataset == BoxScoreDatasets.PlayerBasic)
            .Select(c => new Coverage(c.TeamSeasonId, c.ScopeNo, c.State, db.SourceSnapshots
                .Where(s => s.SnapshotId == c.SourceSnapshotId).Select(s => s.Provider).FirstOrDefault()))
            .ToDictionaryAsync(c => (c.TeamSeasonId, c.Quarter), token);
        var scores = await db.LineScores.AsNoTracking().Where(l => l.GameId == gameId && l.ScopeNo >= 1 && l.ScopeNo <= 2)
            .ToDictionaryAsync(l => (l.TeamSeasonId, l.ScopeNo), l => (int?)l.Pts, token);

        var frozenIds = await db.HistoricalCardSourceGames.AsNoTracking()
            .Where(g => g.SourceId == binding.SourceId && g.GameId == gameId).Select(g => g.RosterPlayerIds).SingleAsync(token);
        var archiveRows = await db.GamePlayers.AsNoTracking().Where(p => p.GameId == gameId)
            .Select(p => new { p.PlayerId, p.TeamSeasonId, p.IsStarter, p.StatusRaw }).ToArrayAsync(token);
        var archive = archiveRows.ToDictionary(p => p.PlayerId,
            p => new ArchivePlayer(p.PlayerId, p.TeamSeasonId, p.IsStarter, ArchiveUnavailable(p.StatusRaw)));
        var archiveVerified = archive.Keys.ToHashSet().SetEquals(frozenIds)
            && teams.All(team => coverage.GetValueOrDefault((team.Id, (short)0)) is
                { State: BoxScoreCoverageStates.Available, Provider: SourceProviders.BasketballReference }
                && archive.Values.Any(p => p.TeamSeasonId == team.Id))
            && appearances.All(p => archive.TryGetValue(p.PlayerId, out var member)
                && member.TeamSeasonId == p.TeamSeasonId && !member.Inactive);

        var roster = new List<RosterPlayer>();
        if (archiveVerified)
            roster.AddRange(archive.Values.Select(p => new RosterPlayer(p.PlayerId, p.TeamSeasonId, "archived_game_roster", p.Inactive)));
        else
        {
            warnings.Add("archive_roster_unverified");
            roster.AddRange(byPlayer.Select(rows => new RosterPlayer(rows.Key, rows.First().TeamSeasonId, "first_half_appearance", false)));
            var inferred = new List<RosterPlayer>();
            foreach (var team in teams)
            {
                var recent = await ReadRecentRosterAsync(team.Id, binding, token);
                if (recent.Length == 0) warnings.Add("recent_roster_unavailable");
                inferred.AddRange(recent.Where(id => !byPlayer.Contains(id))
                    .Select(id => new RosterPlayer(id, team.Id, "inferred_recent_roster", false)));
            }
            foreach (var rows in inferred.GroupBy(p => p.PlayerId))
            {
                if (rows.Count() == 1) roster.Add(rows.Single());
                else warnings.Add("ambiguous_inferred_team");
            }
        }

        var ids = roster.Select(p => p.PlayerId).ToArray();
        var names = await db.Players.AsNoTracking().Where(p => ids.Contains(p.PlayerId))
            .ToDictionaryAsync(p => p.PlayerId, p => p.FullName, token);
        return teams.Select(team =>
        {
            var quarters = FirstHalf.Select(q => Quarter(q, coverage.GetValueOrDefault((team.Id, q)),
                scores.GetValueOrDefault((team.Id, q)), appearances.Where(p => p.TeamSeasonId == team.Id && p.Quarter == q)))
                .ToArray();
            if (quarters.Any(q => !q.Complete)) warnings.Add("first_half_player_coverage_incomplete");
            if (quarters.Any(q => q.Points is null)) warnings.Add("first_half_score_incomplete");

            var starters = archiveVerified ? archive.Values.Where(p => p.TeamSeasonId == team.Id && p.Starter == true)
                .Select(p => p.PlayerId).ToHashSet() : [];
            var starterKnown = starters.Count == 5 && quarters[0].Complete
                && starters.All(id => byPlayer[id].Any(p => p.Quarter == 1));
            if (!starterKnown) warnings.Add("first_five_unverified");

            var players = roster.Where(p => p.TeamSeasonId == team.Id).OrderBy(p => p.PlayerId).Select(p =>
            {
                var first = PlayerQuarter(byPlayer[p.PlayerId].SingleOrDefault(a => a.Quarter == 1), quarters[0].Complete);
                var second = PlayerQuarter(byPlayer[p.PlayerId].SingleOrDefault(a => a.Quarter == 2), quarters[1].Complete);
                return new SecondHalfMinutesHalftimePlayer(p.PlayerId, names[p.PlayerId], !p.Inactive, p.Source,
                    p.Inactive ? "inactive" : byPlayer.Contains(p.PlayerId) ? "observed" : "unknown",
                    first.Played | second.Played, first.Seconds + second.Seconds, first.Points + second.Points,
                    first.Fouls + second.Fouls, starterKnown ? starters.Contains(p.PlayerId) : null, null);
            }).ToArray();
            return new SecondHalfMinutesHalftimeTeam(team.Id, team.Name, team.Side, quarters, players);
        }).ToArray();
    }

    private async Task<long[]> ReadRecentRosterAsync(long teamId, SecondHalfMinutesGameBinding binding, CancellationToken token)
    {
        var previous = await (from frozen in db.HistoricalCardSourceGames.AsNoTracking()
            join team in db.GameTeams.AsNoTracking() on frozen.GameId equals team.GameId
            join game in db.Games.AsNoTracking() on frozen.GameId equals game.GameId
            where frozen.SourceId == binding.SourceId && frozen.GameDate < binding.Cutoff && !frozen.IsExcluded
                && team.TeamSeasonId == teamId && frozen.GameDate == game.GameDate
                && !db.DataReviewCases.Any(r => r.GameId == frozen.GameId && r.IsCurrent && r.Status != "approved")
            orderby frozen.GameDate descending, frozen.GameId descending
            select new { frozen.GameId, frozen.RosterPlayerIds }).FirstOrDefaultAsync(token);
        if (previous is null) return [];
        return await db.GamePlayers.AsNoTracking().Where(p => p.GameId == previous.GameId && p.TeamSeasonId == teamId
                && previous.RosterPlayerIds.Contains(p.PlayerId)).Select(p => p.PlayerId).ToArrayAsync(token);
    }

    private static SecondHalfMinutesHalftimeQuarter Quarter(short number, Coverage? coverage, int? points,
        IEnumerable<Appearance> observed)
    {
        var rows = observed.ToArray();
        var tolerance = coverage?.Provider == SourceProviders.BasketballReference ? 10 : 0;
        var complete = coverage?.State == BoxScoreCoverageStates.Available && rows.Length >= 5
            && rows.All(p => p.Seconds is >= 0 and <= 720)
            && Math.Abs(rows.Sum(p => p.Seconds ?? 0) - 3600) <= tolerance;
        return new(number, points, coverage?.State ?? "missing", complete);
    }

    private static (bool? Played, int? Seconds, int? Points, int? Fouls) PlayerQuarter(Appearance? row, bool complete)
    {
        if (row is not null)
            return (true, row.Seconds is >= 0 and <= 720 ? row.Seconds : null, row.Points, row.Fouls);
        return complete ? (false, 0, 0, 0) : (null, null, null, null);
    }

    private static int? HalfScore(SecondHalfMinutesHalftimeTeam team) => team.Quarters[0].Points + team.Quarters[1].Points;

    // Only explicit BRef unavailability reasons affect eligibility. "Did Not Play" carries no such information.
    private static bool ArchiveUnavailable(string? reason) => reason is not null
        && (reason.Contains("Inactive", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("Did Not Dress", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("Not With Team", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("Suspended", StringComparison.OrdinalIgnoreCase));

    private sealed record TeamSource(long Id, string Name, string Side);
    private sealed record Coverage(long TeamSeasonId, short Quarter, string State, string? Provider);
    private sealed record Appearance(long PlayerId, long TeamSeasonId, short Quarter, int? Seconds, int? Points, int? Fouls);
    private sealed record ArchivePlayer(long PlayerId, long TeamSeasonId, bool? Starter, bool Inactive);
    private sealed record RosterPlayer(long PlayerId, long TeamSeasonId, string Source, bool Inactive);
}
