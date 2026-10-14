using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using Npgsql;

internal static class BusinessWorkflowVerification
{
    public static async Task RunAsync()
    {
        var connection = Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
            ?? throw new InvalidOperationException("Missing test connection.");
        if (new NpgsqlConnectionStringBuilder(connection).Database?.StartsWith("nba_scrape_workflow_test_") != true)
            throw new InvalidOperationException("Only the isolated test database is allowed.");
        var rawDirectory = Path.Combine(Path.GetTempPath(), "nba-workflow-html-" + Guid.NewGuid().ToString("N"));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:NbaBetMotor"] = connection,
            ["Scraping:RawHtmlDirectory"] = rawDirectory
        }).Build();
        var registrations = new ServiceCollection();
        registrations.AddLogging();
        registrations.AddInfrastructure(configuration);
        registrations.AddApplication();
        registrations.AddSingleton<IBasketballReferenceClient, FakeClient>();
        try
        {
            await using var provider = registrations.BuildServiceProvider(new ServiceProviderOptions
                { ValidateOnBuild = true, ValidateScopes = true });
            await using var scope = provider.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var runs = services.GetRequiredService<IScrapeRunService>();
            var runRepository = services.GetRequiredService<IScrapeRunRepository>();
            var context = await runs.StartAsync(new ScrapeRequest { SeasonEndYear = 2026 });
            Check(context.ScheduleUrl.AbsoluteUri == "https://www.basketball-reference.com/leagues/NBA_2026_games.html",
                "Schedule URL or NBA season label is incorrect.");
            var source = services.GetRequiredService<ISourceDocumentService>();
            var boxUri = new Uri("https://www.basketball-reference.com/boxscores/202510210OKC.html");
            var first = await source.FetchAsync(context, boxUri);
            var second = await source.FetchAsync(context, boxUri);
            Check(first.IsSuccessful && second.IsSuccessful && File.Exists(first.Snapshot.RawHtmlPath)
                && first.Snapshot.BodySha256 == second.Snapshot.BodySha256
                && first.Snapshot.RawHtmlPath == second.Snapshot.RawHtmlPath
                && first.Snapshot.SnapshotId != second.Snapshot.SnapshotId, "Immutable source capture/hash reuse failed.");
            var empty = await source.FetchAsync(context, new Uri("https://www.basketball-reference.com/empty.html"));
            Check(!empty.IsSuccessful && empty.Snapshot.HttpStatus == 200 && empty.Snapshot.ErrorText is not null
                && empty.Snapshot.RawHtmlPath is null, "Empty successful response was accepted as HTML evidence.");
            var forbidden = await source.FetchAsync(context, new Uri("https://www.basketball-reference.com/blocked.html"));
            Check(!forbidden.IsSuccessful && forbidden.Snapshot.HttpStatus == 403
                && forbidden.Snapshot.ErrorText is not null && File.Exists(forbidden.Snapshot.RawHtmlPath),
                "HTTP failure evidence was not retained.");
        
            var franchises = services.GetRequiredService<IFranchiseRepository>();
            var teams = services.GetRequiredService<ITeamSeasonRepository>();
            var players = services.GetRequiredService<IPlayerRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();
            var seasons = services.GetRequiredService<ISeasonRepository>();
            var marker = "EF-SQL transaction " + Guid.NewGuid().ToString("N");
            try
            {
                await unitOfWork.ExecuteAsync(async token =>
                {
                    await franchises.AddAsync(new Franchise { Name = marker }, token);
                    await seasons.UpsertAsync(new Season { StartYear = 1998, EndYear = 1999, Label = marker }, token);
                    throw new InvalidDataException("Mixed transaction rollback fixture.");
                });
            }
            catch (InvalidDataException) { }
            Check(!(await franchises.GetAllAsync()).Any(x => x.Name == marker)
                && await seasons.GetByEndYearAsync(1999) is null,
                "EF and raw SQL did not roll back together.");
            using (var cancellation = new CancellationTokenSource())
            {
                try
                {
                    await unitOfWork.ExecuteAsync(async token =>
                    {
                        await franchises.AddAsync(new Franchise { Name = marker }, token);
                        await seasons.UpsertAsync(new Season { StartYear = 1998, EndYear = 1999, Label = marker }, token);
                        cancellation.Cancel();
                    }, cancellation.Token);
                }
                catch (OperationCanceledException) { }
            }
            Check(!(await franchises.GetAllAsync()).Any(x => x.Name == marker)
                && await seasons.GetByEndYearAsync(1999) is null,
                "Cancellation left committed EF or SQL rows.");
            await unitOfWork.ExecuteAsync(async token =>
            {
                await franchises.AddAsync(new Franchise { Name = marker }, token);
                await seasons.UpsertAsync(new Season { StartYear = 1998, EndYear = 1999, Label = marker }, token);
            });
            Check((await franchises.GetAllAsync()).Count(x => x.Name == marker) == 1
                && (await seasons.GetByEndYearAsync(1999))?.Label == marker,
                "EF and raw SQL did not commit together or the context remained stale after rollback.");
            var databaseFailure = false;
            try
            {
                await services.GetRequiredService<IVenueRepository>().AddAsync(
                    new Venue { Name = "Invalid country fixture", CountryCode = "TOO_LONG" });
            }
            catch (PostgresException exception) when (exception.SqlState == "22001") { databaseFailure = true; }
            Check(databaseFailure && !(await services.GetRequiredService<IVenueRepository>().GetAllAsync())
                .Any(x => x.Name == "Invalid country fixture"),
                "EF repository did not preserve the database error contract or failed insert was committed.");
            Console.WriteLine("EF/SQL unit-of-work verification passed: shared commit, exception/cancellation rollback, context reuse and database error contract.");
            var homeFranchise = await franchises.AddAsync(new Franchise { Name = "Home" });
            var awayFranchise = await franchises.AddAsync(new Franchise { Name = "Away" });
            var home = await teams.UpsertAsync(new TeamSeason { SeasonId = context.SeasonId,
                FranchiseId = homeFranchise.FranchiseId, BrefCode = "OKC", Name = "Home" });
            var away = await teams.UpsertAsync(new TeamSeason { SeasonId = context.SeasonId,
                FranchiseId = awayFranchise.FranchiseId, BrefCode = "HOU", Name = "Away" });
            var homePlayer = await players.UpsertAsync(new Player { BrefPlayerId = "homepl01", FullName = "Home Player" });
            var awayPlayer = await players.UpsertAsync(new Player { BrefPlayerId = "awaypl01", FullName = "Away Player" });
            var schedule = services.GetRequiredService<IScheduleGameService>();
            var gameInput = new Game { GameDate = new DateOnly(2025, 10, 21), BrefGameId = "202510210OKC",
                SourceUrl = boxUri.AbsoluteUri, Status = GameStatuses.Final, GameType = GameTypes.RegularSeason,
                CountsTowardRegularSeason = true };
            var scheduled = (await schedule.SaveAsync(context, gameInput))!;
            Check(gameInput.GameId == 0 && gameInput.Status == GameStatuses.Final
                && scheduled.Status == GameStatuses.Scheduled && scheduled.SeasonId == context.SeasonId,
                "Schedule save mutated input or exposed final status before boxscore import.");
            Check((await schedule.SaveAsync(context, gameInput))!.GameId == scheduled.GameId,
                "Repeated known schedule row created a duplicate game.");
            var pending = (await schedule.SaveAsync(context, new Game { GameDate = new DateOnly(2025, 10, 22),
                GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true }))!;
            pending.GameDate = new DateOnly(2025, 10, 24);
            pending.Status = GameStatuses.Postponed;
            var postponed = (await schedule.SaveAsync(context, pending))!;
            Check(postponed.GameId == pending.GameId && postponed.GameDate == new DateOnly(2025, 10, 24),
                "Postponed schedule row lost its identity.");
            Check(await schedule.SaveAsync(context, new Game { GameType = GameTypes.Playoffs }) is null,
                "Playoff schedule row was accepted.");
        
            await GameWorkflowVerification.RunAsync(services, context, scheduled.GameId, home.TeamSeasonId,
                away.TeamSeasonId, homePlayer.PlayerId, awayPlayer.PlayerId, first.Snapshot.SnapshotId, second.Snapshot.SnapshotId);
            var finalBefore = (await services.GetRequiredService<IGameRepository>().GetByIdAsync(scheduled.GameId))!;
            var refreshed = (await schedule.SaveAsync(context, new Game { GameId = scheduled.GameId,
                BrefGameId = "202510210OKC", GameDate = new DateOnly(2025, 11, 2), OvertimeCount = 99,
                GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true, Status = GameStatuses.Final }))!;
            Check(refreshed.GameDate == finalBefore.GameDate && refreshed.OvertimeCount == finalBefore.OvertimeCount,
                "Schedule refresh changed a previously final game's metadata outside atomic import.");
        
            var completed = await runs.CompleteAsync(context, new ScrapeRunOutcome(1, 2, 0));
            Check(completed.Status == ScrapeRunStatuses.Succeeded && completed.FinishedAt is not null,
                "Successful run was not finalized.");
            try { await source.FetchAsync(context, boxUri); throw new InvalidOperationException("Finished run accepted new evidence."); }
            catch (InvalidOperationException e) when (e.Message.Contains("active matching")) { }
            var partial = await runs.ExecuteAsync(new ScrapeRequest { SeasonEndYear = 2026, Mode = ScrapeRunModes.Manual },
                (_, _) => Task.FromResult(new ScrapeRunOutcome(1, 0, 1, "Fixture failure.")));
            Check(partial.Run.Status == ScrapeRunStatuses.Partial && partial.Run.ErrorText == "Fixture failure.",
                "Partial run state was not recorded.");
            try { await runs.ExecuteAsync(new ScrapeRequest { SeasonEndYear = 2026 },
                (_, _) => throw new InvalidDataException("Fixture parse error.")); }
            catch (InvalidDataException) { }
            Check((await runRepository.GetRecentAsync(1))[0].Status == ScrapeRunStatuses.Failed,
                "Parser exception left run marked running.");
            using (var cancellation = new CancellationTokenSource())
            {
                try { await runs.ExecuteAsync(new ScrapeRequest { SeasonEndYear = 2026 }, (_, _) =>
                    { cancellation.Cancel(); return Task.FromResult(new ScrapeRunOutcome(0, 0, 0)); }, cancellation.Token); }
                catch (OperationCanceledException) { }
            }
            Check((await runRepository.GetRecentAsync(1))[0].Status == ScrapeRunStatuses.Failed,
                "Cancellation left run marked running.");
            try { await runs.StartAsync(new ScrapeRequest { SeasonEndYear = 2026, Mode = ScrapeRunModes.Daily });
                throw new InvalidOperationException("Daily request without source date was accepted."); }
            catch (ArgumentException) { }
            var daily = await runs.StartAsync(new ScrapeRequest { SeasonEndYear = 2026, Mode = ScrapeRunModes.Daily,
                FromDate = new DateOnly(2025, 10, 21), ToDate = new DateOnly(2025, 10, 21) });
            Check(daily.FromDate == new DateOnly(2025, 10, 21) && daily.ToDate == daily.FromDate,
                "Source schedule date was converted by server timezone.");
            await runs.CompleteAsync(daily, new ScrapeRunOutcome(0, 1, 0));
            Console.WriteLine("Workflow DI, run lifecycle, source evidence, schedule identity/final preservation, parser failure and cancellation verified without live HTTP.");
        }
        finally
        {
            if (Directory.Exists(rawDirectory)) Directory.Delete(rawDirectory, true);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

public sealed class FakeClient : IBasketballReferenceClient
{
    public Task<FetchedDocument> FetchAsync(Uri url, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(url.AbsolutePath.Contains("blocked")
            ? new FetchedDocument(url, 403, Encoding.UTF8.GetBytes("Forbidden fixture"), "HTTP 403.")
            : url.AbsolutePath.Contains("empty") ? new FetchedDocument(url, 200, [])
            : new FetchedDocument(url, 200, Encoding.UTF8.GetBytes("<html><body>Workflow fixture</body></html>")));
    }
}
