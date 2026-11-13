using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Api.Controllers;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Application.Games.Models;
using NbaBetMotor.Application.Seasons;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Application.Teams;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

internal static class TeamsVerification
{
    public static async Task RunAsync(string connectionString)
    {
        Check(NbaSeasonCalendar.SeasonEndYear(new(2026, 9, 30, 23, 59, 59, TimeSpan.Zero)) == 2026
            && NbaSeasonCalendar.SeasonEndYear(new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero)) == 2027
            && NbaSeasonCalendar.SeasonEndYear(new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)) == 2027,
            "The shared season calendar changed at January instead of the October season boundary.");
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        Check(settings.Database?.StartsWith("nba_scrape_workflow_test_") == true, "Teams verification requires an isolated database.");
        var name = "nba_scrape_workflow_test_teams_" + Guid.NewGuid().ToString("N")[..12];
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = name;
        try
        {
            var probe = new QueryProbe();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            { ApplicationName = typeof(BoxScoresController).Assembly.GetName().Name, ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing" });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = settings.ConnectionString });
            builder.Services.AddInfrastructure(builder.Configuration);
            builder.Services.AddApplication();
            builder.Services.AddSingleton<TimeProvider>(new FixtureClock());
            builder.Services.AddDbContext<NbaDbContext>((_, options) => options.AddInterceptors(probe));
            builder.Services.AddControllers().AddApplicationPart(typeof(BoxScoresController).Assembly);
            await using var app = builder.Build();
            app.UseMiddleware<ApiExceptionMiddleware>();
            app.MapControllers();
            Seed seed;
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
                await db.Database.MigrateAsync();
                seed = await SeedAsync(db);
                var layouts = scope.ServiceProvider.GetRequiredService<IDepthChartLayoutService>();
                var source = await layouts.GetAsync(seed.CurrentTeamId);
                var placements = source.Cards.Select(card => new DepthChartLayoutPlacement(card.CardId, card.PlayerId,
                    card.PositionCode == "PG" ? "SF" : card.PositionCode, card.Order)).ToArray();
                await layouts.SaveAsync(seed.CurrentTeamId, new(source.LayoutRevisionId, source.CurrentSourceVersionId,
                    source.CurrentSourceVersionId, placements));
            }
            await VerifyQueriesAsync(app.Services, seed, probe);
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            await VerifyApiAsync(client, seed);
            await app.StopAsync();
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine("Teams verification passed: canonical franchise/season identity, shared depth/game context, effective layouts and player IDs, SQL pagination, completed regular-season scope, review visibility and HTTP validation.");
    }

    private static async Task<Seed> SeedAsync(NbaDbContext db)
    {
        var seasons = new short[] { 2025, 2026, 2027, 2028 }.ToDictionary(year => year,
            year => new Season { StartYear = (short)(year - 1), EndYear = year, Label = $"{year - 1}-{year % 100:00}" });
        var bos = new Franchise { Name = "Boston Celtics" };
        var lal = new Franchise { Name = "Los Angeles Lakers" };
        var mia = new Franchise { Name = "Miami Heat" };
        var decoy = new Franchise { Name = "Boston Celtics Reserve" };
        var retired = new Franchise { Name = "Seattle Retired" };
        var player = new Player { BrefPlayerId = "teamplayer01", FullName = "Shared canonical player" };
        var currentPlayer = new Player { BrefPlayerId = "teamplayer02", FullName = "Current canonical player" };
        var run = new ScrapeRun { Mode = ScrapeRunModes.Manual, Status = ScrapeRunStatuses.Succeeded, ParserVersion = "teams-fixture" };
        db.AddRange(seasons.Values); db.AddRange(bos, lal, mia, decoy, retired, player, currentPlayer, run);
        await db.SaveChangesAsync();
        var bos25 = Team(bos, 2025, "BOS", "Boston Historical Name");
        var bos26 = Team(bos, 2026, "BOS");
        var bos27 = Team(bos, 2027, "BOS");
        var bos28 = Team(bos, 2028, "BOS");
        var lal25 = Team(lal, 2025, "LAL");
        var lal27 = Team(lal, 2027, "LAL");
        var mia27 = Team(mia, 2027, "MIA");
        var decoy27 = Team(decoy, 2027, "RSV");
        var retired25 = Team(retired, 2025, "SEA");
        var source = new SourceSnapshot { RunId = run.RunId, Url = "https://www.basketball-reference.com/teams-fixture", ParserVersion = run.ParserVersion };
        db.Add(source); await db.SaveChangesAsync();
        await AddChartAsync(bos25, [("PG", (short)1, player)]);
        await AddChartAsync(bos27, [("PG", (short)1, player), ("SG", (short)1, player), ("C", (short)1, currentPlayer)]);
        await AddChartAsync(retired25, [("PG", (short)1, player)]);
        await AddChartAsync(bos28, [("C", (short)1, currentPlayer)]);
        var currentGames = new List<Game>();
        var visibility = new Dictionary<long, string>();
        for (var i = 0; i < 12; i++)
        {
            var quarantined = i == 11;
            var basicCount = i switch { 9 => 0, 10 => 1, _ => 2 };
            var game = await AddGameAsync(2027, new(2026, 10, 20 + i / 3),
                i % 2 == 0 ? bos27 : lal27, i % 2 == 0 ? lal27 : bos27,
                basicCount: basicCount, quarantined: quarantined, omitReported: i is 1 or 11, completePeriods: i == 0);
            currentGames.Add(game);
            visibility.Add(game.GameId, quarantined || basicCount == 0 ? "missing" : basicCount == 1 ? "partial" : "available");
        }
        await AddGameAsync(2027, new(2026, 10, 30), bos27, lal27, status: GameStatuses.Scheduled);
        await AddGameAsync(2027, new(2026, 10, 29), bos27, lal27, status: GameStatuses.InProgress);
        await AddGameAsync(2027, new(2026, 10, 28), bos27, lal27, gameType: GameTypes.Playoffs, regular: false);
        await AddGameAsync(2027, new(2026, 10, 27), bos27, lal27, gameType: GameTypes.Preseason, regular: false);
        var decoyGame = await AddGameAsync(2027, new(2026, 10, 31), decoy27, mia27);
        var oldGame = await AddGameAsync(2025, new(2025, 1, 1), bos25, lal25);
        await AddGameAsync(2028, new(2027, 10, 22), bos28, null);
        db.ChangeTracker.Clear();
        return new(bos.FranchiseId, bos27.TeamSeasonId, bos25.TeamSeasonId, bos26.TeamSeasonId,
            mia.FranchiseId, mia27.TeamSeasonId, lal.FranchiseId, retired.FranchiseId, player.PlayerId,
            currentGames.OrderByDescending(game => game.GameDate).ThenByDescending(game => game.GameId).Select(game => game.GameId).ToArray(),
            visibility, oldGame.GameId, decoyGame.GameId, currentGames[0].GameId, currentGames[1].GameId);

        TeamSeason Team(Franchise franchise, short year, string code, string? name = null)
        {
            var team = new TeamSeason { FranchiseId = franchise.FranchiseId, SeasonId = seasons[year].SeasonId,
                BrefCode = code, Name = name ?? franchise.Name };
            db.Add(team); return team;
        }
        async Task AddChartAsync(TeamSeason team, (string Position, short Rank, Player Player)[] entries)
        {
            var version = new TeamDepthChartVersion { TeamSeasonId = team.TeamSeasonId, SourceSnapshotId = source.SnapshotId,
                ParserVersion = "teams-fixture", ContentSha256 = team.TeamSeasonId.ToString("x").PadLeft(64, '0') };
            db.Add(version); await db.SaveChangesAsync();
            db.Add(new TeamDepthChart { TeamSeasonId = team.TeamSeasonId, CurrentVersionId = version.VersionId,
                LastSuccessfulSnapshotId = source.SnapshotId });
            db.AddRange(entries.Select(entry => new TeamDepthChartEntry { VersionId = version.VersionId,
                PositionCode = entry.Position, SourceOrder = entry.Rank, PositionRaw = entry.Position,
                PlayerId = entry.Player.PlayerId, SourcePlayerName = entry.Player.FullName }));
            await db.SaveChangesAsync();
        }
        async Task<Game> AddGameAsync(short year, DateOnly date, TeamSeason home, TeamSeason? away,
            string status = GameStatuses.Final, string gameType = GameTypes.RegularSeason, bool regular = true,
            int basicCount = 2, bool quarantined = false, bool omitReported = false, bool completePeriods = false)
        {
            var game = new Game { SeasonId = seasons[year].SeasonId, GameDate = date, Status = status,
                GameType = gameType, CountsTowardRegularSeason = regular, OvertimeCount = completePeriods ? 0 : null };
            db.Add(game); await db.SaveChangesAsync();
            var sides = new List<GameTeam> { new() { GameId = game.GameId, SeasonId = game.SeasonId,
                TeamSeasonId = home.TeamSeasonId, Side = GameSides.Home, ReportedScore = omitReported ? null : 110 } };
            if (away is not null) sides.Add(new() { GameId = game.GameId, SeasonId = game.SeasonId,
                TeamSeasonId = away.TeamSeasonId, Side = GameSides.Away, ReportedScore = omitReported ? null : 99 });
            db.AddRange(sides); db.Add(new GameScope { GameId = game.GameId, ScopeNo = 0 });
            if (completePeriods) db.AddRange(Enumerable.Range(1, 4).Select(number => new GameScope
                { GameId = game.GameId, ScopeNo = (short)number }));
            await db.SaveChangesAsync();
            db.AddRange(sides.Take(basicCount).Select(side => new TeamBoxScore { GameId = game.GameId,
                TeamSeasonId = side.TeamSeasonId, ScopeNo = 0, Pts = side.Side == GameSides.Home ? 110 : 99, SourceSnapshotId = source.SnapshotId }));
            if (completePeriods) db.AddRange(sides.SelectMany(side => Enumerable.Range(1, 4).Select(number => new LineScore
                { GameId = game.GameId, TeamSeasonId = side.TeamSeasonId, ScopeNo = (short)number,
                    Pts = side.Side == GameSides.Home ? 25 : 30, SourceSnapshotId = source.SnapshotId })));
            if (quarantined) db.Add(new DataReviewCase { GameId = game.GameId, SourceSnapshotId = source.SnapshotId,
                SourceFingerprint = new string('a', 64), SourceJson = JsonSerializer.Serialize(new GameImportBatch
                { Game = game, SourceSnapshotId = source.SnapshotId, GameTeams = sides }),
                Status = "pending", IsCurrent = true, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return game;
        }
    }

    private static async Task VerifyQueriesAsync(IServiceProvider services, Seed seed, QueryProbe probe)
    {
        await using var scope = services.CreateAsyncScope();
        var query = scope.ServiceProvider.GetRequiredService<ITeamQueryService>();
        var list = await query.ListAsync();
        Check(list.DefaultSeasonEndYear == 2027 && list.Items.Count == 4
            && list.Items.Select(team => team.FranchiseId).Distinct().Count() == 4
            && list.Items.Select(team => team.Name).SequenceEqual(new[] { "Boston Celtics", "Boston Celtics Reserve", "Los Angeles Lakers", "Miami Heat" })
            && list.Items.All(team => team.SeasonEndYear == 2027) && list.Items.All(team => team.FranchiseId != seed.RetiredFranchiseId),
            "Teams duplicated seasonal franchise rows, included retired/future-only records, or lost current teams without data.");
        var first = await query.GetSeasonAsync(seed.FranchiseId, 2027, new());
        Check(first.Team.TeamSeasonId == seed.CurrentTeamId && first.SelectedSeasonEndYear == 2027
            && first.DepthChart?.Team.TeamSeasonId == seed.CurrentTeamId && first.DepthChart.Team.SeasonEndYear == 2027,
            "Shared team response combined depth chart and games from different team-seasons.");
        Check(first.Games is { Total: 12, Page: 1, PageSize: 5 } && first.Games.Items.Select(game => game.GameId).SequenceEqual(seed.CurrentGameIds.Take(5)),
            "Default five-game pagination or completed regular-season filtering is incorrect.");
        Check(first.DepthChart is { Mode: "manual" } && first.DepthChart.Cards.Any(card => card.PositionCode == "SF")
            && first.DepthChart.Cards.All(card => card.PositionCode != "PG")
            && first.DepthChart.Cards.Count(card => card.PlayerId == seed.SharedPlayerId) == 2
            && first.DepthChart.Cards.Select(card => card.CardId).Distinct().Count() == 3,
            "The team response bypassed the effective manual layout or collapsed separate cards sharing a canonical PlayerId.");
        Check(first.AvailableSeasons.Any(season => season.SeasonEndYear == 2025 && season.TeamSeasonId == seed.OldTeamId
                && season.HasDepthChart && season.HasGames)
            && first.AvailableSeasons.Select(season => season.SeasonEndYear).SequenceEqual(first.AvailableSeasons.Select(season => season.SeasonEndYear).OrderDescending()),
            "Historical season options lost franchise continuity, union data availability or descending order.");
        var all = new List<TeamGameListItem>();
        for (var page = 1; page <= 3; page++) all.AddRange((await query.GetSeasonAsync(seed.FranchiseId, 2027, new(Page: page))).Games.Items);
        Check(all.Select(game => game.GameId).SequenceEqual(seed.CurrentGameIds) && all.Select(game => game.GameId).Distinct().Count() == 12
            && all.All(game => game.OpponentFranchiseId == seed.OpponentFranchiseId && game.OpponentName == "Los Angeles Lakers")
            && all.All(game => game.DataStatus == seed.DataStatuses[game.GameId]),
            "Pagination duplicated, skipped or text-matched a decoy franchise, or bypassed review-aware score visibility.");
        Check(all.Any(game => game is { Side: GameSides.Home, TeamScore: 110, OpponentScore: 99, Result: "W" })
            && all.Any(game => game is { Side: GameSides.Away, TeamScore: 99, OpponentScore: 110, Result: "L" })
            && all.Single(game => game.GameId == seed.CurrentGameIds[0]).ReviewStatus == "pending",
            "Home/away score/result mapping or current review metadata was lost.");
        Check(all.Single(game => game.GameId == seed.PeriodScoreGameId) is { TeamScore: 100, OpponentScore: 120, Result: "L" }
            && all.Single(game => game.GameId == seed.BoxScoreFallbackGameId) is { TeamScore: 99, OpponentScore: 110, Result: "L" }
            && all.Single(game => game.GameId == seed.CurrentGameIds[0]) is { TeamScore: null, OpponentScore: null, Result: null },
            "Team scores bypassed complete-period priority, effective box-score fallback, or review quarantine without schedule scores.");
        var old = await query.GetSeasonAsync(seed.FranchiseId, 2025, new());
        Check(old.Team.TeamSeasonId == seed.OldTeamId && old.Team.Name == "Boston Historical Name"
            && old.DepthChart?.Team.SeasonEndYear == 2025 && old.DepthChart.Cards.Single().PlayerId == seed.SharedPlayerId
            && old.Games.Items.Single().GameId == seed.OldGameId && old.Games.Items.All(game => !seed.CurrentGameIds.Contains(game.GameId)),
            "Historical selection used a current display name/team-season or mixed games/player identities across seasons.");
        var selectedEmpty = await query.GetSeasonAsync(seed.FranchiseId, 2026, new());
        Check(selectedEmpty.Team.TeamSeasonId == seed.EmptyHistoricalTeamId && selectedEmpty.DepthChart is null
            && selectedEmpty.Games is { Total: 0, Items.Count: 0 }
            && selectedEmpty.AvailableSeasons.Any(season => season.SeasonEndYear == 2026 && !season.HasDepthChart && !season.HasGames),
            "An existing selected season without either section was rejected or borrowed current-season data.");
        var noDepth = await query.GetSeasonAsync(seed.OpponentFranchiseId, 2027, new());
        Check(noDepth.DepthChart is null && noDepth.Games.Total == 12
            && noDepth.AvailableSeasons.Any(season => season.SeasonEndYear == 2027 && season.HasGames && !season.HasDepthChart),
            "A games-only season was hidden from the shared response/options.");
        var chartOnly = await query.GetSeasonAsync(seed.RetiredFranchiseId, 2025, new());
        Check(chartOnly.DepthChart is { Cards.Count: 1 } && chartOnly.Games is { Total: 0, Items.Count: 0 }
            && chartOnly.AvailableSeasons.Any(season => season.SeasonEndYear == 2025 && season.HasDepthChart && !season.HasGames),
            "A historical chart-only season was hidden or required box scores to be browsable.");
        var empty = await query.GetSeasonAsync(seed.EmptyFranchiseId, 2027, new());
        Check(empty.Team.TeamSeasonId == seed.EmptyTeamId && empty.DepthChart is null && empty.Games.Total == 1
            && empty.Games.Items.Single().GameId == seed.DecoyGameId, "A separate franchise borrowed similarly named team data.");
        var beyond = await query.GetSeasonAsync(seed.FranchiseId, 2027, new(Page: 100));
        Check(beyond.Games.Total == 12 && beyond.Games.Items.Count == 0 && beyond.DepthChart is not null,
            "An out-of-range game page lost its total or the independent depth chart section.");

        var games = scope.ServiceProvider.GetRequiredService<ITeamGameQueryService>();
        probe.Start();
        var narrow = await games.ListAsync(seed.CurrentTeamId, new(PageSize: 1));
        var narrowCount = probe.Commands.Count;
        var narrowCommands = probe.Commands.ToArray();
        probe.Start();
        var wider = await games.ListAsync(seed.CurrentTeamId, new(Page: 2, PageSize: 5));
        Check(narrow.Items.Count == 1 && wider.Items.Count == 5 && narrowCount == probe.Commands.Count && narrowCount <= 3
            && narrowCommands.Any(sql => sql.Contains("count(*)", StringComparison.OrdinalIgnoreCase))
            && narrowCommands.Any(sql => sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase))
            && probe.Commands.Any(sql => sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase) && sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase)),
            "Team games loaded all rows in memory or performed per-game queries instead of bounded SQL pagination.");
        probe.Stop();
        probe.Start();
        var summary = await query.GetSeasonSummaryAsync(seed.FranchiseId, 2027);
        Check(summary.Team.TeamSeasonId == seed.CurrentTeamId && summary.SelectedSeasonEndYear == 2027
            && summary.AvailableSeasons.Any(item => item.SeasonEndYear == 2025 && item.HasDepthChart)
            && probe.Commands.Count == 2
            && probe.Commands.All(sql => !sql.Contains("team_depth_chart_entries") && !sql.Contains("team_depth_chart_layout_entries")),
            "Team summary materialized a layout or lost seasonal navigation.");
        probe.Start();
        var independentGames = await query.GetSeasonGamesAsync(seed.FranchiseId, 2027, new(Page: 2, PageSize: 5));
        Check(independentGames.Total == 12 && independentGames.Items.Select(game => game.GameId).SequenceEqual(seed.CurrentGameIds.Skip(5).Take(5))
            && probe.Commands.Count == 3 && probe.Commands.All(sql => !sql.Contains("team_depth_chart")),
            "Independent game pagination reloads a layout or changes the selected season.");
        probe.Stop();
        foreach (var filter in new[] { new TeamGamePageFilter(Page: 0), new(Page: 1000001), new(PageSize: 0), new(PageSize: 101) })
        {
            await RejectAsync<ArgumentException>(() => query.GetSeasonAsync(seed.FranchiseId, 2027, filter));
            await RejectAsync<ArgumentException>(() => games.ListAsync(seed.CurrentTeamId, filter));
            await RejectAsync<ArgumentException>(() => query.GetSeasonGamesAsync(seed.FranchiseId, 2027, filter));
        }
        await RejectAsync<ArgumentException>(() => query.GetSeasonAsync(0, 2027, new()));
        await RejectAsync<ArgumentException>(() => query.GetSeasonAsync(seed.FranchiseId, 1946, new()));
        await RejectAsync<KeyNotFoundException>(() => query.GetSeasonAsync(long.MaxValue, 2027, new()));
        await RejectAsync<KeyNotFoundException>(() => query.GetSeasonAsync(seed.EmptyFranchiseId, 2025, new()));
    }

    private static async Task VerifyApiAsync(HttpClient client, Seed seed)
    {
        var teams = await client.GetFromJsonAsync<TeamListResponse>("/api/teams");
        Check(teams is { DefaultSeasonEndYear: 2027, Items.Count: 4 }, "The teams HTTP contract lost current-season uniqueness.");
        var path = $"/api/teams/{seed.FranchiseId}/seasons/2027";
        var first = await client.GetFromJsonAsync<TeamSeasonResponse>(path);
        var second = await client.GetFromJsonAsync<TeamSeasonResponse>(path + "?page=2&pageSize=5");
        Check(first is { SelectedSeasonEndYear: 2027, Games.PageSize: 5, Games.Total: 12 }
            && first.DepthChart is { Mode: "manual" } && second is { Games.Page: 2 }
            && second.Games.Items.Select(game => game.GameId).SequenceEqual(seed.CurrentGameIds.Skip(5).Take(5)),
            "Shared team-season HTTP responses did not retain the same depth context and paged game contract.");
        var old = await client.GetFromJsonAsync<TeamSeasonResponse>($"/api/teams/{seed.FranchiseId}/seasons/2025");
        Check(old?.DepthChart?.Cards.Single().PlayerId == seed.SharedPlayerId && old.Games.Items.Single().GameId == seed.OldGameId,
            "Historical HTTP response mixed seasons or discarded a future player-page identity.");
        var summary = await client.GetFromJsonAsync<TeamSeasonSummaryResponse>(path + "/summary");
        var games = await client.GetFromJsonAsync<TeamGameListPage>(path + "/games?page=2&pageSize=5");
        Check(summary?.Team.TeamSeasonId == first!.Team.TeamSeasonId && summary.AvailableSeasons.SequenceEqual(first.AvailableSeasons)
            && games is { Total: 12, Page: 2, PageSize: 5 }
            && games.Items.Select(item => item.GameId).SequenceEqual(second!.Games.Items.Select(item => item.GameId)),
            "Independent summary and game HTTP contracts diverge from the compatible combined endpoint.");
        foreach (var url in new[] { path + "?page=0", path + "?pageSize=101", path + "/games?page=0", path + "/games?pageSize=101",
            $"/api/teams/{seed.FranchiseId}/seasons/1946", "/api/teams/0/seasons/2027", "/api/teams/0/seasons/2027/summary" })
        { using var response = await client.GetAsync(url); Check(response.StatusCode == HttpStatusCode.BadRequest, "Invalid team pagination or identity was not HTTP 400."); }
        foreach (var url in new[] { "/api/teams/9223372036854775807/seasons/2027", $"/api/teams/{seed.EmptyFranchiseId}/seasons/2025",
            "/api/teams/9223372036854775807/seasons/2027/summary", "/api/teams/9223372036854775807/seasons/2027/games" })
        { using var response = await client.GetAsync(url); Check(response.StatusCode == HttpStatusCode.NotFound, "An unknown franchise/season was not HTTP 404."); }
    }

    private sealed record Seed(long FranchiseId, long CurrentTeamId, long OldTeamId, long EmptyHistoricalTeamId,
        long EmptyFranchiseId, long EmptyTeamId, long OpponentFranchiseId, long RetiredFranchiseId, long SharedPlayerId,
        long[] CurrentGameIds, Dictionary<long, string> DataStatuses, long OldGameId, long DecoyGameId,
        long PeriodScoreGameId, long BoxScoreFallbackGameId);
    private sealed class FixtureClock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026, 10, 25, 12, 0, 0, TimeSpan.Zero); }
    private sealed class QueryProbe : DbCommandInterceptor
    {
        private bool _enabled;
        public List<string> Commands { get; } = [];
        public void Start() { Commands.Clear(); _enabled = true; }
        public void Stop() => _enabled = false;
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (_enabled) Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
    private static async Task RejectAsync<TException>(Func<Task> action) where TException : Exception
    {
        try { await action(); } catch (TException) { return; }
        throw new InvalidOperationException($"Expected {typeof(TException).Name} was not thrown.");
    }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
