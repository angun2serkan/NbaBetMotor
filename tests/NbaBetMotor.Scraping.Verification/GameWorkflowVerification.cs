using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using Npgsql;

public static class GameWorkflowVerification
{
    public static async Task RunAsync(
        IServiceProvider services, ScrapeRunContext context, long gameId,
        long homeTeamId, long awayTeamId, long homePlayerId, long awayPlayerId,
        long snapshotId, long secondSnapshotId)
    {
        var importer = services.GetRequiredService<IGameImportService>();
        var games = services.GetRequiredService<IGameRepository>();
        var scopes = services.GetRequiredService<IGameScopeRepository>();
        var teamBasic = services.GetRequiredService<ITeamBoxScoreRepository>();
        var playerBasic = services.GetRequiredService<IPlayerBoxScoreRepository>();
        var teamAdvanced = services.GetRequiredService<ITeamBoxScoreAdvancedRepository>();
        var playerAdvanced = services.GetRequiredService<IPlayerBoxScoreAdvancedRepository>();
        var coverage = services.GetRequiredService<IBoxScoreCoverageRepository>();
        var appearances = services.GetRequiredService<IGamePlayerRepository>();
        var lines = services.GetRequiredService<ILineScoreRepository>();

        GameImportBatch Batch(long sourceId, int overtimeCount = 1,
            bool advancedAvailable = true, bool periodsAvailable = true) =>
            CreateBatch(context, gameId, homeTeamId, awayTeamId, homePlayerId, awayPlayerId,
                sourceId, overtimeCount, advancedAvailable, periodsAvailable);

        var initial = Batch(snapshotId);
        var inputBefore = JsonSerializer.Serialize(initial);
        var imported = await importer.ImportAsync(context, initial);
        Assert(imported.Imported && imported.GameId == gameId, "Valid batch must import the existing game.");
        Assert(JsonSerializer.Serialize(initial) == inputBefore, "Import must not mutate caller-owned input.");
        var persisted = await games.GetByIdAsync(gameId);
        Assert(persisted?.Status == GameStatuses.Final && persisted.OvertimeCount == 1,
            "Validated import must promote the existing game to final.");
        var createdAt = persisted!.CreatedAt;
        Assert((await scopes.GetByGameAsync(gameId)).Count == 6 && (await scopes.GetAsync(gameId, 5))?.Label == "OT1",
            "Game total, four quarters and OT1 must have distinct scopes.");
        Assert((await teamBasic.GetAsync(gameId, homeTeamId, 0))?.Pts == 104 &&
               (await teamBasic.GetAsync(gameId, homeTeamId, 1))?.Pts == 25 &&
               (await teamBasic.GetAsync(gameId, homeTeamId, 5))?.Pts == 4,
            "Full-game, quarter and overtime points must remain separate facts.");
        Assert((await teamAdvanced.GetByGameAsync(gameId)).Count == 12 &&
               (await playerAdvanced.GetByGameAsync(gameId)).Count == 12,
            "Advanced facts must be persisted for both teams in every available scope.");
        var initialAdvanced = await playerAdvanced.GetAsync(gameId, homePlayerId, 0);
        Assert(initialAdvanced?.TsRatio == 1.2m && initialAdvanced.EfgRatio == 1.1m && initialAdvanced.Bpm == -2.5m,
            "Valid TS/eFG above one and signed negative BPM must not be rejected.");
        Assert((await playerBasic.GetAsync(gameId, homePlayerId, 0))?.GameScore == -0.5m,
            "Negative game score must be preserved.");

        await importer.ImportAsync(context, initial);
        Assert((await teamBasic.GetByGameAsync(gameId)).Count == 12 &&
               (await playerBasic.GetByGameAsync(gameId)).Count == 12 &&
               (await lines.GetByGameAsync(gameId)).Count == 10 &&
               (await coverage.GetByGameAsync(gameId)).Count == 58,
            "Reimporting the same snapshot must not duplicate facts or coverage.");
        Assert((await games.GetByIdAsync(gameId))?.CreatedAt == createdAt,
            "Reparsing must retain the game's internal identity and creation timestamp.");

        var corrected = Batch(secondSnapshotId, advancedAvailable: false);
        corrected.PlayerBoxScores.Single(row => row.PlayerId == homePlayerId && row.ScopeNo == 0).Ast = 7;
        await importer.ImportAsync(context, corrected);
        var correctedBasic = await playerBasic.GetAsync(gameId, homePlayerId, 0);
        var retainedAdvanced = await playerAdvanced.GetAsync(gameId, homePlayerId, 0);
        Assert(correctedBasic?.Ast == 7 && correctedBasic.SourceSnapshotId == secondSnapshotId,
            "Available corrected basic facts must replace earlier source values.");
        Assert(retainedAdvanced?.TsRatio == 1.2m && retainedAdvanced.SourceSnapshotId == snapshotId,
            "Unavailable advanced data must retain earlier successful metrics and provenance.");
        Assert((await teamAdvanced.GetAsync(gameId, homeTeamId, 0))?.SourceSnapshotId == snapshotId,
            "Retained team advanced facts must keep their original source snapshot.");
        Assert((await coverage.GetAsync(gameId, homeTeamId, 0, BoxScoreDatasets.PlayerAdvanced))?.State ==
               BoxScoreCoverageStates.Unavailable,
            "Coverage must report the latest unavailable check even when older facts are retained.");

        var oldPlayerQuarter = JsonSerializer.Serialize(await playerBasic.GetAsync(gameId, homePlayerId, 1));
        var oldTeamQuarter = JsonSerializer.Serialize(await teamBasic.GetAsync(gameId, homeTeamId, 1));
        var noQuarterBasics = Batch(secondSnapshotId, advancedAvailable: false, periodsAvailable: false);
        await importer.ImportAsync(context, noQuarterBasics);
        Assert(JsonSerializer.Serialize(await playerBasic.GetAsync(gameId, homePlayerId, 1)) == oldPlayerQuarter &&
               JsonSerializer.Serialize(await teamBasic.GetAsync(gameId, homeTeamId, 1)) == oldTeamQuarter,
            "Unavailable quarter basics must not erase previous successful quarter facts.");
        Assert((await coverage.GetAsync(gameId, homeTeamId, 1, BoxScoreDatasets.PlayerBasic))?.State ==
               BoxScoreCoverageStates.Unavailable,
            "Missing quarter datasets must be explicitly unavailable, without fabricated zero rows.");

        await importer.ImportAsync(context, Batch(secondSnapshotId, overtimeCount: 2));
        Assert((await scopes.GetAsync(gameId, 6))?.Label == "OT2" &&
               (await playerBasic.GetAsync(gameId, homePlayerId, 6)) is not null,
            "A corrected two-overtime game must persist the new OT2 scope and facts.");
        await importer.ImportAsync(context, Batch(secondSnapshotId));
        Assert(await scopes.GetAsync(gameId, 6) is null &&
               await teamBasic.GetAsync(gameId, homeTeamId, 6) is null &&
               await playerBasic.GetAsync(gameId, homePlayerId, 6) is null &&
               await teamAdvanced.GetAsync(gameId, homeTeamId, 6) is null &&
               await playerAdvanced.GetAsync(gameId, homePlayerId, 6) is null &&
               await lines.GetAsync(gameId, homeTeamId, 6) is null &&
               !(await coverage.GetByGameAsync(gameId)).Any(row => row.ScopeNo == 6),
            "Authoritative correction to OT1 must remove every obsolete OT2 dependency.");

        var extraPlayer = await services.GetRequiredService<IPlayerRepository>().UpsertAsync(new Player
        {
            BrefPlayerId = $"workflow_extra_{gameId}", FullName = "Workflow extra played player"
        });
        var withExtra = Batch(secondSnapshotId);
        ((List<GamePlayer>)withExtra.GamePlayers).Add(new GamePlayer
        {
            GameId = gameId, PlayerId = extraPlayer.PlayerId, TeamSeasonId = homeTeamId,
            ParticipationStatus = ParticipationStatuses.Played
        });
        foreach (var scope in withExtra.GameScopes)
        {
            ((List<PlayerBoxScore>)withExtra.PlayerBoxScores).Add(new PlayerBoxScore
            {
                GameId = gameId, PlayerId = extraPlayer.PlayerId, TeamSeasonId = homeTeamId,
                ScopeNo = scope.ScopeNo, ParticipatedInScope = true, SecondsPlayed = 0, Pts = 0,
                SourceSnapshotId = secondSnapshotId
            });
            ((List<PlayerBoxScoreAdvanced>)withExtra.PlayerAdvanced).Add(new PlayerBoxScoreAdvanced
            {
                GameId = gameId, PlayerId = extraPlayer.PlayerId, ScopeNo = scope.ScopeNo,
                TsRatio = 1.2m, EfgRatio = 1.1m, Bpm = -1m, SourceSnapshotId = secondSnapshotId
            });
        }
        await importer.ImportAsync(context, withExtra);
        Assert(await appearances.GetAsync(gameId, extraPlayer.PlayerId) is not null,
            "Extra parsed game player must be loaded before testing obsolete-player replacement.");
        await importer.ImportAsync(context, Batch(secondSnapshotId));
        Assert(await appearances.GetAsync(gameId, extraPlayer.PlayerId) is null &&
               !(await playerBasic.GetByGameAsync(gameId)).Any(row => row.PlayerId == extraPlayer.PlayerId) &&
               !(await playerAdvanced.GetByGameAsync(gameId)).Any(row => row.PlayerId == extraPlayer.PlayerId),
            "A complete reparse must remove obsolete appearances and their dependent facts.");

        var badLine = Batch(secondSnapshotId);
        badLine.LineScores[0].Pts++;
        await RejectWithoutWritesAsync(services, context, badLine, "Invalid line-score sum");
        var gap = Batch(secondSnapshotId, overtimeCount: 2);
        ((List<GameScope>)gap.GameScopes).RemoveAll(row => row.ScopeNo == 5);
        await RejectWithoutWritesAsync(services, context, gap, "Gap in overtime scopes");
        var wrongSource = Batch(secondSnapshotId);
        wrongSource.TeamBoxScores[0].SourceSnapshotId = snapshotId;
        await RejectWithoutWritesAsync(services, context, wrongSource, "Mismatched fact source snapshot");
        var duplicatePlayer = Batch(secondSnapshotId);
        duplicatePlayer.GamePlayers.Single(row => row.PlayerId == awayPlayerId).PlayerId = homePlayerId;
        await RejectWithoutWritesAsync(services, context, duplicatePlayer, "Same player assigned to both teams");
        var duplicateBasic = Batch(secondSnapshotId);
        ((List<TeamBoxScore>)duplicateBasic.TeamBoxScores).Add(duplicateBasic.TeamBoxScores[0]);
        await RejectWithoutWritesAsync(services, context, duplicateBasic, "Duplicate basic composite key");
        var incompleteCoverage = Batch(secondSnapshotId);
        ((List<BoxScoreCoverage>)incompleteCoverage.Coverage).RemoveAt(0);
        await RejectWithoutWritesAsync(services, context, incompleteCoverage, "Incomplete coverage matrix");

        var dnpPeriod = Batch(secondSnapshotId);
        dnpPeriod.GamePlayers.Single(row => row.PlayerId == homePlayerId).ParticipationStatus = ParticipationStatuses.Dnp;
        ((List<PlayerBoxScore>)dnpPeriod.PlayerBoxScores).RemoveAll(row => row.PlayerId == homePlayerId && row.ScopeNo == 0);
        ((List<PlayerBoxScoreAdvanced>)dnpPeriod.PlayerAdvanced).RemoveAll(row => row.PlayerId == homePlayerId);
        foreach (var row in dnpPeriod.Coverage.Where(row => row.TeamSeasonId == homeTeamId &&
                     (row.Dataset == BoxScoreDatasets.PlayerAdvanced ||
                      row.Dataset == BoxScoreDatasets.PlayerBasic && row.ScopeNo == 0)))
        {
            row.State = BoxScoreCoverageStates.Unavailable;
        }
        await RejectWithoutWritesAsync(services, context, dnpPeriod, "DNP player period facts");

        var trueZero = Batch(secondSnapshotId);
        var trueZeroRow = trueZero.PlayerBoxScores.Single(row => row.PlayerId == homePlayerId && row.ScopeNo == 1);
        trueZeroRow.SecondsPlayed = 0;
        trueZeroRow.ParticipatedInScope = true;
        Assert((await importer.ImportAsync(context, trueZero)).Imported,
            "Explicit participation with rounded zero minutes must remain valid.");
        Assert((await playerBasic.GetAsync(gameId, homePlayerId, 1))?.ParticipatedInScope == true,
            "Zero minutes must not be interpreted as non-appearance.");
        var falseZero = Batch(secondSnapshotId);
        var falseZeroRow = falseZero.PlayerBoxScores.Single(row => row.PlayerId == homePlayerId && row.ScopeNo == 1);
        SetNonAppearance(falseZeroRow);
        Assert((await importer.ImportAsync(context, falseZero)).Imported &&
               (await playerBasic.GetAsync(gameId, homePlayerId, 1))?.ParticipatedInScope == false,
            "Explicit period non-appearance with zero/unknown statistics must remain valid.");
        var falseWithPoints = Batch(secondSnapshotId);
        var falseWithPointsRow = falseWithPoints.PlayerBoxScores.Single(row => row.PlayerId == homePlayerId && row.ScopeNo == 1);
        SetNonAppearance(falseWithPointsRow);
        falseWithPointsRow.Pts = 1;
        await RejectWithoutWritesAsync(services, context, falseWithPoints, "Non-appearance with positive points");
        var falseWithSignedStat = Batch(secondSnapshotId);
        var falseWithSignedRow = falseWithSignedStat.PlayerBoxScores.Single(row => row.PlayerId == homePlayerId && row.ScopeNo == 1);
        SetNonAppearance(falseWithSignedRow);
        falseWithSignedRow.PlusMinus = -1;
        await RejectWithoutWritesAsync(services, context, falseWithSignedStat, "Non-appearance with a signed statistic");

        var unchangedBeforeSkip = await CaptureGraphAsync(services, gameId);
        var postseason = Batch(secondSnapshotId);
        postseason.Game.GameType = GameTypes.Playoffs;
        postseason.Game.CountsTowardRegularSeason = false;
        var skipped = await importer.ImportAsync(context, postseason);
        Assert(!skipped.Imported && !string.IsNullOrWhiteSpace(skipped.SkipReason), "Postseason input must be skipped.");
        var outside = context with
        {
            FromDate = new DateOnly(2025, 10, 22), ToDate = new DateOnly(2025, 10, 22)
        };
        Assert(!(await importer.ImportAsync(outside, Batch(secondSnapshotId))).Imported,
            "Out-of-range source dates must be skipped.");
        Assert(await CaptureGraphAsync(services, gameId) == unchangedBeforeSkip,
            "Skipped inputs must not alter facts or game metadata.");

        var wrongPathSnapshot = await services.GetRequiredService<ISourceSnapshotRepository>().AddAsync(new SourceSnapshot
        {
            RunId = context.RunId, Url = context.ScheduleUrl.AbsoluteUri, HttpStatus = 200,
            BodySha256 = new string('a', 64), RawHtmlPath = "verification/schedule.html",
            ParserVersion = context.ParserVersion
        });
        await RejectWithoutWritesAsync(services, context, Batch(wrongPathSnapshot.SnapshotId),
            "Successful schedule snapshot used as box-score evidence");

        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            var beforeCancellation = await CaptureGraphAsync(services, gameId);
            await ExpectExceptionAsync<OperationCanceledException>(
                () => importer.ImportAsync(context, Batch(secondSnapshotId), cancelled.Token), "Pre-cancelled import");
            Assert(await CaptureGraphAsync(services, gameId) == beforeCancellation,
                "A pre-cancelled import must not write any facts.");
        }

