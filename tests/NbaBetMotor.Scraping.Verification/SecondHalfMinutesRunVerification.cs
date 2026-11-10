using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.Models;

internal static partial class HistoricalModelReadVerification
{
    private static async Task VerifyDurableRuns(string connection, IServiceProvider provider,
        HistoricalPlayerDayVerification.Fixture fixture, HalftimeFixture seed, long datasetId, string manifest)
    {
        var gameId = fixture.Games[4];
        var skippedId = fixture.Games[0];
        var request = new CreateSecondHalfMinutesRunRequest("fixture-model-run", 2024, datasetId, manifest,
            Day(1), Day(5), B2FirstHalfWeight: .25m);
        Task<SecondHalfMinutesRunSummary> Create(CreateSecondHalfMinutesRunRequest value) =>
            Runs(provider, runs => runs.CreateAsync(value, CancellationToken.None));
        await Reject(() => Create(request with { Mode = "verified" }),
            "The pilot queued a time-verified run despite lacking required observation evidence.");
        var created = await Task.WhenAll(Create(request), Create(request));
        var run = created[0];
        Check(created[1].RunId == run.RunId && run.Status == "queued" && run.TotalGames == 5 && run.ProcessedGames == 0
            && run.Definition.DatasetId == datasetId && run.Definition.ManifestHash == manifest
            && run.Definition.ReferencePublicationId == fixture.PublicationId && run.Definition.SourceHash.Length == 64
            && run.Definition.ReferenceManifestHash.Length == 64 && run.Definition.InputVersion.Length > 0
            && run.Definition.LabelVersion.Length > 0 && run.Definition.ScoringVersion.Length > 0
            && run.Definition.BaselineSettings.B2FirstHalfWeight == .25m,
            "Concurrent identical submissions did not pin one run and one set of games to the selected sources and settings.");
        await Reject(() => Create(request with { B2FirstHalfWeight = .75m }), "An idempotency key accepted different run settings.");
        var alternate = await Create(request with { IdempotencyKey = "fixture-model-different-settings", B2FirstHalfWeight = .75m });
        Check(alternate.RunId != run.RunId && alternate.Definition.BaselineSettings.B2FirstHalfWeight == .75m,
            "Changing the baseline configuration reused the old run.");
        var queuedCancelled = await Runs(provider, runs => runs.CancelAsync(alternate.RunId, CancellationToken.None));
        Check(queuedCancelled.Status == "cancelled" && queuedCancelled.ProcessedGames == 0,
            "Cancelling an unclaimed run performed work or lost the terminal state.");

        var firstPage = await Runs(provider, runs => runs.ListGamesAsync(run.RunId, 1, 1, CancellationToken.None));
        var lastPage = await Runs(provider, runs => runs.ListGamesAsync(run.RunId, 5, 1, CancellationToken.None));
        Check(firstPage.Total == 5 && firstPage.Items.Single().GameId == skippedId
            && lastPage.Total == 5 && lastPage.Items.Single().GameId == gameId,
            "The run's frozen game catalogue omitted a selected match or paged out of chronological order.");

        var gate = new RunTruthGate(gameId);
        await using var firstWorker = Provider(connection, probe: gate);
        using var timeLimit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var old = ProcessRun(firstWorker, timeLimit.Token);
        SecondHalfMinutesRunGameDetail initial;
        string frozen;
        try
        {
            await gate.TruthReached.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var predicted = await ReadRunGame(provider, run.RunId, gameId);
            var skipped = await ReadRunGame(provider, run.RunId, skippedId);
            var earlier = await ReadRunGame(provider, run.RunId, fixture.Games[3]);
            Check(predicted.Game.Status == "predicted" && predicted.Prediction is not null && predicted.Score is null
                && skipped.Game is { Status: "skipped", ErrorCode: "historical_game_excluded" }
                && earlier.Game.Status == "completed" && earlier.Score?.Revision == 1,
                "Before the first H2 query, another connection could not see a durable prediction and the preceding skipped game.");
            frozen = JsonSerializer.Serialize(predicted.Prediction);

            // New H1 data would change the digest if a replacement worker recalculated the checkpoint.
            await Sql(connection, $"""
                SET lock_timeout='3s';
                UPDATE ml.second_half_minutes_runs SET lease_expires_at=now()-interval '1 second' WHERE run_id='{run.RunId:D}';
                UPDATE nba.player_box_scores SET seconds_played=710 WHERE game_id={gameId} AND player_id={fixture.Known} AND scope_no=1;
                """);
            await using var restarted = Provider(connection);
            Check(await ProcessRun(restarted, timeLimit.Token), "A restarted worker failed to recover the expired run lease.");
            initial = await ReadRunGame(restarted, run.RunId, gameId);
            var completed = await Runs(restarted, runs => runs.ReadAsync(run.RunId, CancellationToken.None));
            Check(completed.Status == "completed" && completed.TotalGames == 5 && completed.ProcessedGames == 5
                && completed.SkippedGames == 1 && initial.Game.Status == "completed" && initial.Score?.Revision == 1
                && JsonSerializer.Serialize(initial.Prediction) == frozen
                && JsonSerializer.Serialize(await ReadRunGame(restarted, run.RunId, fixture.Games[3])) == JsonSerializer.Serialize(earlier),
                "Recovery lost the completed/skipped progress or rebuilt predictions before scoring the unfinished game.");
        }
        finally
        {
            gate.ReleaseTruth.TrySetResult();
            await old.WaitAsync(TimeSpan.FromSeconds(15));
        }
        Check(JsonSerializer.Serialize(await ReadRunGame(provider, run.RunId, gameId)) == JsonSerializer.Serialize(initial)
            && (await Create(request)).RunId == run.RunId && !await ProcessRun(provider, timeLimit.Token),
            "A stale worker changed the recovered result, or repeating a completed request created work.");
        await Sql(connection, $"UPDATE nba.player_box_scores SET seconds_played=720 WHERE game_id={gameId} AND player_id={fixture.Known} AND scope_no=1;");

        await VerifyRunRescore(connection, provider, fixture, seed, run.RunId, initial, frozen);
        await VerifyRunCancellation(connection, provider, request with
        {
            IdempotencyKey = "fixture-model-running-cancel", FromDate = Day(5), GameId = gameId
        });
    }

