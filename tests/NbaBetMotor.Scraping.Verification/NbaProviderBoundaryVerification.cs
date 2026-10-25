using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.Nba;
using Npgsql;

static class NbaProviderBoundaryVerification
{
    private static int _checks;
    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        Assert(settings.Database?.StartsWith("nba_scrape_workflow_test_", StringComparison.Ordinal) == true, "Provider boundary checks require an isolated test database.");
        var database = "nba_scrape_workflow_test_provider_boundary_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {database} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = database;
        try
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:NbaBetMotor"] = settings.ConnectionString }).Build();
            var registrations = new ServiceCollection(); registrations.AddLogging(); registrations.AddInfrastructure(config);
            await using var services = registrations.BuildServiceProvider();
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
            await db.Database.MigrateAsync();
            Assert(db.ChangeTracker.QueryTrackingBehavior == QueryTrackingBehavior.NoTracking, "Identity boundaries run against real production EF tracking defaults.");
            var seed = await Seed(db);
            var resolver = new BrefGameIdentityResolver(db, scope.ServiceProvider.GetRequiredService<NbaBetMotor.Application.Abstractions.DataAccess.IUnitOfWork>());
            var known = await resolver.ResolvePlayerAsync(new Player { BrefPlayerId = "boundaryaway01", FullName = "Source display alias" });
            Assert(known?.FullName == "Boundary Away", "An already bound BRef player alias resolves by its source ID rather than display name.");
            var nbaPlayer = new Player { BrefPlayerId = null!, FullName = "NBA Unmapped Person", BirthDate = new DateOnly(1990, 1, 1) };
            db.Players.Add(nbaPlayer); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            try
            {
                await resolver.ResolvePlayerAsync(new Player { BrefPlayerId = "unmapped01", FullName = " NBA\t Unmapped   Person " });
                throw new InvalidOperationException("An unconfirmed name match created or merged a player.");
            }
            catch (InvalidDataException) { Assert(true, "An NBA-only normalized name match requires explicit BRef alias mapping before upsert."); }
            Assert(await resolver.ResolvePlayerAsync(new Player { BrefPlayerId = "different01", FullName = "NBA Unmapped Person", BirthDate = new DateOnly(1991, 1, 1) }) is null,
                "Known different birth dates do not silently identify different people as one player.");
            await db.Players.Where(player => player.PlayerId == nbaPlayer.PlayerId).ExecuteUpdateAsync(set => set.SetProperty(player => player.BrefPlayerId, "unmapped01"));
            Assert((await resolver.ResolvePlayerAsync(new Player { BrefPlayerId = "unmapped01", FullName = "NBA Unmapped Person" }))?.PlayerId == nbaPlayer.PlayerId,
                "After explicit alias mapping the BRef identity resolves to the existing NBA-only player.");
            Game Incoming(DateOnly date, string id) => new() { SeasonId = seed.Season, GameDate = date, BrefGameId = id };
            var nbaFirst = Incoming(new DateOnly(2026, 10, 26), "202610260PHI");
            Assert((await resolver.ResolveAsync(nbaFirst, seed.Away, seed.Home))?.GameId == seed.NbaOnly,
                "A later BRef scrape resolves the canonical NBA-first game instead of creating a duplicate.");
            Assert((await resolver.ResolveAsync(nbaFirst, seed.Home, seed.Away)) is null, "Swapped home/away teams cannot resolve the same fixture.");
            var wrongSeason = Incoming(nbaFirst.GameDate, nbaFirst.BrefGameId!); wrongSeason.SeasonId++;
            Assert(await resolver.ResolveAsync(wrongSeason, seed.Away, seed.Home) is null, "Fixture resolution is bounded to one season.");
            var changedBref = Incoming(new DateOnly(2026, 10, 28), "202610281PHI");
            Assert(await resolver.ResolveAsync(changedBref, seed.Away, seed.Home) is null, "An existing different BRef identity is never reassigned.");
            var timed = Incoming(new DateOnly(2026, 10, 29), "202610290PHI");
            timed.ScheduledStartAt = new DateTimeOffset(2026, 10, 29, 23, 0, 0, TimeSpan.Zero);
            Assert((await resolver.ResolveAsync(timed, seed.Away, seed.Home))?.GameId == seed.Timed, "An exact known UTC tip time supports the fixture match.");
            timed.ScheduledStartAt = timed.ScheduledStartAt.Value.AddHours(-1);
            try
            {
                await resolver.ResolveAsync(timed, seed.Away, seed.Home);
                throw new InvalidOperationException("A conflicting UTC tip time authorized another canonical game.");
            }
            catch (InvalidDataException) { Assert(true, "A conflicting known UTC tip time requires review rather than creating a duplicate canonical game."); }
            try
            {
                await resolver.ResolveAsync(Incoming(new DateOnly(2026, 10, 27), "202610270PHI"), seed.Away, seed.Home);
                throw new InvalidOperationException("Ambiguous canonical fixture resolution was accepted.");
            }
            catch (InvalidDataException) { Assert(true, "Multiple canonical candidates require explicit identity resolution."); }
            await VerifyPairLock(services, db, resolver, seed);
            var complete = await scope.ServiceProvider.GetRequiredService<IGameCompletionRepository>().GetBySeasonAsync(seed.Season);
            Assert(complete.Any(value => value.GameId == seed.BrefComplete), "Fully covered BRef facts still suppress redundant BRef requests.");
            Assert(complete.All(value => value.GameId != seed.NbaComplete), "Even complete NBA facts cannot suppress a BRef source request.");
            Assert(complete.Any(value => value.GameId == seed.BrefReview) && complete.All(value => value.GameId != seed.NbaReview),
                "Review-based BRef completion requires BRef snapshot provenance.");
            Assert(complete.All(value => value.GameId != seed.NbaOnly), "A game without BRef identity never enters the BRef completion dictionary.");
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE {database} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"NBA provider boundary verification passed: {_checks} assertions covering reverse fixture deduplication and source-specific completion.");
    }

    private sealed record Seeded(long Season, long Away, long Home, long NbaOnly, long Timed, long NbaComplete, long BrefComplete, long NbaReview, long BrefReview);
    private static async Task VerifyPairLock(IServiceProvider services, NbaDbContext firstDb, BrefGameIdentityResolver firstResolver, Seeded seed)
    {
        await using var secondScope = services.CreateAsyncScope();
        var secondDb = secondScope.ServiceProvider.GetRequiredService<NbaDbContext>();
        var secondResolver = new BrefGameIdentityResolver(secondDb, secondScope.ServiceProvider.GetRequiredService<NbaBetMotor.Application.Abstractions.DataAccess.IUnitOfWork>());
        var incoming = new Game { SeasonId = seed.Season, GameDate = new DateOnly(2026, 10, 30), BrefGameId = "202610300PHI" };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var first = firstResolver.WithFixtureLockAsync(incoming, seed.Away, seed.Home, async token =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(token);
            var game = new Game { SeasonId = seed.Season, GameDate = incoming.GameDate, GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true };
            firstDb.Games.Add(game); await firstDb.SaveChangesAsync(token);
            firstDb.GameTeams.AddRange(new GameTeam { GameId = game.GameId, SeasonId = seed.Season, TeamSeasonId = seed.Away, Side = GameSides.Away },
                new GameTeam { GameId = game.GameId, SeasonId = seed.Season, TeamSeasonId = seed.Home, Side = GameSides.Home });
            await firstDb.SaveChangesAsync(token);
            return game;
        }, deadline.Token);
        await entered.Task.WaitAsync(deadline.Token);
        var second = secondResolver.WithFixtureLockAsync(incoming, seed.Away, seed.Home, async token =>
        {
            secondEntered.SetResult();
            return await secondResolver.ResolveAsync(incoming, seed.Away, seed.Home, token);
        }, deadline.Token);
        try
        {
            await Task.Delay(60, deadline.Token);
            Assert(!secondEntered.Task.IsCompleted, "A concurrent provider cannot enter fixture matching while the shared pair transaction is open.");
        }
        finally { release.TrySetResult(); }
        var results = await Task.WhenAll(first, second);
        Assert(results[0] is not null && results[1]?.GameId == results[0]!.GameId &&
            await secondDb.Games.CountAsync(game => game.SeasonId == seed.Season && game.GameDate == incoming.GameDate, deadline.Token) == 1,
            "Pair-lock release exposes both the new canonical game and its teams before another provider resolves it.");
    }

    private static async Task<Seeded> Seed(NbaDbContext db)
    {
        var season = new Season { StartYear = 2026, EndYear = 2027, Label = "2026-27" };
        var franchises = new[] { new Franchise { Name = "Provider Away" }, new Franchise { Name = "Provider Home" } };
        db.Seasons.Add(season); db.Franchises.AddRange(franchises); await db.SaveChangesAsync();
        var away = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = franchises[0].FranchiseId, BrefCode = "CLE", Name = "Provider Away" };
        var home = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = franchises[1].FranchiseId, BrefCode = "PHI", Name = "Provider Home" };
        var players = new[] { new Player { BrefPlayerId = "boundaryaway01", FullName = "Boundary Away" }, new Player { BrefPlayerId = "boundaryhome01", FullName = "Boundary Home" } };
        db.TeamSeasons.AddRange(away, home); db.Players.AddRange(players); await db.SaveChangesAsync();
        var brefRun = new ScrapeRun { Mode = ScrapeRunModes.Manual, ParserVersion = "provider-boundary-v1", Status = ScrapeRunStatuses.Succeeded, Provider = SourceProviders.BasketballReference };
        var nbaRun = new ScrapeRun { Mode = ScrapeRunModes.Manual, ParserVersion = "provider-boundary-v1", Status = ScrapeRunStatuses.Succeeded, Provider = SourceProviders.Nba };
        db.ScrapeRuns.AddRange(brefRun, nbaRun); await db.SaveChangesAsync();
        var brefSnapshot = new SourceSnapshot { RunId = brefRun.RunId, Provider = SourceProviders.BasketballReference,
            Url = "https://www.basketball-reference.com/boxscores/202610230PHI.html", ParserVersion = brefRun.ParserVersion };
        var nbaSnapshot = new SourceSnapshot { RunId = nbaRun.RunId, Provider = SourceProviders.Nba,
            Url = "https://www.nba.com/game/cle-vs-phi-0022600006", ParserVersion = nbaRun.ParserVersion };
        db.SourceSnapshots.AddRange(brefSnapshot, nbaSnapshot); await db.SaveChangesAsync();
        var nbaComplete = await Add(22, "202610220PHI", nbaSnapshot, complete: true);
        var brefComplete = await Add(23, "202610230PHI", brefSnapshot, complete: true);
        var nbaReview = await Add(24, "202610240PHI", nbaSnapshot, review: true);
        var brefReview = await Add(25, "202610250PHI", brefSnapshot, review: true);
        var nbaOnly = await Add(26, null, nbaSnapshot);
        await Add(27, null, nbaSnapshot); await Add(27, null, nbaSnapshot);
        await Add(28, "202610280PHI", brefSnapshot);
        var timed = await Add(29, null, nbaSnapshot, start: new DateTimeOffset(2026, 10, 29, 23, 0, 0, TimeSpan.Zero));
        db.ChangeTracker.Clear();
        return new Seeded(season.SeasonId, away.TeamSeasonId, home.TeamSeasonId, nbaOnly, timed, nbaComplete, brefComplete, nbaReview, brefReview);

        async Task<long> Add(int day, string? brefId, SourceSnapshot snapshot, bool complete = false, bool review = false, DateTimeOffset? start = null)
        {
            var game = new Game { SeasonId = season.SeasonId, GameDate = new DateOnly(2026, 10, day), BrefGameId = brefId,
                ScheduledStartAt = start, GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true, Status = GameStatuses.Final, OvertimeCount = 0 };
            db.Games.Add(game); await db.SaveChangesAsync();
            db.GameTeams.AddRange(new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = away.TeamSeasonId, Side = GameSides.Away, ReportedScore = 100 },
                new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = home.TeamSeasonId, Side = GameSides.Home, ReportedScore = 101 });
            if (complete)
            {
                db.GameScopes.AddRange(Enumerable.Range(0, 5).Select(number => new GameScope { GameId = game.GameId, ScopeNo = (short)number, DurationSeconds = number == 0 ? 2880 : 720 }));
                db.GamePlayers.AddRange(new GamePlayer { GameId = game.GameId, PlayerId = players[0].PlayerId, TeamSeasonId = away.TeamSeasonId, ParticipationStatus = ParticipationStatuses.Played },
                    new GamePlayer { GameId = game.GameId, PlayerId = players[1].PlayerId, TeamSeasonId = home.TeamSeasonId, ParticipationStatus = ParticipationStatuses.Played });
                await db.SaveChangesAsync();
                foreach (var (team, player, score) in new[] { (away.TeamSeasonId, players[0].PlayerId, 100), (home.TeamSeasonId, players[1].PlayerId, 101) })
                    for (short number = 0; number < 5; number++)
                    {
                        var points = number == 0 ? score : number == 4 ? score - 75 : 25;
                        db.TeamBoxScores.Add(new TeamBoxScore { GameId = game.GameId, TeamSeasonId = team, ScopeNo = number, Pts = points, SourceSnapshotId = snapshot.SnapshotId });
                        db.PlayerBoxScores.Add(new PlayerBoxScore { GameId = game.GameId, TeamSeasonId = team, PlayerId = player, ScopeNo = number, Pts = points, SourceSnapshotId = snapshot.SnapshotId });
                        foreach (var dataset in new[] { BoxScoreDatasets.TeamBasic, BoxScoreDatasets.PlayerBasic })
                            db.BoxScoreCoverage.Add(new BoxScoreCoverage { GameId = game.GameId, TeamSeasonId = team, ScopeNo = number, Dataset = dataset, State = BoxScoreCoverageStates.Available, SourceSnapshotId = snapshot.SnapshotId });
                        if (number == 0) continue;
                        db.LineScores.Add(new LineScore { GameId = game.GameId, TeamSeasonId = team, ScopeNo = number, Pts = points, SourceSnapshotId = snapshot.SnapshotId });
                        db.BoxScoreCoverage.Add(new BoxScoreCoverage { GameId = game.GameId, TeamSeasonId = team, ScopeNo = number, Dataset = BoxScoreDatasets.LineScore, State = BoxScoreCoverageStates.Available, SourceSnapshotId = snapshot.SnapshotId });
                    }
            }
            if (review) db.DataReviewCases.Add(new DataReviewCase
            {
                GameId = game.GameId, SourceSnapshotId = snapshot.SnapshotId, SourceFingerprint = new string('a', 64), SourceJson = "{}", IssuesJson = "[]",
                Status = "approved", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
            return game.GameId;
        }
    }
    private static void Assert(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); _checks++; }
}
