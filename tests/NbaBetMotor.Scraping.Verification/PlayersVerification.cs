using System.Data;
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
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Application.Games.Models;
using NbaBetMotor.Application.Players;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

internal static class PlayersVerification
{
    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        Check(settings.Database?.StartsWith("nba_scrape_workflow_test_") == true,
            "Players verification requires an isolated database.");
        var database = "nba_scrape_workflow_test_players_" + Guid.NewGuid().ToString("N")[..12];
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {database} TEMPLATE template0", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = database;
        try
        {
            var probe = new QueryProbe();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(BoxScoresController).Assembly.GetName().Name,
                ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing"
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                { ["ConnectionStrings:NbaBetMotor"] = settings.ConnectionString });
            builder.Services.AddInfrastructure(builder.Configuration);
            builder.Services.AddApplication();
            builder.Services.AddSingleton<TimeProvider>(new FixtureClock());
            builder.Services.AddDbContext<NbaDbContext>((_, options) => options.AddInterceptors(probe));
            builder.Services.AddControllers().AddApplicationPart(typeof(BoxScoresController).Assembly);
            await using var app = builder.Build();
            app.UseMiddleware<ApiExceptionMiddleware>();
            app.MapControllers();
            Fixture fixture;
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
                await db.Database.MigrateAsync();
                fixture = await SeedAsync(db);
                var layouts = scope.ServiceProvider.GetRequiredService<IDepthChartLayoutService>();
                var source = await layouts.GetAsync(fixture.FirstTeam.TeamSeasonId);
                await layouts.SaveAsync(fixture.FirstTeam.TeamSeasonId, new(source.LayoutRevisionId,
                    source.CurrentSourceVersionId, source.CurrentSourceVersionId,
                    source.Cards.GroupBy(card => card.PositionCode == "PG" ? "PF" : card.PositionCode)
                        .SelectMany(group => group.OrderBy(card => card.Order).Select((card, index) =>
                            new DepthChartLayoutPlacement(card.CardId, card.PlayerId, group.Key, (short)(index + 1)))).ToArray()));
            }
            await VerifyQueriesAsync(app.Services, fixture, probe);
            await VerifyChangingSeasonAsync(app.Services, fixture);
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            await VerifyApiAsync(client, fixture);
            await app.StopAsync();
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE {database} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine("Players verification passed: canonical uniqueness, traded/source-only/zero-second memberships, source positions, strict nullable/review-aware summaries, weighted percentages, independent recent windows, SQL paging and consistent reads, live corrections/upserts and HTTP contracts.");
    }

    private static async Task<Fixture> SeedAsync(NbaDbContext db)
    {
        var current = new Season { StartYear = 2026, EndYear = 2027, Label = "2026-27" };
        var previous = new Season { StartYear = 2025, EndYear = 2026, Label = "2025-26" };
        var firstFranchise = new Franchise { Name = "Boston Celtics" };
        var secondFranchise = new Franchise { Name = "Los Angeles Lakers" };
        var opponentFranchise = new Franchise { Name = "Miami Heat" };
        var traded = Player("Traded Canonical", "players01");
        var nameTwin = Player("Traded Canonical", "players02");
        var depthOnly = Player("Depth %_Only", "players03");
        var dnpOnly = Player("DNP Only", "players04");
        var strict = Player("Strict Null Fields", "players05");
        var reviewed = Player("Review Visibility", "players06");
        var zero = Player("Zero Attempt", "players07");
        var noBasic = Player("Missing Basic", "players08");
        var historical = Player("Historical Only", "players09");
        var unaffiliated = Player("Known Unaffiliated", "players10");
        var run = new ScrapeRun { Mode = ScrapeRunModes.Manual, Status = ScrapeRunStatuses.Succeeded,
            ParserVersion = "players-fixture" };
        db.AddRange(current, previous, firstFranchise, secondFranchise, opponentFranchise,
            traded, nameTwin, depthOnly, dnpOnly, strict, reviewed, zero, noBasic, historical, unaffiliated, run);
        await db.SaveChangesAsync();
        var first = Team(firstFranchise, current, "BOS");
        var second = Team(secondFranchise, current, "LAL");
        var opponent = Team(opponentFranchise, current, "MIA");
        var oldFirst = Team(firstFranchise, previous, "BOS");
        var oldOpponent = Team(opponentFranchise, previous, "MIA");
        var source = new SourceSnapshot { RunId = run.RunId,
            Url = "https://www.basketball-reference.com/players-fixture", ParserVersion = run.ParserVersion };
        db.Add(source);
        await db.SaveChangesAsync();
        db.AddRange(new PlayerExternalId { Provider = SourceProviders.Nba, ExternalId = "99990001", PlayerId = traded.PlayerId },
            new PlayerExternalId { Provider = SourceProviders.Espn, ExternalId = "99990002", PlayerId = traded.PlayerId });
        await AddChartAsync(first, [("PG", (short)1, traded), ("SG", (short)1, traded),
            ("SF", (short)3, depthOnly), ("SF", (short)4, nameTwin)]);
        await AddChartAsync(second, [("C", (short)1, traded)]);

        var played = new List<Game>();
        for (var i = 1; i <= 12; i++)
        {
            var team = i <= 6 ? first : second;
            var game = await AddGameAsync(db, current, team, opponent, new(2026, 10, 10 + i / 3));
            var stats = Stats(game, traded, team, source.SnapshotId, 2 * i);
            stats.SecondsPlayed = i == 1 ? 0 : 600 + i;
            stats.Fgm = 1; stats.Fga = i + 1; stats.Fg3m = 0; stats.Fg3a = 0;
            stats.Ftm = 2 * i - 2; stats.Fta = 2 * i;
            await AddPlayerAsync(db, game, traded, team, ParticipationStatuses.Played, i % 2 == 0, stats);
            // A deliberately large period row must never be counted a second time.
            if (i == 12)
            {
                db.Add(new GameScope { GameId = game.GameId, ScopeNo = 1 });
                await db.SaveChangesAsync();
                var period = Stats(game, traded, team, source.SnapshotId, 900);
                period.ScopeNo = 1; db.Add(period); await db.SaveChangesAsync();
            }
            played.Add(game);
        }
        var dnpGame = await AddGameAsync(db, current, second, opponent, new(2026, 10, 20));
        await AddPlayerAsync(db, dnpGame, traded, second, ParticipationStatuses.Dnp, false, null);
        await AddPlayerAsync(db, dnpGame, dnpOnly, second, ParticipationStatuses.Inactive, null, null);
        var oldGame = await AddGameAsync(db, previous, oldFirst, oldOpponent, new(2026, 1, 2));
        await AddPlayerAsync(db, oldGame, traded, oldFirst, ParticipationStatuses.Played, true,
            Stats(oldGame, traded, oldFirst, source.SnapshotId, 50));
        await AddPlayerAsync(db, oldGame, historical, oldFirst, ParticipationStatuses.Played, false,
            Stats(oldGame, historical, oldFirst, source.SnapshotId, 10));
        for (var i = 0; i < 2; i++)
        {
            var game = await AddGameAsync(db, current, first, opponent, new(2026, 10, 15 + i));
            var stats = Stats(game, strict, first, source.SnapshotId, 20);
            if (i == 1) stats.Pts = null;
            await AddPlayerAsync(db, game, strict, first, ParticipationStatuses.Played, i == 0 ? true : null, stats);
        }
        var reviewedGames = new List<Game>();
        for (var i = 0; i < 3; i++)
        {
            var game = await AddGameAsync(db, current, first, opponent, new(2026, 10, 15 + i));
            await AddPlayerAsync(db, game, reviewed, first, ParticipationStatuses.Played, false,
                Stats(game, reviewed, first, source.SnapshotId, i == 1 ? 900 : 20 + i * 5));
            if (i > 0)
                db.Add(new DataReviewCase { GameId = game.GameId, SourceSnapshotId = source.SnapshotId,
                    SourceFingerprint = new string('b', 64), SourceJson = "{}", Status = i == 1 ? "pending" : "draft",
                    KeepsApprovedData = i == 2, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(); reviewedGames.Add(game);
        }
        var zeroGame = await AddGameAsync(db, current, first, opponent, new(2026, 10, 18));
        var zeroStats = Stats(zeroGame, zero, first, source.SnapshotId, 0);
        zeroStats.SecondsPlayed = zeroStats.Fgm = zeroStats.Fga = zeroStats.Fg3m = zeroStats.Fg3a =
            zeroStats.Ftm = zeroStats.Fta = zeroStats.Orb = zeroStats.Drb = zeroStats.Trb = zeroStats.Ast =
            zeroStats.Stl = zeroStats.Blk = zeroStats.Tov = zeroStats.Pf = zeroStats.PlusMinus = 0;
        await AddPlayerAsync(db, zeroGame, zero, first, ParticipationStatuses.Played, false, zeroStats);
        var missingGame = await AddGameAsync(db, current, first, opponent, new(2026, 10, 19));
        await AddPlayerAsync(db, missingGame, noBasic, first, ParticipationStatuses.Played, false, null);
        db.Add(new BoxScoreCoverage { GameId = missingGame.GameId, TeamSeasonId = first.TeamSeasonId,
            ScopeNo = 0, Dataset = BoxScoreDatasets.PlayerBasic, State = BoxScoreCoverageStates.Unavailable });
        await db.SaveChangesAsync();
        foreach (var (status, type, regular) in new[]
        {
            (GameStatuses.Scheduled, GameTypes.RegularSeason, true),
            (GameStatuses.InProgress, GameTypes.RegularSeason, true),
            (GameStatuses.Final, GameTypes.Preseason, false),
            (GameStatuses.Final, GameTypes.Playoffs, false)
        })
        {
            var excluded = await AddGameAsync(db, current, first, opponent, new(2026, 10, 24), status, type, regular);
            await AddPlayerAsync(db, excluded, traded, first, ParticipationStatuses.Played, true,
                Stats(excluded, traded, first, source.SnapshotId, 800));
        }
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        return new(current, previous, first, second, opponent, oldFirst, oldOpponent, source.SnapshotId,
            traded.PlayerId, nameTwin.PlayerId, depthOnly.PlayerId, dnpOnly.PlayerId, strict.PlayerId,
            reviewed.PlayerId, zero.PlayerId, noBasic.PlayerId, historical.PlayerId, unaffiliated.PlayerId,
            played.OrderByDescending(game => game.GameDate).ThenByDescending(game => game.GameId).Select(game => game.GameId).ToArray(),
            dnpGame.GameId, oldGame.GameId, reviewedGames[1].GameId, reviewedGames[2].GameId);

        static Player Player(string name, string bref) => new() { FullName = name, BrefPlayerId = bref };
        TeamSeason Team(Franchise franchise, Season season, string code)
        {
            var team = new TeamSeason { FranchiseId = franchise.FranchiseId, SeasonId = season.SeasonId,
                Name = franchise.Name, BrefCode = code };
            db.Add(team); return team;
        }
        async Task AddChartAsync(TeamSeason team, (string Position, short Rank, Player Player)[] entries)
        {
            var version = new TeamDepthChartVersion { TeamSeasonId = team.TeamSeasonId,
                SourceSnapshotId = source.SnapshotId, ParserVersion = run.ParserVersion,
                ContentSha256 = team.TeamSeasonId.ToString("x").PadLeft(64, '0'), CreatedAt = DateTimeOffset.UtcNow };
            db.Add(version); await db.SaveChangesAsync();
            db.Add(new TeamDepthChart { TeamSeasonId = team.TeamSeasonId, CurrentVersionId = version.VersionId,
                LastSuccessfulSnapshotId = source.SnapshotId });
            db.AddRange(entries.Select(entry => new TeamDepthChartEntry { VersionId = version.VersionId,
                PositionCode = entry.Position, PositionRaw = entry.Position, SourceOrder = entry.Rank,
                PlayerId = entry.Player.PlayerId, SourcePlayerName = entry.Player.FullName }));
            await db.SaveChangesAsync();
        }
    }

    private static async Task<Game> AddGameAsync(NbaDbContext db, Season season, TeamSeason team,
        TeamSeason opponent, DateOnly date, string status = GameStatuses.Final,
        string type = GameTypes.RegularSeason, bool regular = true)
    {
        var game = new Game { SeasonId = season.SeasonId, GameDate = date, Status = status,
            GameType = type, CountsTowardRegularSeason = regular };
        db.Add(game); await db.SaveChangesAsync();
        db.AddRange(new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId,
                TeamSeasonId = team.TeamSeasonId, Side = GameSides.Home, ReportedScore = 110 },
            new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId,
                TeamSeasonId = opponent.TeamSeasonId, Side = GameSides.Away, ReportedScore = 100 },
            new GameScope { GameId = game.GameId, ScopeNo = 0 });
        await db.SaveChangesAsync(); return game;
    }

    private static async Task AddPlayerAsync(NbaDbContext db, Game game, Player player, TeamSeason team,
        string participation, bool? starter, PlayerBoxScore? stats)
    {
        db.Add(new GamePlayer { GameId = game.GameId, PlayerId = player.PlayerId, TeamSeasonId = team.TeamSeasonId,
            ParticipationStatus = participation, IsStarter = starter,
            StatusRaw = participation == ParticipationStatuses.Inactive ? "Inactive - Injury/Illness" :
                participation == ParticipationStatuses.Dnp ? "DNP - Coach's Decision" : null });
        await db.SaveChangesAsync();
        if (stats is not null) { db.Add(stats); await db.SaveChangesAsync(); }
    }

    private static PlayerBoxScore Stats(Game game, Player player, TeamSeason team, long sourceId, int points) => new()
    {
        GameId = game.GameId, PlayerId = player.PlayerId, TeamSeasonId = team.TeamSeasonId,
        ScopeNo = 0, SourceSnapshotId = sourceId, ParticipatedInScope = true, SecondsPlayed = 1200,
        Fgm = 1, Fga = 2, Fg3m = 0, Fg3a = 0, Ftm = Math.Max(points - 2, 0), Fta = Math.Max(points - 2, 0),
        Orb = 1, Drb = 2, Trb = 3, Ast = 4, Stl = 1, Blk = 0, Tov = 2, Pf = 1, Pts = points, PlusMinus = 3
    };

    private static async Task VerifyQueriesAsync(IServiceProvider services, Fixture f, QueryProbe probe)
    {
        await using var scope = services.CreateAsyncScope();
        var query = scope.ServiceProvider.GetRequiredService<IPlayerQueryService>();
        var list = await query.ListAsync(new());
        Check(list is { DefaultSeasonEndYear: 2027, SelectedSeasonEndYear: 2027, PageSize: 25 }
            && list.Items.Select(item => item.PlayerId).Distinct().Count() == list.Items.Count
            && list.Items.Any(item => item.PlayerId == f.DepthOnlyPlayerId)
            && list.Items.Any(item => item.PlayerId == f.DnpOnlyPlayerId)
            && list.Items.All(item => item.PlayerId != f.HistoricalPlayerId && item.PlayerId != f.UnaffiliatedPlayerId),
            "Players list lost depth/DNP-only membership, duplicated cards/aliases/trades, or borrowed another season.");
        var traded = list.Items.Single(item => item.PlayerId == f.TradedPlayerId);
        Check(traded.Teams.Select(team => team.TeamSeasonId).Order().SequenceEqual(new[] { f.FirstTeam.TeamSeasonId, f.SecondTeam.TeamSeasonId }.Order())
            && traded.Positions.Order().SequenceEqual(new[] { "C", "PG", "SG" }.Order())
            && traded.Positions.All(position => position != "PF")
            && traded.Teams.All(team => team.HasDepthChart && team.HasGames),
            "Player membership/positions came from editable manual cards or collapsed different source positions and teams.");
        var twinNames = await query.ListAsync(new(Search: "Traded Canonical"));
        Check(twinNames.Total == 2 && twinNames.Items.Select(item => item.PlayerId).Distinct().Count() == 2,
            "Distinct canonical players were merged by display name or source aliases created extra identities.");
        Check((await query.ListAsync(new(Search: "%_"))).Items.Select(item => item.PlayerId).SequenceEqual(new[] { f.DepthOnlyPlayerId }),
            "Player search treated literal percent/underscore as unbounded SQL wildcards.");
        var teamList = await query.ListAsync(new(TeamSeasonId: f.SecondTeam.TeamSeasonId));
        Check(teamList.Items.Any(item => item.PlayerId == f.TradedPlayerId)
            && teamList.Items.Any(item => item.PlayerId == f.DnpOnlyPlayerId)
            && teamList.Items.All(item => item.PlayerId != f.DepthOnlyPlayerId), "Team filtering did not use exact season membership.");
        var allListIds = new List<long>();
        for (var page = 1; allListIds.Count < list.Total; page++)
            allListIds.AddRange((await query.ListAsync(new(Page: page, PageSize: 2))).Items.Select(item => item.PlayerId));
        Check(allListIds.Count == list.Total && allListIds.Distinct().Count() == list.Total,
            "Player SQL pagination skipped or repeated equally named canonical records.");

        var season = await query.GetSeasonAsync(f.TradedPlayerId, 2027, new());
        Check(season.Player.PlayerId == f.TradedPlayerId && season.SelectedTeamSeasonId is null
            && season.SeasonSummary is { GamesPlayed: 12, GamesStarted: 6, GamesWithBasicBoxscore: 12,
                GamesMissingBasicBoxscore: 0, AllBasicRowsPresent: true, Pts: 156, PtsPerGame: 13 }
            && season.GameLog is { Total: 13, Page: 1, PageSize: 10 },
            "Played zero-second appearances, DNP denominator, period scope or selected-season totals are incorrect.");
        Check(Near(season.SeasonSummary.FgPct, 12m / 90m) && season.SeasonSummary.Fg3Pct is null
            && Near(season.SeasonSummary.FtPct, 132m / 156m),
            "Season shooting percentages averaged game percentages or divided zero attempts.");
        Check(season.Last5 is { GamesPlayed: 5, Pts: 100, PtsPerGame: 20 }
            && season.Last10 is { GamesPlayed: 10, Pts: 150, PtsPerGame: 15 }
            && season.GameLog.Items.First() is { ParticipationStatus: ParticipationStatuses.Dnp, HasBasicBoxscore: false }
            && season.GameLog.Items.Skip(1).Select(game => game.GameId).SequenceEqual(f.PlayedGameIds.Take(9)),
            "Recent windows included DNP/non-regular/unfinal games, or game log lacks stable reverse date/id ordering.");
        Check(season.SeasonHistory.Single(item => item.SeasonEndYear == 2026).Summary is { GamesPlayed: 1, Pts: 50 }
            && season.AvailableSeasons.Select(item => item.SeasonEndYear).SequenceEqual(new short[] { 2027, 2026 })
            && season.AvailableTeams.Count == 2,
            "History or filter options mixed seasonal identity, duplicated traded teams or lost historical continuity.");
        var second = await query.GetSeasonAsync(f.TradedPlayerId, 2027, new(f.SecondTeam.TeamSeasonId, Page: 2, PageSize: 2));
        Check(second.SelectedTeamSeasonId == f.SecondTeam.TeamSeasonId
            && second.SeasonSummary is { GamesPlayed: 6, Pts: 114, PtsPerGame: 19 }
            && second.Last5 is { GamesPlayed: 5, Pts: 100 }
            && second.Last10 is { GamesPlayed: 6, Pts: 114 }
            && second.GameLog is { Total: 7, Items.Count: 2 }
            && second.GameLog.Items.All(game => game.TeamSeasonId == f.SecondTeam.TeamSeasonId)
            && second.SeasonHistory.Single(item => item.SeasonEndYear == 2027).Summary.Pts == 156,
            "A trade/team filter was ignored or incorrectly filtered all-team career history and recent windows.");
        var paged = await query.GetSeasonAsync(f.TradedPlayerId, 2027, new(Page: 100, PageSize: 1));
        Check(paged.GameLog is { Total: 13, Items.Count: 0 }
            && paged.SeasonSummary == season.SeasonSummary && paged.Last5 == season.Last5 && paged.Last10 == season.Last10,
            "Summary/recent statistics changed with pagination or an empty page lost the selected season context.");
        var previous = await query.GetSeasonAsync(f.TradedPlayerId, 2026, new());
        Check(previous.SeasonSummary is { GamesPlayed: 1, PtsPerGame: 50 }
            && previous.GameLog.Items.Single().GameId == f.OldGameId
            && previous.AvailableTeams.Single().TeamSeasonId == f.OldFirstTeam.TeamSeasonId,
            "Historical player data borrowed current team, games or averages.");
        var chartOnly = await query.GetSeasonAsync(f.DepthOnlyPlayerId, 2027, new());
        Check(chartOnly.SeasonSummary.GamesPlayed == 0 && chartOnly.GameLog.Total == 0
            && chartOnly.Teams.Single() is { HasDepthChart: true, HasGames: false }
            && chartOnly.AvailableSeasons.Single() is { HasDepthChart: true, HasGames: false },
            "A depth-only player could not open a season profile without a fabricated appearance.");
        var dnpOnly = await query.GetSeasonAsync(f.DnpOnlyPlayerId, 2027, new());
        Check(dnpOnly.SeasonSummary.GamesPlayed == 0 && dnpOnly.GameLog.Items.Single() is
            { ParticipationStatus: ParticipationStatuses.Inactive, StatusRaw: "Inactive - Injury/Illness" },
            "DNP-only membership was hidden or converted into a zero-stat appearance.");
        var strict = await query.GetSeasonAsync(f.StrictPlayerId, 2027, new());
        Check(strict.SeasonSummary is { GamesPlayed: 2, GamesWithBasicBoxscore: 2, AllBasicRowsPresent: true,
                Pts: null, PtsPerGame: null, Ast: 8, AstPerGame: 4, GamesStarted: null },
            "Strict field/start nulls were replaced with zero or nulling one field erased complete unrelated counts.");
        var reviewed = await query.GetSeasonAsync(f.ReviewPlayerId, 2027, new());
        Check(reviewed.SeasonSummary is { GamesPlayed: 3, GamesWithBasicBoxscore: 2,
                GamesMissingBasicBoxscore: 1, AllBasicRowsPresent: false, Pts: null, PtsPerGame: null }
            && reviewed.GameLog.Items.Single(game => game.GameId == f.QuarantinedGameId) is
                { HasBasicBoxscore: false, Pts: null, BasicCoverageState: "unavailable", ReviewStatus: "pending" }
            && reviewed.GameLog.Items.Single(game => game.GameId == f.ProtectedGameId) is
                { HasBasicBoxscore: true, Pts: 30, ReviewStatus: "draft" },
            "Quarantined stats leaked into player summaries or protected approved facts disappeared.");
        var zero = await query.GetSeasonAsync(f.ZeroPlayerId, 2027, new());
        Check(zero.SeasonSummary is { GamesPlayed: 1, SecondsPlayed: 0, PtsPerGame: 0, FgPct: null,
                Fg3Pct: null, FtPct: null } && zero.GameLog.Items.Single().SecondsPlayed == 0,
            "A played zero-second row was excluded or zero attempts produced a fabricated percentage.");
        var missing = await query.GetSeasonAsync(f.NoBasicPlayerId, 2027, new());
        Check(missing.SeasonSummary is { GamesPlayed: 1, GamesMissingBasicBoxscore: 1, Pts: null }
            && missing.GameLog.Items.Single().BasicCoverageState == BoxScoreCoverageStates.Unavailable,
            "Missing basic coverage silently became zero-valued performance.");
        var empty = await query.GetSeasonAsync(f.TradedPlayerId, 2028, new());
        var known = await query.GetSeasonAsync(f.UnaffiliatedPlayerId, 2027, new());
        Check(empty is { SelectedSeasonEndYear: 2028, GameLog.Total: 0, Teams.Count: 0 }
            && empty.SeasonSummary.GamesPlayed == 0 && known.Player.PlayerId == f.UnaffiliatedPlayerId,
            "A known player empty season was rejected or silently switched to another season.");

        probe.Start();
        await query.ListAsync(new(PageSize: 1));
        var listNarrow = probe.Commands.ToArray();
        probe.Start();
        await query.ListAsync(new(Page: 2, PageSize: 5));
        Check(listNarrow.Length == probe.Commands.Count && listNarrow.Length <= 12
            && listNarrow.Any(command => command.Sql.Contains("count(", StringComparison.OrdinalIgnoreCase))
            && probe.Commands.Any(command => command.Sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)
                && command.Sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase)),
            "Player list pagination used per-player queries or materialized every matching identity before paging.");
        probe.Start();
        await query.GetSeasonAsync(f.TradedPlayerId, 2027, new(PageSize: 1));
        var narrow = probe.Commands.ToArray();
        probe.Start();
        await query.GetSeasonAsync(f.TradedPlayerId, 2027, new(Page: 2, PageSize: 5));
        Check(narrow.Length == probe.Commands.Count && narrow.Length <= 12
            && probe.Commands.Any(command => command.Sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)
                && command.Sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase))
            && probe.Commands.All(command => command.Isolation == IsolationLevel.RepeatableRead),
            "Player season read was unbounded, performed per-game queries, or combined sections from different snapshots.");
        probe.Stop();
    }

    private static async Task VerifyChangingSeasonAsync(IServiceProvider services, Fixture f)
    {
        await using var scope = services.CreateAsyncScope();
        var query = scope.ServiceProvider.GetRequiredService<IPlayerQueryService>();
        var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
        var player = await db.Players.SingleAsync(value => value.PlayerId == f.TradedPlayerId);
        var historicalBefore = (await query.GetSeasonAsync(f.TradedPlayerId, 2026, new())).SeasonSummary;
        var game = await AddGameAsync(db, f.CurrentSeason, f.SecondTeam, f.OpponentTeam, new(2026, 10, 23));
        var stats = Stats(game, player, f.SecondTeam, f.SourceSnapshotId, 26);
        await AddPlayerAsync(db, game, player, f.SecondTeam, ParticipationStatuses.Played, true, null);
        var repository = scope.ServiceProvider.GetRequiredService<IPlayerBoxScoreRepository>();
        await repository.UpsertAsync(stats);
        var added = await query.GetSeasonAsync(f.TradedPlayerId, 2027, new());
        Check(added.SeasonSummary is { GamesPlayed: 13, Pts: 182, PtsPerGame: 14 }
            && added.Last5 is { GamesPlayed: 5, Pts: 110, PtsPerGame: 22 }
            && added.GameLog.Items.First().GameId == game.GameId,
            "A newly played game did not immediately update live season/recent summaries.");
        stats.Pts = 39; stats.Ftm = stats.Fta = 37;
        await repository.UpsertAsync(stats);
        await repository.UpsertAsync(stats);
        var corrected = await query.GetSeasonAsync(f.TradedPlayerId, 2027, new());
        Check(corrected.SeasonSummary is { GamesPlayed: 13, Pts: 195, PtsPerGame: 15 }
            && corrected.GameLog.Total == 14
            && await db.PlayerBoxScores.CountAsync(value => value.GameId == game.GameId && value.PlayerId == f.TradedPlayerId && value.ScopeNo == 0) == 1
            && (await query.GetSeasonAsync(f.TradedPlayerId, 2026, new())).SeasonSummary == historicalBefore,
            "Corrections/upserts appended duplicate appearances, left stale averages, or changed historical season facts.");
        var review = await db.DataReviewCases.AsTracking().SingleAsync(value => value.GameId == f.QuarantinedGameId && value.IsCurrent);
        review.Status = "approved"; review.ApprovedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var published = await query.GetSeasonAsync(f.ReviewPlayerId, 2027, new());
        Check(published.SeasonSummary is { GamesPlayed: 3, GamesWithBasicBoxscore: 3,
                GamesMissingBasicBoxscore: 0, AllBasicRowsPresent: true, Pts: 950 }
            && published.GameLog.Items.Single(value => value.GameId == f.QuarantinedGameId) is
                { HasBasicBoxscore: true, Pts: 900, ReviewStatus: "approved" },
            "Review approval did not immediately release the accepted game into live player summaries: "
                + JsonSerializer.Serialize(new { published.SeasonSummary, published.GameLog }));
    }

    private static async Task VerifyApiAsync(HttpClient client, Fixture f)
    {
        var page = await client.GetFromJsonAsync<PlayerListResponse>("/api/players?pageSize=2");
        Check(page is { DefaultSeasonEndYear: 2027, PageSize: 2, Items.Count: 2 },
            "The player list HTTP contract did not preserve defaults and pagination.");
        var path = $"/api/players/{f.TradedPlayerId}/seasons/2027";
        var season = await client.GetFromJsonAsync<PlayerSeasonResponse>(path);
        var filtered = await client.GetFromJsonAsync<PlayerSeasonResponse>(path + $"?teamSeasonId={f.SecondTeam.TeamSeasonId}&page=2&pageSize=2");
        Check(season is { SelectedSeasonEndYear: 2027, SeasonSummary.GamesPlayed: 13, SeasonSummary.PtsPerGame: 15 }
            && filtered is { GameLog.Page: 2, GameLog.PageSize: 2 }
            && filtered.GameLog.Items.All(game => game.TeamSeasonId == f.SecondTeam.TeamSeasonId),
            "The shared player season HTTP response lost live calculations or exact team pagination.");
        var oldGame = await client.GetFromJsonAsync<GameDetailResponse>($"/api/games/{f.OldGameId}");
        Check(oldGame is { SeasonEndYear: 2026 }
            && oldGame.Players.Any(player => player.PlayerId == f.TradedPlayerId && player.TeamSeasonId == f.OldFirstTeam.TeamSeasonId),
            "Historical box-score player links lost the actual season or canonical player/team identity.");
        using (var response = await client.GetAsync($"/api/players/{f.UnaffiliatedPlayerId}/seasons/2028"))
            Check(response.IsSuccessStatusCode, "A known player without selected-season data must return an empty HTTP 200 profile.");
        foreach (var url in new[]
        {
            "/api/players?page=0", "/api/players?page=1000001", "/api/players?pageSize=0", "/api/players?pageSize=101",
            "/api/players?seasonEndYear=1946", "/api/players?teamSeasonId=0", "/api/players?search=" + new string('a', 201),
            $"/api/players?seasonEndYear=2027&teamSeasonId={f.OldFirstTeam.TeamSeasonId}",
            path + "?page=0", path + "?pageSize=101", path + "?teamSeasonId=0",
            path + $"?teamSeasonId={f.OldFirstTeam.TeamSeasonId}", $"/api/players/{f.TradedPlayerId}/seasons/1946",
            "/api/players?teamSeasonId=9223372036854775807", path + "?teamSeasonId=9223372036854775807",
            "/api/players/0/seasons/2027"
        })
        {
            using var response = await client.GetAsync(url);
            Check(response.StatusCode == HttpStatusCode.BadRequest, $"Invalid player query was not HTTP 400: {url}");
        }
        foreach (var url in new[] { "/api/players/9223372036854775807/seasons/2027" })
        {
            using var response = await client.GetAsync(url);
            Check(response.StatusCode == HttpStatusCode.NotFound, $"Unknown player identity was not HTTP 404: {url}");
        }
    }

    private sealed record Fixture(Season CurrentSeason, Season PreviousSeason, TeamSeason FirstTeam,
        TeamSeason SecondTeam, TeamSeason OpponentTeam, TeamSeason OldFirstTeam, TeamSeason OldOpponentTeam,
        long SourceSnapshotId, long TradedPlayerId, long TwinPlayerId, long DepthOnlyPlayerId, long DnpOnlyPlayerId,
        long StrictPlayerId, long ReviewPlayerId, long ZeroPlayerId, long NoBasicPlayerId, long HistoricalPlayerId,
        long UnaffiliatedPlayerId, long[] PlayedGameIds, long DnpGameId, long OldGameId,
        long QuarantinedGameId, long ProtectedGameId);
    private sealed class FixtureClock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026, 10, 25, 12, 0, 0, TimeSpan.Zero); }
    private sealed record ObservedCommand(string Sql, IsolationLevel? Isolation);
    private sealed class QueryProbe : DbCommandInterceptor
    {
        private bool _enabled;
        public List<ObservedCommand> Commands { get; } = [];
        public void Start() { Commands.Clear(); _enabled = true; }
        public void Stop() => _enabled = false;
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (_enabled) Commands.Add(new(command.CommandText, command.Transaction?.IsolationLevel));
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
    private static bool Near(decimal? actual, decimal expected) => actual is not null && Math.Abs(actual.Value - expected) < .00001m;
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