    private static async Task VerifyRunRescore(string connection, IServiceProvider provider,
        HistoricalPlayerDayVerification.Fixture fixture, HalftimeFixture seed, Guid runId,
        SecondHalfMinutesRunGameDetail initial, string frozen)
    {
        var gameId = fixture.Games[4];
        await Sql(connection, $"""
            UPDATE nba.player_box_scores SET seconds_played=600 WHERE game_id={gameId} AND player_id={fixture.Known} AND scope_no=3;
            UPDATE nba.game_players SET participation_status='played',status_raw=NULL WHERE game_id={gameId} AND player_id={seed.BenchId};
            INSERT INTO nba.player_box_scores (game_id,player_id,team_season_id,scope_no,source_snapshot_id,participated_in_scope,seconds_played)
            VALUES ({gameId},{seed.BenchId},{seed.HomeId},3,{seed.SnapshotId},true,120),
                   ({gameId},{seed.BenchId},{seed.HomeId},4,{seed.SnapshotId},false,NULL);
            """);
        Task<SecondHalfMinutesRunGameDetail> Rescore() => Runs(provider, runs => runs.RescoreAsync(runId, gameId, CancellationToken.None));
        var corrected = await Rescore();
        var original = await ReadRunGame(provider, runId, gameId, revision: 1);
        var labels = corrected.Score?.Evaluation.Actuals.Teams.Single(t => t.TeamSeasonId == seed.HomeId).Players;
        Check(corrected.Score?.Revision == 2 && corrected.Score.TruthHash != initial.Score?.TruthHash
            && labels?.Single(p => p.PlayerId == fixture.Known).SecondsPlayed == 1320
            && labels?.Single(p => p.PlayerId == seed.BenchId).SecondsPlayed == 120
            && JsonSerializer.Serialize(corrected.Prediction) == frozen
            && JsonSerializer.Serialize(original.Score) == JsonSerializer.Serialize(initial.Score),
            "A truth correction did not create an independent score version with identical predictions and retained old scores.");
        var sameTruth = await Task.WhenAll(Rescore(), Rescore());
        Check(sameTruth.All(s => s.Score?.Revision == 2 && s.Score.TruthHash == corrected.Score?.TruthHash),
            "Concurrent reevaluation of identical truth allocated a redundant score revision.");
        await Sql(connection, $"""
            DELETE FROM nba.player_box_scores WHERE game_id={gameId} AND player_id={seed.BenchId} AND scope_no IN (3,4);
            UPDATE nba.game_players SET participation_status='dnp',status_raw='Did Not Play' WHERE game_id={gameId} AND player_id={seed.BenchId};
            UPDATE nba.player_box_scores SET seconds_played=720 WHERE game_id={gameId} AND player_id={fixture.Known} AND scope_no=3;
            """);
    }

