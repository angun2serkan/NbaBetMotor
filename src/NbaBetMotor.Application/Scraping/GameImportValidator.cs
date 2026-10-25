using System.Text.RegularExpressions;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Scraping;

/// <summary>
/// Checks incoming relationships and explicit coverage without changing parsed objects.
/// Numeric domains and foreign keys to master records are enforced by PostgreSQL.
/// </summary>
public static class GameImportValidator
{
    private static readonly string[] Datasets =
    [
        BoxScoreDatasets.TeamBasic, BoxScoreDatasets.PlayerBasic,
        BoxScoreDatasets.TeamAdvanced, BoxScoreDatasets.PlayerAdvanced, BoxScoreDatasets.LineScore
    ];

    internal static void ValidateContext(ScrapeRunContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Require(context.RunId > 0 && context.SeasonId > 0 && context.SeasonEndYear > 0,
            "Scrape context must identify an existing run and season.");
        Require(context.Mode is ScrapeRunModes.Historical or ScrapeRunModes.Daily or ScrapeRunModes.Manual,
            "Scrape context has an invalid mode.");
        Require(!string.IsNullOrWhiteSpace(context.ParserVersion), "Parser version is required.");
        Require(SourceProviders.IsAllowedForJob(context.Provider, ScrapeJobTypes.BoxScores), "Unknown box-score source provider.");
        Require(context.FromDate is null || context.ToDate is null || context.FromDate <= context.ToDate,
            "The requested date range is reversed.");
    }

