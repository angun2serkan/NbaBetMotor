using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using Npgsql;

/// <summary>Real hosted-worker leadership with controlled processors; no model/source production occurs.</summary>
internal static class HistoricalWorkerVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Historical worker checks require an explicitly isolated workflow database.");
        _checks = 0;
        var name = Prefix + "hworkers_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = name;
        try
        {
            var firstControl = new Control("historical-worker-A", holdWork: true);
            var secondControl = new Control("historical-worker-B", holdWork: false);
            await using var first = App(settings.ConnectionString, firstControl);
            await using var second = App(settings.ConnectionString, secondControl);
            try
            {
                await first.StartAsync();
                var firstWorker = first.Services.GetRequiredService<DailyCardJobWorker>();
                await firstControl.RecoveryEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                Check(!firstWorker.IsReady && firstControl.HistoricalPolls == 0 && firstControl.PublicationPolls == 0,
                    "The shared worker became ready or polled before historical recovery completed.");
                Check(firstControl.AnnualRecoveryOrder > 0
                    && firstControl.AnnualRecoveryOrder < firstControl.DailyRecoveryOrder
                    && firstControl.DailyRecoveryOrder < firstControl.HistoricalRecoveryOrder,
                    "Recovery did not include historical processing after the existing recovery paths.");
                await second.StartAsync();
                var secondWorker = second.Services.GetRequiredService<DailyCardJobWorker>();
                using var firstClient = Client(first);
                using var secondClient = Client(second);
                Check(!await secondClient.GetFromJsonAsync<bool>("/worker-ready")
                    && secondControl.HistoricalRecoveries == 0 && secondControl.HistoricalPolls == 0 && secondControl.PublicationPolls == 0,
                    "A standby host recovered or processed historical requests without leadership.");
                Check(await LeaseCountAsync(settings.ConnectionString) == 1,
                    "The two actual HTTP hosts did not share one PostgreSQL worker lease.");

                firstControl.ReleaseRecovery.TrySetResult();
                await firstControl.WorkEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                Check(firstWorker.IsReady && await firstClient.GetFromJsonAsync<bool>("/worker-ready")
                    && !secondWorker.IsReady,
                    "The historical processor did not run under the ready leader alone.");
                Check(firstControl.AnnualPollOrder > 0 && firstControl.AnnualPollOrder < firstControl.DailyPollOrder
                    && firstControl.DailyPollOrder < firstControl.HistoricalPollOrder,
                    "Historical polling bypassed the annual/daily processing order.");
                Check(firstControl.HistoricalPolls == 1 && secondControl.HistoricalPolls == 0,
                    "The standby or duplicate polling consumed the controlled historical work.");

                await TerminateLeaseAsync(settings.ConnectionString, firstControl.Name);
                await firstControl.OwnershipCancelled.Task.WaitAsync(TimeSpan.FromSeconds(15));
                await secondControl.RecoveryEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
                Check(!firstWorker.IsReady && !secondWorker.IsReady && secondControl.HistoricalRecoveries == 1,
                    "Lease loss did not revoke readiness and invoke historical recovery on the new owner.");
                Check(secondControl.HistoricalPolls == 0 && secondControl.PublicationPolls == 0 && !firstControl.WorkFinished.Task.IsCompleted,
                    "Historical work ran before replacement recovery or the controlled former producer did not remain delayed.");
                secondControl.ReleaseRecovery.TrySetResult();
                await WaitAsync(() => secondWorker.IsReady && secondControl.HistoricalPolls > 0);
                await secondControl.PublicationEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                Check(await secondClient.GetFromJsonAsync<bool>("/worker-ready") && !firstWorker.IsReady
                    && await LeaseCountAsync(settings.ConnectionString) == 1,
                    "Historical failover did not retain exactly one ready leader and one database lease.");
                Check(secondControl.AnnualRecoveryOrder < secondControl.DailyRecoveryOrder
                    && secondControl.DailyRecoveryOrder < secondControl.HistoricalRecoveryOrder,
                    "Replacement historical polling was not preceded by the shared recovery sequence.");
                Check(secondControl.ProducedPollOrder > 0 && secondControl.FirstPublicationPollOrder > secondControl.ProducedPollOrder,
                    "The shared host failed to finalize prepared work on a turn that already found calculation work.");

                firstControl.ReleaseWork.TrySetResult();
                await firstControl.WorkFinished.Task.WaitAsync(TimeSpan.FromSeconds(15));
                Check(firstControl.FinishedWithCancelledOwnership && firstControl.HistoricalPolls == 1
                    && secondWorker.IsReady && !firstWorker.IsReady,
                    "The delayed former historical producer was not given revoked ownership or resumed concurrent polling.");
                Check(firstControl.PublicationPolls == 0 && secondControl.PublicationPolls > 0,
                    "Publication ran with revoked former ownership or was skipped by the ready replacement leader.");
                Check(await UserTableCountAsync(settings.ConnectionString) == 0,
                    "The hosted-worker wiring check unexpectedly created application storage or production data.");
            }
            finally
            {
                firstControl.ReleaseRecovery.TrySetResult(); secondControl.ReleaseRecovery.TrySetResult();
                firstControl.ReleaseWork.TrySetResult(); secondControl.ReleaseWork.TrySetResult();
                await second.StopAsync(); await first.StopAsync();
            }
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Historical worker verification passed: {_checks} isolated checks with two actual HTTP hosts, shared PostgreSQL leadership, historical recovery ordering, ownership cancellation and failover.");
    }

    private static WebApplication App(string connectionString, Control control)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        { ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        var settings = new NpgsqlConnectionStringBuilder(connectionString) { ApplicationName = control.Name };
        builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(settings.ConnectionString));
        builder.Services.AddScoped<IAnnualCardJobProcessor>(_ => new Annual(control));
        builder.Services.AddScoped<IDailyCardJobProcessor>(_ => new Daily(control));
        builder.Services.AddScoped<IHistoricalDatasetJobProcessor>(_ => new Historical(control));
        builder.Services.AddScoped<IHistoricalDatasetPublicationProcessor>(_ => new Publication(control));
        builder.Services.AddSingleton<DailyCardJobWorker>();
        builder.Services.AddHostedService(p => p.GetRequiredService<DailyCardJobWorker>());
        var app = builder.Build();
        app.MapGet("/worker-ready", (DailyCardJobWorker worker) => worker.IsReady);
        return app;
    }

    private static HttpClient Client(WebApplication app) => new()
    {
        BaseAddress = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()),
        Timeout = TimeSpan.FromSeconds(10)
    };

    private sealed class Control(string name, bool holdWork)
    {
        public string Name { get; } = name;
        public bool HoldWork { get; } = holdWork;
        public TaskCompletionSource RecoveryEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseRecovery { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource WorkEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseWork { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource OwnershipCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource WorkFinished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource PublicationEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Sequence, AnnualRecoveryOrder, DailyRecoveryOrder, HistoricalRecoveryOrder;
        public int AnnualPollOrder, DailyPollOrder, HistoricalPollOrder, HistoricalRecoveries, HistoricalPolls;
        public int PublicationPolls, FirstPublicationPollOrder, ProducedPollOrder;
        public bool FinishedWithCancelledOwnership;
    }

    private sealed class Annual(Control control) : IAnnualCardJobProcessor
    {
        public Task RecoverAsync(CancellationToken token)
        { token.ThrowIfCancellationRequested(); control.AnnualRecoveryOrder = Interlocked.Increment(ref control.Sequence); return Task.CompletedTask; }
        public Task<long?> ProcessNextAsync(CancellationToken token)
        { token.ThrowIfCancellationRequested(); control.AnnualPollOrder = Interlocked.Increment(ref control.Sequence); return Task.FromResult<long?>(null); }
    }

    private sealed class Daily(Control control) : IDailyCardJobProcessor
    {
        public Task RecoverAsync(CancellationToken token)
        { token.ThrowIfCancellationRequested(); control.DailyRecoveryOrder = Interlocked.Increment(ref control.Sequence); return Task.CompletedTask; }
        public Task<long?> ProcessNextAsync(CancellationToken token)
        { token.ThrowIfCancellationRequested(); control.DailyPollOrder = Interlocked.Increment(ref control.Sequence); return Task.FromResult<long?>(null); }
    }

    private sealed class Historical(Control control) : IHistoricalDatasetJobProcessor
    {
        public async Task RecoverAsync(CancellationToken token)
        {
            control.HistoricalRecoveryOrder = Interlocked.Increment(ref control.Sequence);
            Interlocked.Increment(ref control.HistoricalRecoveries);
            control.RecoveryEntered.TrySetResult();
            await control.ReleaseRecovery.Task.WaitAsync(token);
        }

        public async Task<long?> ProcessNextAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            control.HistoricalPollOrder = Interlocked.Increment(ref control.Sequence);
            var count = Interlocked.Increment(ref control.HistoricalPolls);
            if (!control.HoldWork)
            {
                if (count != 1) return null;
                control.ProducedPollOrder = control.HistoricalPollOrder;
                return 456;
            }
            using var registration = token.Register(() => control.OwnershipCancelled.TrySetResult());
            control.WorkEntered.TrySetResult();
            // Simulate a delayed former producer; real runtime tests verify its fenced writes separately.
            await control.ReleaseWork.Task;
            control.FinishedWithCancelledOwnership = token.IsCancellationRequested;
            control.WorkFinished.TrySetResult();
            return 123;
        }
    }

    private sealed class Publication(Control control) : IHistoricalDatasetPublicationProcessor
    {
        public Task<long?> ProcessNextAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var order = Interlocked.Increment(ref control.Sequence);
            Interlocked.CompareExchange(ref control.FirstPublicationPollOrder, order, 0);
            var count = Interlocked.Increment(ref control.PublicationPolls);
            control.PublicationEntered.TrySetResult();
            return Task.FromResult<long?>(count == 1 ? 789 : null);
        }
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!condition()) await Task.Delay(25, timeout.Token);
    }

    private static async Task<int> LeaseCountAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync();
        await using var query = new NpgsqlCommand("""
            SELECT count(*) FROM pg_locks WHERE locktype='advisory' AND granted
                AND classid=186872682 AND objid=1 AND objsubid=2
                AND database=(SELECT oid FROM pg_database WHERE datname=current_database())
            """, connection);
        return Convert.ToInt32(await query.ExecuteScalarAsync());
    }

    private static async Task<int> UserTableCountAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync();
        await using var query = new NpgsqlCommand("SELECT count(*) FROM information_schema.tables WHERE table_schema IN ('nba','ml')", connection);
        return Convert.ToInt32(await query.ExecuteScalarAsync());
    }

    private static async Task TerminateLeaseAsync(string connectionString, string applicationName)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Lease termination is restricted to a disposable database.");
        await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync();
        await using var find = new NpgsqlCommand("""
            SELECT a.pid FROM pg_locks l JOIN pg_stat_activity a ON a.pid=l.pid
            WHERE l.locktype='advisory' AND l.granted AND l.classid=186872682 AND l.objid=1 AND l.objsubid=2
                AND l.database=(SELECT oid FROM pg_database WHERE datname=current_database())
                AND a.datname=current_database() AND a.application_name=@application
            """, connection);
        find.Parameters.AddWithValue("application", applicationName);
        var pid = Convert.ToInt32(await find.ExecuteScalarAsync());
        if (pid <= 0 || pid == connection.ProcessID) throw new InvalidOperationException("The isolated leader lease session was not found.");
        await using var terminate = new NpgsqlCommand("SELECT pg_terminate_backend(@pid)", connection);
        terminate.Parameters.AddWithValue("pid", pid);
        Check(await terminate.ExecuteScalarAsync() is true, "The test leader's lease connection could not be terminated.");
    }

    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); Interlocked.Increment(ref _checks); }
}