    private static async Task VerifyRunCancellation(string connection, IServiceProvider provider, CreateSecondHalfMinutesRunRequest request)
    {
        var gameId = request.GameId!.Value;
        var run = await Runs(provider, runs => runs.CreateAsync(request, CancellationToken.None));
        var gate = new RunTruthGate(gameId);
        await using var paused = Provider(connection, probe: gate);
        using var timeLimit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var processing = ProcessRun(paused, timeLimit.Token);
        string artifact;
        try
        {
            await gate.TruthReached.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var checkpoint = await ReadRunGame(provider, run.RunId, gameId);
            artifact = JsonSerializer.Serialize(checkpoint.Prediction);
            var cancelled = await Runs(provider, runs => runs.CancelAsync(run.RunId, CancellationToken.None));
            Check(checkpoint.Game.Status == "predicted" && checkpoint.Prediction is not null && cancelled.Status == "cancelled",
                "Running cancellation failed to revoke the run with a durable prediction checkpoint.");
        }
        finally
        {
            gate.ReleaseTruth.TrySetResult();
            await processing.WaitAsync(TimeSpan.FromSeconds(15));
        }
        var retained = await ReadRunGame(provider, run.RunId, gameId);
        Check(retained.Game.Status == "predicted" && retained.Score is null && JsonSerializer.Serialize(retained.Prediction) == artifact,
            "A cancelled worker wrote a score or dropped its prediction checkpoint.");
        var retry = await Runs(provider, runs => runs.RetryAsync(run.RunId, CancellationToken.None));
        Check(retry.RunId == run.RunId && retry.Status == "queued"
            && JsonSerializer.Serialize(retry.Definition) == JsonSerializer.Serialize(run.Definition),
            "Retry changed the run identity or pinned experiment settings.");
        Check(await ProcessRun(provider, timeLimit.Token), "The cancelled run was not claimed after retry.");
        var finished = await ReadRunGame(provider, run.RunId, gameId);
        Check(finished.Game.Status == "completed" && finished.Score?.Revision == 1
            && JsonSerializer.Serialize(finished.Prediction) == artifact,
            "Retry recomputed predictions or duplicated the initial score instead of completing the interrupted game.");
    }

    private static Task<T> Runs<T>(IServiceProvider provider, Func<ISecondHalfMinutesRuns, Task<T>> action) =>
        Call(provider, s => action(s.GetRequiredService<ISecondHalfMinutesRuns>()));

    private static Task<bool> ProcessRun(IServiceProvider provider, CancellationToken token) =>
        Call(provider, s => s.GetRequiredService<ISecondHalfMinutesRunProcessor>().ProcessNextAsync(token));

    private static Task<SecondHalfMinutesRunGameDetail> ReadRunGame(IServiceProvider provider, Guid runId, long gameId, int? revision = null) =>
        Runs(provider, runs => runs.ReadGameAsync(runId, gameId, revision, CancellationToken.None));

    private sealed class RunTruthGate(long gameId) : DbCommandInterceptor
    {
        private int _entered;
        public TaskCompletionSource TruthReached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseTruth { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("SecondHalfMinutes/actualRegulationSecondHalf", StringComparison.Ordinal)
                && command.Parameters.Cast<DbParameter>().Any(p => p.Value is long id && id == gameId)
                && Interlocked.Exchange(ref _entered, 1) == 0)
            {
                TruthReached.TrySetResult();
                await ReleaseTruth.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

}
