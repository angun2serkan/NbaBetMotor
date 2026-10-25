using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Scraping.Nba;

/// <summary>Binds parsed source identities without performing database resolution or selecting effective data.</summary>
public static class NbaBatchBuilder
{
    public static GameImportBatch Build(ParsedNbaGame source, Game game, long snapshotId,
        IReadOnlyDictionary<string, long> teamIds, IReadOnlyDictionary<string, long> playerIds)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(teamIds);
        ArgumentNullException.ThrowIfNull(playerIds);
        if (game.GameId <= 0 || game.SeasonId <= 0 || snapshotId <= 0 || source.GameType != GameTypes.RegularSeason)
            throw new InvalidDataException("Resolved game and successful NBA source identities are required.");
        long Team(string id) => teamIds.TryGetValue(id, out var value) && value > 0 ? value
            : throw new InvalidDataException("An NBA team identity is unresolved.");
        long Player(string id) => playerIds.TryGetValue(id, out var value) && value > 0 ? value
            : throw new InvalidDataException("An NBA player identity is unresolved.");
        var sourceTeams = new[] { (Team: source.AwayTeam, Side: GameSides.Away), (Team: source.HomeTeam, Side: GameSides.Home) };
        if (sourceTeams.Select(value => Team(value.Team.SourceTeamId)).Distinct().Count() != 2 ||
            sourceTeams.SelectMany(value => value.Team.Players).Select(value => Player(value.SourcePlayerId)).Distinct().Count() != sourceTeams.Sum(value => value.Team.Players.Count))
            throw new InvalidDataException("NBA source identities resolve to duplicate canonical teams or players.");
        var scopes = Enumerable.Range(0, 5 + source.OvertimeCount).Select(value => new GameScope
        {
            GameId = game.GameId, ScopeNo = checked((short)value),
            DurationSeconds = value == 0 ? 2880 + 300 * source.OvertimeCount : value <= 4 ? 720 : 300
        }).ToArray();
        var coverage = new List<BoxScoreCoverage>();
        var gamePlayers = new List<GamePlayer>();
        var playerFacts = new List<PlayerBoxScore>();
        var teamFacts = new List<TeamBoxScore>();
        var lines = new List<LineScore>();
        foreach (var (team, _) in sourceTeams)
        {
            var teamId = Team(team.SourceTeamId);
            var facts = team.Statistics;
            teamFacts.Add(new TeamBoxScore
            {
                GameId = game.GameId, TeamSeasonId = teamId, ScopeNo = 0, SourceSnapshotId = snapshotId,
                SecondsPlayed = facts.SecondsPlayed, Fgm = facts.Fgm, Fga = facts.Fga, Fg3m = facts.Fg3m, Fg3a = facts.Fg3a,
                Ftm = facts.Ftm, Fta = facts.Fta, Orb = facts.Orb, Drb = facts.Drb, Trb = facts.Trb, Ast = facts.Ast,
                Stl = facts.Stl, Blk = facts.Blk, Tov = facts.Tov, Pf = facts.Pf, Pts = facts.Pts
            });
            foreach (var period in team.Periods)
                lines.Add(new LineScore { GameId = game.GameId, TeamSeasonId = teamId, ScopeNo = period.Period, Pts = period.Score, SourceSnapshotId = snapshotId });
            foreach (var player in team.Players)
            {
                var playerId = Player(player.SourcePlayerId);
                gamePlayers.Add(new GamePlayer
                {
                    GameId = game.GameId, TeamSeasonId = teamId, PlayerId = playerId,
                    ParticipationStatus = player.ParticipationStatus, StatusRaw = player.Comment.Length > 0 ? player.Comment : null, IsStarter = player.IsStarter
                });
                if (player.ParticipationStatus != ParticipationStatuses.Played) continue;
                var stats = player.Statistics ?? throw new InvalidDataException("An NBA played player has no statistics.");
                playerFacts.Add(new PlayerBoxScore
                {
                    GameId = game.GameId, TeamSeasonId = teamId, PlayerId = playerId, ScopeNo = 0,
                    SourceSnapshotId = snapshotId, ParticipatedInScope = true, SecondsPlayed = stats.SecondsPlayed,
                    Fgm = stats.Fgm, Fga = stats.Fga, Fg3m = stats.Fg3m, Fg3a = stats.Fg3a, Ftm = stats.Ftm, Fta = stats.Fta,
                    Orb = stats.Orb, Drb = stats.Drb, Trb = stats.Trb, Ast = stats.Ast, Stl = stats.Stl, Blk = stats.Blk,
                    Tov = stats.Tov, Pf = stats.Pf, Pts = stats.Pts, PlusMinus = stats.PlusMinus
                });
            }
            foreach (var scope in scopes)
            {
                foreach (var dataset in new[] { BoxScoreDatasets.TeamBasic, BoxScoreDatasets.PlayerBasic, BoxScoreDatasets.TeamAdvanced, BoxScoreDatasets.PlayerAdvanced, BoxScoreDatasets.LineScore })
                {
                    if (scope.ScopeNo == 0 && dataset == BoxScoreDatasets.LineScore) continue;
                    var available = dataset == BoxScoreDatasets.LineScore ||
                        (scope.ScopeNo == 0 && dataset is BoxScoreDatasets.TeamBasic or BoxScoreDatasets.PlayerBasic);
                    coverage.Add(new BoxScoreCoverage
                    {
                        GameId = game.GameId, TeamSeasonId = teamId, ScopeNo = scope.ScopeNo, Dataset = dataset,
                        State = available ? BoxScoreCoverageStates.Available : BoxScoreCoverageStates.Unavailable,
                        SourceSnapshotId = snapshotId
                    });
                }
            }
        }
        return new GameImportBatch
        {
            Provider = SourceProviders.Nba,
            SourceGameId = source.SourceGameId,
            SourceSnapshotId = snapshotId,
            Game = new Game
            {
                GameId = game.GameId, SeasonId = game.SeasonId, BrefGameId = game.BrefGameId, SourceUrl = game.SourceUrl,
                GameDate = source.GameDate, ScheduledStartAt = source.ScheduledStartAt, SourceStartTimeText = game.SourceStartTimeText,
                SourceStartTimezone = game.SourceStartTimezone, Status = GameStatuses.Final, GameType = GameTypes.RegularSeason,
                CountsTowardRegularSeason = true, NeutralSite = source.NeutralSite, VenueId = game.VenueId, Attendance = source.Attendance,
                ElapsedSeconds = source.ElapsedSeconds, OvertimeCount = source.OvertimeCount, Notes = game.Notes,
                CreatedAt = game.CreatedAt, UpdatedAt = game.UpdatedAt
            },
            GameTeams = sourceTeams.Select(value => new GameTeam
            {
                GameId = game.GameId, SeasonId = game.SeasonId, TeamSeasonId = Team(value.Team.SourceTeamId),
                Side = value.Side, ReportedScore = value.Team.Score, ScheduleSnapshotId = snapshotId
            }).ToArray(),
            GameScopes = scopes, GamePlayers = gamePlayers, TeamBoxScores = teamFacts, PlayerBoxScores = playerFacts,
            LineScores = lines, Coverage = coverage,
            Warnings = source.Warnings.Select(value => new BoxScoreWarning
            {
                GameId = game.GameId, TeamSeasonId = Team(value.SourceTeamId), PlayerId = value.SourcePlayerId is null ? null : Player(value.SourcePlayerId),
                ScopeNo = 0, Dataset = value.SourcePlayerId is null ? BoxScoreDatasets.TeamBasic : BoxScoreDatasets.PlayerBasic,
                Statistic = value.Statistic, SourceStatistic = value.SourceStatistic, RawValue = value.RawValue, Reason = value.Reason, SourceSnapshotId = snapshotId
            }).ToArray()
        };
    }
}
