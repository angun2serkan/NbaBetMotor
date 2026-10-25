using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Games;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Reviews;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using Npgsql;

internal static class SavedDataReviewVerification
{
    public static async Task RunAsync(string connectionString, string htmlPath)
    {
        if (new NpgsqlConnectionStringBuilder(connectionString).Database?.StartsWith("nba_scrape_workflow_test_") != true) throw new InvalidOperationException("Only an isolated database is allowed.");
        var bytes = await File.ReadAllBytesAsync(htmlPath); var html = Encoding.UTF8.GetString(bytes);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connectionString }).Build();
        var registrations = new ServiceCollection(); registrations.AddLogging(); registrations.AddInfrastructure(config); registrations.AddApplication();
        await using var provider = registrations.BuildServiceProvider(); await using var scope = provider.CreateAsyncScope(); var services = scope.ServiceProvider;
        var runs = services.GetRequiredService<IScrapeRunService>(); var context = await runs.StartAsync(new ScrapeRequest { SeasonEndYear = 2023, Mode = "manual" });
        var teams = services.GetRequiredService<ITeamSeasonRepository>(); var teamIds = new Dictionary<string, long>();
        foreach (var code in new[] { "HOU", "MIL" })
        {
            var team = await teams.GetByCodeAsync(context.SeasonId, code);
            if (team is null)
            {
                var previous = await teams.GetLatestByCodeAsync(code);
                var franchiseId = previous?.FranchiseId ?? (await services.GetRequiredService<IFranchiseRepository>().AddAsync(new Franchise { Name = code })).FranchiseId;
                team = await teams.UpsertAsync(new TeamSeason { SeasonId = context.SeasonId, FranchiseId = franchiseId, BrefCode = code, Name = code });
            }
            teamIds[code] = team.TeamSeasonId;
        }
        var parser = services.GetRequiredService<IBoxScoreHtmlParser>(); var playerIds = new Dictionary<string, long>();
        foreach (var player in parser.GetPlayers(html)) playerIds[player.BrefPlayerId ?? throw new InvalidDataException("BRef source player identity is missing.")] = (await services.GetRequiredService<IPlayerRepository>().UpsertAsync(player)).PlayerId;
        var source = await services.GetRequiredService<ISourceSnapshotRepository>().AddAsync(new SourceSnapshot
        {
            RunId = context.RunId,
            Url = "https://www.basketball-reference.com/boxscores/202210220MIL.html",
            HttpStatus = 200,
            RawHtmlPath = Path.GetFullPath(htmlPath),
            BodySha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            ParserVersion = context.ParserVersion
        });
        var game = await services.GetRequiredService<IGameRepository>().AddAsync(new Game
        {
            SeasonId = context.SeasonId,
            BrefGameId = "202210220MIL",
            GameDate = new(2022, 10, 22),
            SourceUrl = source.Url,
            GameType = "regular_season",
            CountsTowardRegularSeason = true
        });
        var batch = parser.Parse(html, new BoxScoreParseContext(game, source.SnapshotId, source.SnapshotId, teamIds, playerIds, "HOU", "MIL", 105, 125));
        await services.GetRequiredService<IGameImportService>().ImportAsync(context, batch);
        var review = (await services.GetRequiredService<IDataReviewRepository>().GetCurrentAsync(game.GameId, default))!;
        var detail = await services.GetRequiredService<IDataReviewService>().GetAsync(review.ReviewId);
        if (!detail.Issues.Any(x => x.Code == "line_score" && x.TeamSeasonId == teamIds["MIL"] && x.ScopeNo == 1 && x.Expected == 41 && x.Actual == 44)
            || detail.Source.TeamBoxScores.Single(x => x.TeamSeasonId == teamIds["MIL"] && x.ScopeNo == 1).Pts != 44)
            throw new InvalidOperationException("Actual Milwaukee discrepancy was not preserved for review.");
        if (detail.Source.TeamBoxScores.Single(x => x.TeamSeasonId == teamIds["HOU"] && x.ScopeNo == 0).Tov != 14
            || detail.Source.PlayerBoxScores.Where(x => x.TeamSeasonId == teamIds["HOU"] && x.ScopeNo == 0).Sum(x => x.Tov) != 12
            || detail.RemainingIssues.Any(x => !ReviewRules.IsApplicableIssue(x))
            || detail.Checklist.Any(x => !ReviewRules.IsApplicableIssue(x.Issue)))
            throw new InvalidOperationException("Houston's true total turnovers were lost or incorrectly flagged against player/quarter totals.");
        var read = (await services.GetRequiredService<IGameQueryService>().GetByIdAsync(game.GameId, 1)).Detail!;
        if (read.Teams.Any(x => x.Basic is not null) || read.Teams.Single(x => x.BrefCode == "MIL").ReportedScore != 125
            || read.LineScores.Single(x => x.TeamSeasonId == teamIds["MIL"] && x.ScopeNo == 1).Pts != 41 || read.Review?.Status != "pending")
            throw new InvalidOperationException("Real pending game leaked suspect facts or lost the trusted source score.");
        await runs.CompleteAsync(context, new(1, 0, 0));
        Console.WriteLine("Saved Houston/Milwaukee review verification passed: actual retained HTML, MIL Q1 41 vs 44, final 125 retained, original stats staged and excluded from normal queries. No source HTTP requests or guessed corrections.");
    }
}