    public static void Validate(ScrapeRunContext context, GameImportBatch batch)
    {
        ValidateContext(context);
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(batch.Game);
        ArgumentNullException.ThrowIfNull(batch.GameTeams);
        ArgumentNullException.ThrowIfNull(batch.GameScopes);
        ArgumentNullException.ThrowIfNull(batch.GamePlayers);
        ArgumentNullException.ThrowIfNull(batch.TeamBoxScores);
        ArgumentNullException.ThrowIfNull(batch.PlayerBoxScores);
        ArgumentNullException.ThrowIfNull(batch.TeamAdvanced);
        ArgumentNullException.ThrowIfNull(batch.PlayerAdvanced);
        ArgumentNullException.ThrowIfNull(batch.LineScores);
        ArgumentNullException.ThrowIfNull(batch.Coverage);

        var game = batch.Game;
        Require(game.GameId > 0 && game.SeasonId == context.SeasonId,
            "Import must reference an existing internal game ID in the requested season.");
        Require(batch.SourceSnapshotId > 0, "Source snapshot ID is required.");
        Require(game.GameType == GameTypes.RegularSeason && game.CountsTowardRegularSeason,
            "Only games classified as counting regular-season games can be imported.");
        Require(game.Status == GameStatuses.Final, "Only final games can replace box-score facts.");
        Require(batch.Provider == context.Provider, "Batch and run source providers must match.");
        if (batch.Provider == SourceProviders.BasketballReference)
            Require(game.BrefGameId is { Length: 12 } &&
                Regex.IsMatch(game.BrefGameId, "\\A[0-9]{9}[A-Z]{3}\\z", RegexOptions.CultureInvariant),
            "A final game must identify its Basketball Reference box score.");
        else
            Require(batch.SourceGameId is not null && Regex.IsMatch(batch.SourceGameId, "\\A002[0-9]{7}\\z", RegexOptions.CultureInvariant),
                "An NBA regular-season import requires its source game ID.");
        Require((context.FromDate is null || game.GameDate >= context.FromDate) &&
                (context.ToDate is null || game.GameDate <= context.ToDate),
            "Game date is outside the requested range.");

        var teams = ValidateTeams(batch);
        var scopes = ValidateScopes(batch);
        var players = ValidatePlayers(batch, teams);
        var coverage = ValidateCoverage(batch, teams, scopes);
        var factCounts = new Dictionary<(long Team, short Scope, string Dataset), int>();
        var teamBasicKeys = new HashSet<(long Team, short Scope)>();
        var playerBasicKeys = new HashSet<(long Player, short Scope)>();
        var teamAdvancedKeys = new HashSet<(long Team, short Scope)>();
        var playerAdvancedKeys = new HashSet<(long Player, short Scope)>();
        var lineKeys = new HashSet<(long Team, short Scope)>();

        foreach (var row in batch.TeamBoxScores)
        {
            ArgumentNullException.ThrowIfNull(row);
            ValidateTeamFact(row.GameId, row.TeamSeasonId, row.ScopeNo, row.SourceSnapshotId, batch, teams, scopes);
            Unique(teamBasicKeys, (row.TeamSeasonId, row.ScopeNo), "team basic fact");
            CountFact(factCounts, row.TeamSeasonId, row.ScopeNo, BoxScoreDatasets.TeamBasic);
        }

        foreach (var row in batch.PlayerBoxScores)
        {
            ArgumentNullException.ThrowIfNull(row);
            ValidateTeamFact(row.GameId, row.TeamSeasonId, row.ScopeNo, row.SourceSnapshotId, batch, teams, scopes);
            Require(players.TryGetValue(row.PlayerId, out var player) && player.TeamSeasonId == row.TeamSeasonId,
                "Player facts must reference the player's team in this game.");
            Unique(playerBasicKeys, (row.PlayerId, row.ScopeNo), "player basic fact");
            Require(player!.ParticipationStatus is not
                    (ParticipationStatuses.Dnp or ParticipationStatuses.Dnd or ParticipationStatuses.Inactive),
                "Non-playing players belong in game_players, without box-score facts.");
            if (row.ScopeNo == 0)
            {
                Require(row.ParticipatedInScope != false,
                    "A full-game player box-score row cannot explicitly mark non-participation.");
            }
            if (row.ParticipatedInScope == false)
            {
                int?[] counts =
                [
                    row.SecondsPlayed, row.Fgm, row.Fga, row.Fg3m, row.Fg3a, row.Ftm, row.Fta,
                    row.Orb, row.Drb, row.Trb, row.Ast, row.Stl, row.Blk, row.Tov, row.Pf, row.Pts
                ];
                Require(!counts.Any(count => count is > 0) &&
                        (row.PlusMinus is null or 0) && (row.GameScore is null or 0),
                    "An explicit period non-appearance cannot have playing time or nonzero recorded statistics.");
            }
            // Rounded 0:00 does not determine participation, including for a period row.
            CountFact(factCounts, row.TeamSeasonId, row.ScopeNo, BoxScoreDatasets.PlayerBasic);
        }

        foreach (var row in batch.TeamAdvanced)
        {
            ArgumentNullException.ThrowIfNull(row);
            ValidateTeamFact(row.GameId, row.TeamSeasonId, row.ScopeNo, row.SourceSnapshotId, batch, teams, scopes);
            Unique(teamAdvancedKeys, (row.TeamSeasonId, row.ScopeNo), "team advanced fact");
            Require(teamBasicKeys.Contains((row.TeamSeasonId, row.ScopeNo)),
                "Team advanced facts require incoming basic facts for the same team and scope.");
            CountFact(factCounts, row.TeamSeasonId, row.ScopeNo, BoxScoreDatasets.TeamAdvanced);
        }

        foreach (var row in batch.PlayerAdvanced)
        {
            ArgumentNullException.ThrowIfNull(row);
            Require(players.TryGetValue(row.PlayerId, out var player), "Player advanced facts reference an unknown game player.");
            ValidateTeamFact(row.GameId, player!.TeamSeasonId, row.ScopeNo, row.SourceSnapshotId, batch, teams, scopes);
            Unique(playerAdvancedKeys, (row.PlayerId, row.ScopeNo), "player advanced fact");
            Require(playerBasicKeys.Contains((row.PlayerId, row.ScopeNo)),
                "Player advanced facts require incoming basic facts for the same player and scope.");
            CountFact(factCounts, player!.TeamSeasonId, row.ScopeNo, BoxScoreDatasets.PlayerAdvanced);
        }

        foreach (var row in batch.LineScores)
        {
            ArgumentNullException.ThrowIfNull(row);
            ValidateTeamFact(row.GameId, row.TeamSeasonId, row.ScopeNo, row.SourceSnapshotId, batch, teams, scopes);
            Require(row.ScopeNo > 0 && row.Pts >= 0, "Line scores need a positive period and nonnegative points.");
            Unique(lineKeys, (row.TeamSeasonId, row.ScopeNo), "line score");
            CountFact(factCounts, row.TeamSeasonId, row.ScopeNo, BoxScoreDatasets.LineScore);
        }

        foreach (var entry in coverage)
        {
            factCounts.TryGetValue(entry.Key, out var count);
            Require(entry.Value.State == BoxScoreCoverageStates.Available ? count > 0 : count == 0,
                "Available coverage needs incoming facts; unavailable coverage cannot contain incoming facts.");
        }

        foreach (var teamId in teams.Keys)
        {
            foreach (var scopeNo in scopes.Where(scopeNo => scopeNo > 0))
            {
                Require(lineKeys.Contains((teamId, scopeNo)), "Each team needs a line score for every quarter and overtime.");
            }
            var periodPoints = batch.LineScores.Where(row => row.TeamSeasonId == teamId).Sum(row => (long)row.Pts);
            Require(periodPoints == teams[teamId].ReportedScore,
                "The sum of quarter and overtime line scores must equal the reported final score.");
        }

        var warningKeys = new HashSet<(long Team, long? Player, short Scope, string Dataset, string Statistic)>();
        foreach (var warning in batch.Warnings)
        {
            ValidateTeamFact(warning.GameId, warning.TeamSeasonId, warning.ScopeNo, warning.SourceSnapshotId, batch, teams, scopes);
            Require(!string.IsNullOrWhiteSpace(warning.Statistic) && !string.IsNullOrWhiteSpace(warning.SourceStatistic)
                && !string.IsNullOrWhiteSpace(warning.RawValue) && !string.IsNullOrWhiteSpace(warning.Reason),
                "Statistic warnings require the original value and a reason.");
            Unique(warningKeys, (warning.TeamSeasonId, warning.PlayerId, warning.ScopeNo, warning.Dataset, warning.Statistic), "statistic warning");
            Require(coverage.TryGetValue((warning.TeamSeasonId, warning.ScopeNo, warning.Dataset), out var entry)
                && entry.State == BoxScoreCoverageStates.Available, "A warning must belong to an available incoming dataset.");
            object? fact = warning.Dataset switch
            {
                BoxScoreDatasets.TeamBasic when warning.PlayerId is null => batch.TeamBoxScores.SingleOrDefault(x => x.TeamSeasonId == warning.TeamSeasonId && x.ScopeNo == warning.ScopeNo),
                BoxScoreDatasets.TeamAdvanced when warning.PlayerId is null => batch.TeamAdvanced.SingleOrDefault(x => x.TeamSeasonId == warning.TeamSeasonId && x.ScopeNo == warning.ScopeNo),
                BoxScoreDatasets.PlayerBasic when warning.PlayerId is not null => batch.PlayerBoxScores.SingleOrDefault(x => x.PlayerId == warning.PlayerId && x.TeamSeasonId == warning.TeamSeasonId && x.ScopeNo == warning.ScopeNo),
                BoxScoreDatasets.PlayerAdvanced when warning.PlayerId is not null && players.TryGetValue(warning.PlayerId.Value, out var subject) && subject.TeamSeasonId == warning.TeamSeasonId
                    => batch.PlayerAdvanced.SingleOrDefault(x => x.PlayerId == warning.PlayerId && x.ScopeNo == warning.ScopeNo),
                _ => null
            };
            var property = fact?.GetType().GetProperty(char.ToUpperInvariant(warning.Statistic[0]) + warning.Statistic[1..]);
            Require(property is not null && (property.PropertyType == typeof(int?) || property.PropertyType == typeof(decimal?))
                && property.GetValue(fact) is null, "A warned statistic must be null in its incoming fact.");
        }

        foreach (var player in players.Values.Where(player => player.ParticipationStatus == ParticipationStatuses.Played))
        {
            if (coverage[(player.TeamSeasonId, 0, BoxScoreDatasets.PlayerBasic)].State == BoxScoreCoverageStates.Available)
            {
                Require(playerBasicKeys.Contains((player.PlayerId, 0)),
                    "Available full-game player basics must include every player who played for that team.");
            }
        }
    }

