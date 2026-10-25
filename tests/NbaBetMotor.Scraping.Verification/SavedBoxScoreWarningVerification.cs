using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Games;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using Npgsql;

internal static class SavedBoxScoreWarningVerification
{
    // Optional local evidence: never commit or re-fetch a saved source page for this test.
    public static async Task RunAsync(string connectionString, string htmlPath)
    {
        if (new NpgsqlConnectionStringBuilder(connectionString).Database?.StartsWith("nba_scrape_workflow_test_") != true)
            throw new InvalidOperationException("Saved source verification requires an isolated database.");
        var bytes = await File.ReadAllBytesAsync(htmlPath);
        var html = Encoding.UTF8.GetString(bytes);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["ConnectionStrings:NbaBetMotor"] = connectionString }).Build();
        var registrations = new ServiceCollection();
        registrations.AddLogging(); registrations.AddInfrastructure(configuration); registrations.AddApplication();
        await using var provider = registrations.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var runs = services.GetRequiredService<IScrapeRunService>();
        var context = await runs.StartAsync(new ScrapeRequest { SeasonEndYear = 2023, Mode = "manual" });
        var teamIds = new Dictionary<string, long>();
        foreach (var code in new[] { "DEN", "UTA" })
        {
            var franchise = await services.GetRequiredService<IFranchiseRepository>().AddAsync(new Franchise { Name = code });
            var team = await services.GetRequiredService<ITeamSeasonRepository>().UpsertAsync(
                new TeamSeason { SeasonId = context.SeasonId, FranchiseId = franchise.FranchiseId, BrefCode = code, Name = code });
            teamIds.Add(code, team.TeamSeasonId);
        }
        var parser = services.GetRequiredService<IBoxScoreHtmlParser>();
        var sourcePlayers = parser.GetPlayers(html);
        var playerIds = new Dictionary<string, long>();
        foreach (var player in sourcePlayers)
            playerIds.Add(player.BrefPlayerId ?? throw new InvalidDataException("BRef source player identity is missing."), (await services.GetRequiredService<IPlayerRepository>().UpsertAsync(player)).PlayerId);
        var source = await services.GetRequiredService<ISourceSnapshotRepository>().AddAsync(new SourceSnapshot
        {
            RunId = context.RunId, Url = "https://www.basketball-reference.com/boxscores/202210190UTA.html", HttpStatus = 200,
            RawHtmlPath = Path.GetFullPath(htmlPath), BodySha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            ParserVersion = context.ParserVersion
        });
        var game = await services.GetRequiredService<IGameRepository>().AddAsync(new Game
        {
            SeasonId = context.SeasonId, BrefGameId = "202210190UTA", GameDate = new DateOnly(2022, 10, 19),
            SourceUrl = source.Url, GameType = "regular_season", CountsTowardRegularSeason = true
        });
        var batch = parser.Parse(html, new BoxScoreParseContext(game, source.SnapshotId, source.SnapshotId, teamIds, playerIds, "DEN", "UTA", null, null));
        var result = await services.GetRequiredService<IGameImportService>().ImportAsync(context, batch);
        var detail = (await services.GetRequiredService<IGameQueryService>().GetByIdAsync(result.GameId)).Detail!;
        var subject = detail.Players.Single(x => x.Name == "Nickeil Alexander-Walker");
        var warning = detail.Warnings.Single(x => x.PlayerId == subject.PlayerId && x.Statistic == "astRatio");
        if (!result.Imported || subject.Basic!.Ast != 1 || subject.Advanced!.AstRatio is not null
            || warning.RawValue != "-505.3" || warning.SourceStatistic != "ast_pct" || warning.Reason != "negative_value")
            throw new InvalidOperationException("The retained Denver/Utah source did not import with preserved basic assists and a null anomalous AST%.");
        await runs.CompleteAsync(context, new ScrapeRunOutcome(1, 0, 0));
        Console.WriteLine("Saved Denver/Utah source verification passed: actual retained HTML imported in isolation; AST=1, AST%=null, raw -505.3 and reason persisted. No source HTTP requests.");
    }
}