        var scheduledBeforeFailure = await games.GetByIdAsync(gameId)
            ?? throw new InvalidOperationException("The fixture game disappeared.");
        scheduledBeforeFailure.Status = GameStatuses.Scheduled;
        scheduledBeforeFailure.Attendance = 9000;
        await games.UpdateAsync(scheduledBeforeFailure);
        var beforeDatabaseFailure = await CaptureGraphAsync(services, gameId);
        var databaseFailure = Batch(secondSnapshotId, overtimeCount: 2);
        databaseFailure.Game.Attendance = 12345;
        var invalidBasic = databaseFailure.TeamBoxScores.Single(row => row.TeamSeasonId == homeTeamId && row.ScopeNo == 0);
        invalidBasic.Fgm = 2;
        invalidBasic.Fga = 1;
        // Relational validation intentionally passes; this is a real PostgreSQL CHECK failure.
        GameImportValidator.Validate(context, databaseFailure);
        await ExpectExceptionAsync<PostgresException>(
            () => importer.ImportAsync(context, databaseFailure), "Database stat constraint during graph replacement");
        Assert(await CaptureGraphAsync(services, gameId) == beforeDatabaseFailure,
            "A database failure must roll back deleted facts, added scopes, coverage and final-status metadata.");
        await importer.ImportAsync(context, Batch(secondSnapshotId));
        Assert((await games.GetByIdAsync(gameId))?.Status == GameStatuses.Final,
            "Repositories must remain reusable after the failed transaction rolls back.");
        var warningRepository = services.GetRequiredService<IBoxScoreWarningRepository>();
        var warnedBatch = Batch(snapshotId);
        warnedBatch.PlayerAdvanced.Single(x => x.PlayerId == homePlayerId && x.ScopeNo == 0).AstRatio = null;
        warnedBatch.Warnings = [new BoxScoreWarning
        {
            GameId = gameId, TeamSeasonId = homeTeamId, PlayerId = homePlayerId, ScopeNo = 0,
            Dataset = BoxScoreDatasets.PlayerAdvanced, Statistic = "astRatio", SourceStatistic = "ast_pct",
            RawValue = "-505.3", Reason = "negative_value", SourceSnapshotId = snapshotId
        }];
        var warnedInput = JsonSerializer.Serialize(warnedBatch);
        await importer.ImportAsync(context, warnedBatch);
        await importer.ImportAsync(context, warnedBatch);
        var warnings = await warningRepository.GetByGameAsync(gameId);
        Assert(warnings.Count == 1 && warnings[0].RawValue == "-505.3" && warnings[0].SourceSnapshotId == snapshotId,
            "Warning persistence must survive reload without duplicate rows on reimport.");
        Assert(JsonSerializer.Serialize(warnedBatch) == warnedInput, "Generated warning identities must not mutate caller input.");
        var details = services.GetRequiredService<NbaBetMotor.Application.Abstractions.Games.IGameQueryService>();
        var detail = (await details.GetByIdAsync(gameId)).Detail!;
        Assert(detail.Warnings.Count == 1 && detail.Players.Single(x => x.PlayerId == homePlayerId).Advanced!.AstRatio is null,
            "Game details must expose null data and its original warning together.");
        Assert((await details.GetByIdAsync(gameId, 1)).Detail!.Warnings.Count == 0,
            "Full-game warnings must not appear on another quarter.");
        await importer.ImportAsync(context, Batch(secondSnapshotId, advancedAvailable: false));
        Assert((await warningRepository.GetByGameAsync(gameId)).Single().SourceSnapshotId == snapshotId,
            "Warnings for retained unavailable advanced facts must keep their original snapshot.");
        var warnedBeforeFailure = await CaptureGraphAsync(services, gameId);
        await ExpectExceptionAsync<PostgresException>(() => importer.ImportAsync(context, databaseFailure), "Warning preservation after failed reimport");
        Assert(await CaptureGraphAsync(services, gameId) == warnedBeforeFailure,
            "Failed replacement must preserve the previous warning as well as facts.");
        var correctedWarning = Batch(secondSnapshotId);
        correctedWarning.PlayerAdvanced.Single(x => x.PlayerId == homePlayerId && x.ScopeNo == 0).AstRatio = .211m;
        await importer.ImportAsync(context, correctedWarning);
        Assert((await warningRepository.GetByGameAsync(gameId)).Count == 0
            && (await playerAdvanced.GetAsync(gameId, homePlayerId, 0))!.AstRatio == .211m,
            "A corrected available dataset must remove its stale warning.");
        Console.WriteLine("Statistic warning storage verification passed: null facts, original value/source, per-period API, repeatable imports, retained evidence, rollback and correction.");
        Console.WriteLine("Game workflow verification passed: imports, reparses, provenance, coverage, cleanup, validation, skips and rollback.");
    }

    public static GameImportBatch CreateBatch(
        ScrapeRunContext context, long gameId, long homeTeam, long awayTeam,
        long homePlayer, long awayPlayer, long snapshotId, int overtimeCount = 1,
        bool advancedAvailable = true, bool periodsAvailable = true)
    {
        if (overtimeCount < 0 || overtimeCount > short.MaxValue - 4)
            throw new ArgumentOutOfRangeException(nameof(overtimeCount));
        var duration = 2880 + overtimeCount * 300;
        var game = new Game
        {
            GameId = gameId, SeasonId = context.SeasonId, BrefGameId = "202510210OKC",
            SourceUrl = "https://www.basketball-reference.com/boxscores/202510210OKC.html",
            GameDate = new DateOnly(2025, 10, 21), Status = GameStatuses.Final,
            GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true,
            OvertimeCount = overtimeCount, Attendance = 18003
        };
        var gameTeams = new List<GameTeam>
        {
            new() { GameId = gameId, SeasonId = context.SeasonId, TeamSeasonId = homeTeam,
                Side = GameSides.Home, ReportedScore = 100 + overtimeCount * 4 },
            new() { GameId = gameId, SeasonId = context.SeasonId, TeamSeasonId = awayTeam,
                Side = GameSides.Away, ReportedScore = 99 + overtimeCount * 3 }
        };
        var gamePlayers = new List<GamePlayer>
        {
            new() { GameId = gameId, PlayerId = homePlayer, TeamSeasonId = homeTeam,
                ParticipationStatus = ParticipationStatuses.Played, IsStarter = true },
            new() { GameId = gameId, PlayerId = awayPlayer, TeamSeasonId = awayTeam,
                ParticipationStatus = ParticipationStatuses.Played, IsStarter = true }
        };
        var gameScopes = new List<GameScope>();
        var teamBasics = new List<TeamBoxScore>();
        var playerBasics = new List<PlayerBoxScore>();
        var teamAdvanced = new List<TeamBoxScoreAdvanced>();
        var playerAdvanced = new List<PlayerBoxScoreAdvanced>();
        var lineScores = new List<LineScore>();
        var coverage = new List<BoxScoreCoverage>();
        string[] datasets =
        [
            BoxScoreDatasets.TeamBasic, BoxScoreDatasets.PlayerBasic,
            BoxScoreDatasets.TeamAdvanced, BoxScoreDatasets.PlayerAdvanced, BoxScoreDatasets.LineScore
        ];
        for (var scopeNumber = 0; scopeNumber <= 4 + overtimeCount; scopeNumber++)
        {
            var scope = (short)scopeNumber;
            var scopeDuration = scope == 0 ? duration : scope <= 4 ? 720 : 300;
            gameScopes.Add(new GameScope { GameId = gameId, ScopeNo = scope, DurationSeconds = scopeDuration });
            foreach (var (teamId, playerId, isHome) in new[] { (homeTeam, homePlayer, true), (awayTeam, awayPlayer, false) })
            {
                var points = scope == 0 ? isHome ? 100 + overtimeCount * 4 : 99 + overtimeCount * 3
                    : scope <= 4 ? isHome ? 25 : scope == 1 ? 24 : 25 : isHome ? 4 : 3;
                var basicsAvailable = scope == 0 || periodsAvailable;
                var advanceAvailable = advancedAvailable && basicsAvailable;
                if (basicsAvailable)
                {
                    teamBasics.Add(new TeamBoxScore
                    {
                        GameId = gameId, TeamSeasonId = teamId, ScopeNo = scope,
                        SecondsPlayed = scopeDuration * 5, Pts = points, SourceSnapshotId = snapshotId
                    });
                    playerBasics.Add(new PlayerBoxScore
                    {
                        GameId = gameId, PlayerId = playerId, TeamSeasonId = teamId, ScopeNo = scope,
                        ParticipatedInScope = true, SecondsPlayed = scopeDuration, Pts = points,
                        PlusMinus = isHome ? -2 : 2, GameScore = -0.5m, SourceSnapshotId = snapshotId
                    });
                }
                if (advanceAvailable)
                {
                    teamAdvanced.Add(new TeamBoxScoreAdvanced
                    {
                        GameId = gameId, TeamSeasonId = teamId, ScopeNo = scope, Pace = 99m,
                        EfgRatio = 1.1m, OffensiveRating = 110.5m, SourceSnapshotId = snapshotId
                    });
                    playerAdvanced.Add(new PlayerBoxScoreAdvanced
                    {
                        GameId = gameId, PlayerId = playerId, ScopeNo = scope, TsRatio = 1.2m,
                        EfgRatio = 1.1m, ThreePaRate = 0.25m, Bpm = -2.5m, SourceSnapshotId = snapshotId
                    });
                }
                if (scope > 0)
                    lineScores.Add(new LineScore { GameId = gameId, TeamSeasonId = teamId, ScopeNo = scope,
                        Pts = points, SourceSnapshotId = snapshotId });
                foreach (var dataset in datasets.Where(dataset => scope > 0 || dataset != BoxScoreDatasets.LineScore))
                {
                    var available = dataset switch
                    {
                        BoxScoreDatasets.TeamBasic or BoxScoreDatasets.PlayerBasic => basicsAvailable,
                        BoxScoreDatasets.TeamAdvanced or BoxScoreDatasets.PlayerAdvanced => advanceAvailable,
                        _ => true
                    };
                    coverage.Add(new BoxScoreCoverage
                    {
                        GameId = gameId, TeamSeasonId = teamId, ScopeNo = scope, Dataset = dataset,
                        State = available ? BoxScoreCoverageStates.Available : BoxScoreCoverageStates.Unavailable,
                        SourceSnapshotId = snapshotId, CheckedAt = DateTimeOffset.UtcNow
                    });
                }
            }
        }
        return new GameImportBatch
        {
            Game = game, SourceSnapshotId = snapshotId, GameTeams = gameTeams, GameScopes = gameScopes,
            GamePlayers = gamePlayers, TeamBoxScores = teamBasics, PlayerBoxScores = playerBasics,
            TeamAdvanced = teamAdvanced, PlayerAdvanced = playerAdvanced, LineScores = lineScores, Coverage = coverage
        };
    }

    private static void SetNonAppearance(PlayerBoxScore row)
    {
        row.ParticipatedInScope = false;
        row.SecondsPlayed = 0;
        row.Pts = 0;
        row.PlusMinus = 0;
        row.GameScore = 0;
    }

    private static async Task RejectWithoutWritesAsync(
        IServiceProvider services, ScrapeRunContext context, GameImportBatch batch, string description)
    {
        var before = await CaptureGraphAsync(services, batch.Game.GameId);
        await ExpectExceptionAsync<InvalidDataException>(
            () => services.GetRequiredService<IGameImportService>().ImportAsync(context, batch), description);
        Assert(await CaptureGraphAsync(services, batch.Game.GameId) == before,
            $"{description} must be rejected without changing persisted facts.");
    }

    private static async Task<string> CaptureGraphAsync(IServiceProvider services, long gameId)
    {
        var game = await services.GetRequiredService<IGameRepository>().GetByIdAsync(gameId);
        var teams = await services.GetRequiredService<IGameTeamRepository>().GetByGameAsync(gameId);
        var scopes = await services.GetRequiredService<IGameScopeRepository>().GetByGameAsync(gameId);
        var players = await services.GetRequiredService<IGamePlayerRepository>().GetByGameAsync(gameId);
        var teamBasic = await services.GetRequiredService<ITeamBoxScoreRepository>().GetByGameAsync(gameId);
        var playerBasic = await services.GetRequiredService<IPlayerBoxScoreRepository>().GetByGameAsync(gameId);
        var teamAdvanced = await services.GetRequiredService<ITeamBoxScoreAdvancedRepository>().GetByGameAsync(gameId);
        var playerAdvanced = await services.GetRequiredService<IPlayerBoxScoreAdvancedRepository>().GetByGameAsync(gameId);
        var lines = await services.GetRequiredService<ILineScoreRepository>().GetByGameAsync(gameId);
        var coverage = await services.GetRequiredService<IBoxScoreCoverageRepository>().GetByGameAsync(gameId);
        var warnings = await services.GetRequiredService<IBoxScoreWarningRepository>().GetByGameAsync(gameId);
        return JsonSerializer.Serialize(new { game, teams, scopes, players, teamBasic, playerBasic,
            teamAdvanced, playerAdvanced, lines, coverage, warnings });
    }

    private static async Task ExpectExceptionAsync<TException>(Func<Task> operation, string description)
        where TException : Exception
    {
        try
        {
            await operation();
        }
        catch (TException)
        {
            return;
        }
        throw new InvalidOperationException($"Expected {typeof(TException).Name}: {description}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