    private static Dictionary<long, GameTeam> ValidateTeams(GameImportBatch batch)
    {
        Require(batch.GameTeams.Count == 2, "A final game needs exactly two participating teams.");
        var teams = new Dictionary<long, GameTeam>();
        var sides = new HashSet<string>(StringComparer.Ordinal);
        foreach (var team in batch.GameTeams)
        {
            ArgumentNullException.ThrowIfNull(team);
            Require(team.GameId == batch.Game.GameId && team.SeasonId == batch.Game.SeasonId && team.TeamSeasonId > 0,
                "Participating teams must belong to this game and season.");
            Require(teams.TryAdd(team.TeamSeasonId, team), "Participating teams must be distinct.");
            Require((team.Side is GameSides.Home or GameSides.Away) && sides.Add(team.Side),
                "A final game needs exactly one home and one away team.");
            Require(team.ReportedScore is >= 0, "A final game's reported scores are required.");
        }
        Require(teams.Values.Select(team => team.ReportedScore).Distinct().Count() == 2,
            "A final NBA game cannot end in a tie.");
        return teams;
    }

    private static HashSet<short> ValidateScopes(GameImportBatch batch)
    {
        var scopes = new HashSet<short>();
        foreach (var scope in batch.GameScopes)
        {
            ArgumentNullException.ThrowIfNull(scope);
            Require(scope.GameId == batch.Game.GameId && scope.ScopeNo >= 0,
                "Scopes must belong to this game and use nonnegative scope numbers.");
            Unique(scopes, scope.ScopeNo, "game scope");
        }
        Require(Enumerable.Range(0, 5).All(number => scopes.Contains((short)number)),
            "A final game's scopes must include its full-game total and Q1 through Q4.");
        Require(scopes.Count == scopes.Max() + 1, "Overtime scopes must be contiguous after Q4.");
        var overtimeCount = scopes.Count - 5;
        Require(batch.Game.OvertimeCount is null || batch.Game.OvertimeCount == overtimeCount,
            "Reported overtime count must match the incoming overtime scopes.");
        foreach (var scope in batch.GameScopes)
        {
            var duration = scope.ScopeNo switch
            {
                0 => 2880 + overtimeCount * 300,
                <= 4 => 720,
                _ => 300
            };
            Require(scope.DurationSeconds is null || scope.DurationSeconds == duration,
                "Scope durations must match four 12-minute quarters and 5-minute overtimes.");
        }
        return scopes;
    }

    private static Dictionary<long, GamePlayer> ValidatePlayers(GameImportBatch batch, Dictionary<long, GameTeam> teams)
    {
        var players = new Dictionary<long, GamePlayer>();
        foreach (var player in batch.GamePlayers)
        {
            ArgumentNullException.ThrowIfNull(player);
            Require(player.GameId == batch.Game.GameId && player.PlayerId > 0 && teams.ContainsKey(player.TeamSeasonId),
                "Game players must reference this game and a participating team.");
            Require(players.TryAdd(player.PlayerId, player), "Each player can appear only once in game_players.");
            Require(player.ParticipationStatus is ParticipationStatuses.Played or ParticipationStatuses.Dnp or
                    ParticipationStatuses.Dnd or ParticipationStatuses.Inactive or ParticipationStatuses.Unknown,
                "Game player participation status is invalid.");
        }
        return players;
    }

    private static Dictionary<(long Team, short Scope, string Dataset), BoxScoreCoverage> ValidateCoverage(
        GameImportBatch batch, Dictionary<long, GameTeam> teams, HashSet<short> scopes)
    {
        var coverage = new Dictionary<(long Team, short Scope, string Dataset), BoxScoreCoverage>();
        foreach (var row in batch.Coverage)
        {
            ArgumentNullException.ThrowIfNull(row);
            Require(row.GameId == batch.Game.GameId && teams.ContainsKey(row.TeamSeasonId) && scopes.Contains(row.ScopeNo),
                "Coverage must reference this game, a participating team and an incoming scope.");
            Require(Datasets.Contains(row.Dataset, StringComparer.Ordinal), "Coverage dataset is invalid.");
            Require(row.Dataset != BoxScoreDatasets.LineScore || row.ScopeNo > 0,
                "Line-score coverage is recorded only for positive periods.");
            Require(row.State is BoxScoreCoverageStates.Available or BoxScoreCoverageStates.Unavailable,
                "A successful import needs available or unavailable coverage; pending/failed coverage is not accepted.");
            Require(row.SourceSnapshotId is null || row.SourceSnapshotId == batch.SourceSnapshotId,
                "Coverage must reference this batch's source snapshot.");
            Require(row.State != BoxScoreCoverageStates.Available || row.SourceSnapshotId == batch.SourceSnapshotId,
                "Available coverage must identify its successful source snapshot.");
            Require(coverage.TryAdd((row.TeamSeasonId, row.ScopeNo, row.Dataset), row),
                "Coverage keys must be unique for game, team, scope and dataset.");
        }
        foreach (var teamId in teams.Keys)
        {
            foreach (var scopeNo in scopes)
            {
                foreach (var dataset in Datasets.Where(dataset => scopeNo > 0 || dataset != BoxScoreDatasets.LineScore))
                {
                    Require(coverage.ContainsKey((teamId, scopeNo, dataset)),
                        "Every team and scope needs explicit coverage for each applicable dataset.");
                }
            }
        }
        return coverage;
    }

    private static void ValidateTeamFact(
        long gameId, long teamId, short scopeNo, long snapshotId,
        GameImportBatch batch, Dictionary<long, GameTeam> teams, HashSet<short> scopes)
    {
        Require(gameId == batch.Game.GameId && teams.ContainsKey(teamId) && scopes.Contains(scopeNo),
            "Facts must reference this game, a participating team and an incoming scope.");
        Require(snapshotId == batch.SourceSnapshotId, "All incoming facts must use this batch's source snapshot.");
    }

    private static void CountFact(
        Dictionary<(long Team, short Scope, string Dataset), int> counts,
        long teamId, short scopeNo, string dataset)
    {
        var key = (teamId, scopeNo, dataset);
        counts.TryGetValue(key, out var count);
        counts[key] = count + 1;
    }

    private static void Unique<TKey>(HashSet<TKey> keys, TKey key, string name)
    {
        Require(keys.Add(key), $"Duplicate {name} key in the incoming batch.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}
