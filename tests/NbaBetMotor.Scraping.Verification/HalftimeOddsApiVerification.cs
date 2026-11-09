using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Api.Controllers;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application.Halftime;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

internal static class HalftimeOddsApiVerification
{
    private const string GamesPath = "/api/halftime/games";
    private const string BeforeMidnight = "0022600189";
    private const string AfterMidnight = "0022600190";
    private const string CorrectedGameId = "0022600192";
    private const string RetryGame = "0022600301";
    private const string PartialGame = "0022600302";
    private const string MissedGame = "0022600303";
    private const string FutureGame = "0022600304";
    private static readonly TimeSpan IstanbulOffset = TimeSpan.FromHours(3);
    private static readonly DateTimeOffset RecordedAt = new(2026, 11, 8, 7, 0, 0, TimeSpan.Zero);

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        Check(settings.Database?.StartsWith("nba_scrape_workflow_test_", StringComparison.Ordinal) == true,
            "Halftime API checks require an isolated PostgreSQL test database.");
        var database = "nba_scrape_workflow_test_halftime_" + Guid.NewGuid().ToString("N")[..12];
        var diagnosticFile = Path.Combine(Path.GetTempPath(), database + ".jsonl");
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {database} TEMPLATE template0", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = database;
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(HalftimeOddsController).Assembly.GetName().Name,
                ContentRootPath = Path.GetTempPath(),
                EnvironmentName = "Testing"
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:NbaBetMotor"] = settings.ConnectionString,
                ["Halftime:DiagnosticFile"] = diagnosticFile,
                ["Halftime:NormalIntervalSeconds"] = "15",
                ["Halftime:FastIntervalSeconds"] = "5"
            });
            var clock = new TestClock(RecordedAt);
            builder.Services.AddInfrastructure(builder.Configuration);
            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddControllers().AddApplicationPart(typeof(HalftimeOddsController).Assembly);
            await using var app = builder.Build();
            app.UseMiddleware<ApiExceptionMiddleware>();
            app.MapControllers();

            await using (var scope = app.Services.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<NbaDbContext>().Database.MigrateAsync();

            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(15) };
            await VerifyAsync(client, app.Services);
            await VerifyManagementAsync(client, app.Services, clock);
            await VerifyOvernightTrackingAsync(client, app.Services, clock);
            await app.StopAsync();
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {database} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
            File.Delete(diagnosticFile);
        }
        Console.WriteLine("Halftime API verification passed: Istanbul nights, manual odds, overnight worker, retry diagnostics, partial capture and Q3 exclusion.");
    }

    private static async Task VerifyOvernightTrackingAsync(HttpClient client, IServiceProvider services, TestClock clock)
    {
        var firstCheck = new DateTimeOffset(2026, 11, 8, 21, 50, 0, TimeSpan.Zero);
        var fixtures = new Dictionary<string, RegisterHalftimeGameRequest>
        {
            [RetryGame] = new("Indiana Pacers", "Denver Nuggets", firstCheck.AddMinutes(-95)),
            [PartialGame] = new("Atlanta Hawks", "Brooklyn Nets", firstCheck.AddMinutes(-50)),
            [MissedGame] = new("Cleveland Cavaliers", "New York Knicks", firstCheck.AddMinutes(-80)),
            [FutureGame] = new("Phoenix Suns", "Houston Rockets", firstCheck.AddMinutes(130)),
        };
        foreach (var (id, fixture) in fixtures)
        {
            using var registration = await client.PutAsJsonAsync($"{GamesPath}/{id}", fixture);
            Check(registration.StatusCode == HttpStatusCode.OK, "Each overnight fixture registers before tracking.");
        }

        clock.UtcNow = firstCheck;
        await SaveAsync(client, $"{GamesPath}/{RetryGame}/odds",
            new SaveHalftimeOddsRequest(Guid.NewGuid(), firstCheck, null, [new(219.5m, 1.87m, 1.82m)], null));
        var source = new OvernightLiveSource(fixtures);
        using var worker = ActivatorUtilities.CreateInstance<HalftimeObserverWorker>(services, source);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await worker.StartAsync(deadline.Token);
        try
        {
            var retry = await WaitForTrackingAsync(client, RetryGame, "source-error", deadline.Token);
            var pending = await WaitForTrackingAsync(client, PartialGame, "watching", deadline.Token);
            var missed = await WaitForTrackingAsync(client, MissedGame, "missed", deadline.Token);
            Check(retry is { AttemptCount: 1, Observation: null } && retry.LastCheckedAtUtc == firstCheck
                && retry.NextCheckAtUtc == firstCheck.AddSeconds(15)
                && retry.Diagnostics is [{ Stage: "access", Level: "error", Message: "NBA kaynağı HTTP 403 döndürdü." }],
                "An NBA access error is recorded with its safe diagnostic and next check.");
            Check(pending is { AttemptCount: 1, Observation: null } && pending.NextCheckAtUtc == firstCheck.AddSeconds(5),
                "A partial halftime response stays pending while the worker waits for full statistics.");
            Check(missed is { AttemptCount: 1, Observation: null, NextCheckAtUtc: null },
                "A match first seen in Q3 has no halftime snapshot even with a complete later box score.");

            clock.UtcNow = firstCheck.AddSeconds(5);
            var partial = await WaitForTrackingAsync(client, PartialGame, "partial", deadline.Token);
            Check(partial is { AttemptCount: 2, Observation.HomeScore: 57, Observation.AwayScore: 53 }
                && partial.Observation.ConfirmedAtUtc == firstCheck && partial.Observation.ObservedAtUtc == firstCheck
                && partial.Observation.RecordedAtUtc == clock.UtcNow && partial.Observation.Statistics?.Home.Stats?.Pts == 57,
                "Q3 finalizes only the saved partial halftime read, including its original score and read time.");
            Check(source.CallsFor(RetryGame) == 1, "An access error waits for the scheduled retry.");

            clock.UtcNow = firstCheck.AddSeconds(15);
            var captured = await WaitForTrackingAsync(client, RetryGame, "captured", deadline.Token);
            Check(captured is { AttemptCount: 2, NextCheckAtUtc: null, Observation.HomeScore: 57, Observation.AwayScore: 53 }
                && captured.Observation.ConfirmedAtUtc == clock.UtcNow && captured.Observation.ObservedAtUtc == clock.UtcNow
                && captured.Observation.Statistics?.Home.Players is [{ Name: "Fixture player", Played: true }]
                && captured.Diagnostics.Count == 2 && captured.Diagnostics.Any(row => row.Level == "error" && row.OccurredAtUtc == firstCheck)
                && captured.Diagnostics.Any(row => row.Stage == "box-score" && row.OccurredAtUtc == clock.UtcNow),
                "The successful retry retains earlier failure diagnostics and exposes the new halftime statistics.");

            var future = await client.GetFromJsonAsync<HalftimeTrackingDetail>($"{GamesPath}/{FutureGame}/nba-observation", deadline.Token);
            Check(future is { Status: "waiting", AttemptCount: 0, LastCheckedAtUtc: null, Observation: null, Diagnostics.Count: 0 }
                && source.CallsFor(FutureGame) == 0 && source.CallsFor(MissedGame) == 1,
                "The future fixture is untouched and the missed fixture is terminal.");

            var night = await client.GetFromJsonAsync<HalftimeGameResponse[]>($"{GamesPath}?night=2026-11-08", deadline.Token)
                ?? throw new InvalidOperationException("Overnight game list is missing.");
            Check(night.Single(row => row.NbaGameId == RetryGame) is
                { NbaTrackingStatus: "captured", HasNbaObservation: true, HalftimeHomeScore: 57, OddsObservationCount: 1 }
                && night.Single(row => row.NbaGameId == PartialGame) is { NbaTrackingStatus: "partial", OddsObservationCount: 0 }
                && night.Single(row => row.NbaGameId == MissedGame) is { NbaTrackingStatus: "missed", HasNbaObservation: false },
                "The same Istanbul night lists pre- and post-midnight fixtures with independent NBA and manual odds states.");
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    private static async Task<HalftimeTrackingDetail> WaitForTrackingAsync(
        HttpClient client, string nbaGameId, string status, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                var detail = await client.GetFromJsonAsync<HalftimeTrackingDetail>(
                    $"{GamesPath}/{nbaGameId}/nba-observation", cancellationToken);
                if (detail?.Status == status) return detail;
                await Task.Delay(30, cancellationToken);
            }
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException($"Game {nbaGameId} did not reach tracking status '{status}'.", exception);
        }
    }

    private static async Task VerifyManagementAsync(HttpClient client, IServiceProvider services, TestClock clock)
    {
        var originalPath = $"{GamesPath}/{AfterMidnight}";
        var correctedPath = $"{GamesPath}/{CorrectedGameId}";
        var originalOdds = await client.GetFromJsonAsync<HalftimeOddsResponse[]>($"{originalPath}/odds");
        var originalTotal = originalOdds?.Single() ?? throw new InvalidOperationException("The existing totals submission is missing.");
        var handicap = new HandicapOddsLine(3.5m, "team1", 1.85m, 1.80m);
        var submission = new SaveHalftimeOddsRequest(Guid.NewGuid(), originalTotal.ObservedAtUtc.AddMinutes(1), true, null, [handicap]);
        var originalHandicap = await SaveAsync(client, $"{originalPath}/odds", submission);

        var scheduledStartAtUtc = new DateTimeOffset(2026, 11, 7, 21, 30, 0, TimeSpan.Zero);
        var swapped = new { NbaGameId = AfterMidnight, HomeTeam = "Brooklyn Nets", AwayTeam = "Atlanta Hawks", ScheduledStartAtUtc = scheduledStartAtUtc };
        clock.UtcNow = RecordedAt.AddMinutes(1);
        using var swap = await client.PatchAsJsonAsync(originalPath, swapped);
        Check(swap.StatusCode == HttpStatusCode.OK, "An exact home/away swap is allowed for a manual fixture.");
        var swappedGame = await swap.Content.ReadFromJsonAsync<HalftimeGameResponse>();
        Check(swappedGame is { HomeTeam: "Brooklyn Nets", AwayTeam: "Atlanta Hawks", OddsObservationCount: 2 },
            "The swapped fixture returns the corrected home and away names.");
        var swappedOdds = await client.GetFromJsonAsync<HalftimeOddsResponse[]>($"{originalPath}/odds");
        var swappedHandicap = swappedOdds?.Single(row => row.SubmissionId == submission.SubmissionId);
        Check(swappedHandicap is { Team1IsHome: false } && swappedHandicap.Handicaps.SequenceEqual([handicap])
            && swappedHandicap.RecordedAtUtc > originalHandicap.RecordedAtUtc,
            "HMS 1 still refers to Atlanta after Atlanta moves to the away side; handicap side and prices are preserved.");
        var swappedTotal = swappedOdds?.Single(row => row.SubmissionId == originalTotal.SubmissionId);
        Check(swappedTotal is { Team1IsHome: null } && swappedTotal.RecordedAtUtc == originalTotal.RecordedAtUtc,
            "The home/away correction does not assign a team to an existing totals-only submission.");

        using var rename = await client.PatchAsJsonAsync(originalPath, swapped with { NbaGameId = CorrectedGameId });
        Check(rename.StatusCode == HttpStatusCode.OK, "An unprotected manual fixture's official game ID can be corrected.");
        var renamed = await rename.Content.ReadFromJsonAsync<HalftimeGameResponse>();
        Check(renamed is { NbaGameId: CorrectedGameId, OddsObservationCount: 2 }, "Both submissions follow the corrected NBA game ID.");
        using var oldGame = await client.GetAsync($"{originalPath}/odds");
        Check(oldGame.StatusCode == HttpStatusCode.NotFound, "The former ID no longer exposes odds.");
        var movedOdds = await client.GetFromJsonAsync<HalftimeOddsResponse[]>($"{correctedPath}/odds");
        var movedHandicap = movedOdds?.Single(row => row.SubmissionId == submission.SubmissionId)
            ?? throw new InvalidOperationException("The moved handicap submission is missing.");
        Check(movedOdds!.Length == 2 && movedOdds.Any(row => row.SubmissionId == originalTotal.SubmissionId)
            && movedHandicap.Team1IsHome == false && movedHandicap.Handicaps.SequenceEqual([handicap])
            && movedHandicap.RecordedAtUtc == swappedHandicap?.RecordedAtUtc,
            "The corrected ID preserves both submission IDs and the handicap's association with Atlanta.");

        var editPath = $"{correctedPath}/odds/{movedHandicap.SubmissionId}";
        var originalVersionPath = WithExpectedVersion(editPath, movedHandicap.RecordedAtUtc);
        clock.UtcNow = RecordedAt.AddMinutes(5);
        var newTotal = new TotalOddsLine(219.5m, 1.87m, 1.82m);
        var updated = submission with { ObservedAtUtc = movedHandicap.ObservedAtUtc.AddMinutes(2), Team1IsHome = null, Totals = [newTotal], Handicaps = null };
        using var edit = await client.PutAsJsonAsync(originalVersionPath, updated);
        Check(edit.StatusCode == HttpStatusCode.OK, "An odds edit with the current recorded timestamp succeeds.");
        var edited = await edit.Content.ReadFromJsonAsync<HalftimeOddsResponse>()
            ?? throw new InvalidOperationException("The edit response is missing.");
        Check(edited.SubmissionId == movedHandicap.SubmissionId && edited.ObservedAtUtc == updated.ObservedAtUtc
            && edited.RecordedAtUtc == clock.UtcNow && edited.RecordedAtUtc > movedHandicap.RecordedAtUtc
            && edited.Team1IsHome is null && edited.Totals.SequenceEqual([newTotal]) && edited.Handicaps.Count == 0,
            "The edit keeps the submission ID, updates observed and recorded times, and replaces its odds and team order.");

        var currentVersionPath = WithExpectedVersion(editPath, edited.RecordedAtUtc);
        using var staleEdit = await client.PutAsJsonAsync(originalVersionPath, updated with { Totals = [new(222.5m, 1.85m, 1.75m)] });
        using var invalidEdit = await client.PutAsJsonAsync(currentVersionPath, updated with { Totals = [newTotal, new(220.5m, 0.99m, 1.83m)] });
        using var staleDelete = await client.DeleteAsync(originalVersionPath);
        Check(staleEdit.StatusCode == HttpStatusCode.Conflict && invalidEdit.StatusCode == HttpStatusCode.BadRequest
            && staleDelete.StatusCode == HttpStatusCode.Conflict,
            "An invalid replacement or stale edit/delete cannot overwrite the current submission.");
        var remainingOdds = await client.GetFromJsonAsync<HalftimeOddsResponse[]>($"{correctedPath}/odds");
        var remainingEdit = remainingOdds?.Single(row => row.SubmissionId == edited.SubmissionId);
        Check(remainingOdds is { Length: 2 } && remainingEdit is not null && remainingEdit.RecordedAtUtc == edited.RecordedAtUtc
            && remainingEdit.Totals.SequenceEqual([newTotal]) && remainingEdit.Handicaps.Count == 0,
            "Failed edits and deletes leave the complete edited observation and the unrelated observation intact.");

        using var deleteOdds = await client.DeleteAsync(currentVersionPath);
        Check(deleteOdds.StatusCode == HttpStatusCode.NoContent, "Deleting the odds using its current version succeeds.");
        var afterOddsDelete = await client.GetFromJsonAsync<HalftimeOddsResponse[]>($"{correctedPath}/odds");
        Check(afterOddsDelete is [{ SubmissionId: var remainingId }] && remainingId == originalTotal.SubmissionId,
            "Deleting one submission leaves the other submission intact.");

        using var staleGameDelete = await client.DeleteAsync($"{correctedPath}?expectedOddsObservationCount=2");
        Check(staleGameDelete.StatusCode == HttpStatusCode.Conflict, "A stale observation count prevents fixture deletion.");
        var protectedPath = $"{GamesPath}/{BeforeMidnight}";
        using var protectedPatch = await client.PatchAsJsonAsync(protectedPath, new
        {
            NbaGameId = "0022600193", HomeTeam = "Indiana Pacers", AwayTeam = "Denver Nuggets", ScheduledStartAtUtc = scheduledStartAtUtc
        });
        using var protectedDelete = await client.DeleteAsync($"{protectedPath}?expectedOddsObservationCount=2");
        Check(protectedPatch.StatusCode == HttpStatusCode.Conflict && protectedDelete.StatusCode == HttpStatusCode.Conflict,
            "An NBA halftime observation protects its fixture from editing or deletion.");
        using var deleteGame = await client.DeleteAsync($"{correctedPath}?expectedOddsObservationCount=1");
        Check(deleteGame.StatusCode == HttpStatusCode.NoContent, "Deleting the manual fixture with the current count succeeds.");
        using var missing = await client.GetAsync($"{correctedPath}/odds");
        Check(missing.StatusCode == HttpStatusCode.NotFound, "The deleted fixture no longer exposes odds.");

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
        Check(!await db.HalftimeGames.AnyAsync(game => game.NbaGameId == AfterMidnight || game.NbaGameId == CorrectedGameId)
            && await db.HalftimeObservations.AnyAsync(row => row.NbaGameId == BeforeMidnight)
            && await db.ManualHalftimeOddsObservations.CountAsync() == 2 && await db.ManualHalftimeOddsLines.CountAsync() == 8,
            "PostgreSQL retains only the protected fixture's observations and lines after both deletions.");
    }

    private static string WithExpectedVersion(string path, DateTimeOffset version) =>
        $"{path}?expectedRecordedAtUtc={Uri.EscapeDataString(version.ToString("O", CultureInfo.InvariantCulture))}";

    private static async Task VerifyAsync(HttpClient client, IServiceProvider services)
    {
        var firstTipoff = new DateTimeOffset(2026, 11, 7, 23, 30, 0, IstanbulOffset);
        var secondTipoff = new DateTimeOffset(2026, 11, 8, 0, 30, 0, IstanbulOffset);
        var canonicalGameId = await SeedCanonicalGameAsync(services, firstTipoff.ToUniversalTime());
        var firstGame = new RegisterHalftimeGameRequest("Indiana Pacers", "Denver Nuggets", firstTipoff);
        var secondGame = new RegisterHalftimeGameRequest("Atlanta Hawks", "Brooklyn Nets", secondTipoff);
        using var firstRegistration = await client.PutAsJsonAsync($"{GamesPath}/{BeforeMidnight}", firstGame);
        using var secondRegistration = await client.PutAsJsonAsync($"{GamesPath}/{AfterMidnight}", secondGame);
        Check(firstRegistration.StatusCode == HttpStatusCode.OK && secondRegistration.StatusCode == HttpStatusCode.OK,
            "Manual fixtures register without the NBA worker, with or without an existing canonical game.");
        using var nextNightRegistration = await client.PutAsJsonAsync($"{GamesPath}/0022600191",
            new RegisterHalftimeGameRequest("Cleveland Cavaliers", "New York Knicks",
                new DateTimeOffset(2026, 11, 8, 12, 0, 0, IstanbulOffset)));
        Check(nextNightRegistration.StatusCode == HttpStatusCode.OK, "An exact noon fixture can be registered for the next night.");

        var firstObservedAt = firstTipoff.AddHours(1);
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
            db.HalftimeObservations.Add(new HalftimeObservation
            {
                NbaGameId = BeforeMidnight,
                ConfirmedAtUtc = firstObservedAt.AddMinutes(-1).ToUniversalTime(),
                ObservedAtUtc = firstObservedAt.ToUniversalTime(),
                RecordedAtUtc = firstObservedAt.ToUniversalTime(),
                HomeScore = 56,
                AwayScore = 54
            });
            await db.SaveChangesAsync();
        }

        var firstPath = $"{GamesPath}/{BeforeMidnight}/odds";
        var secondPath = $"{GamesPath}/{AfterMidnight}/odds";
        var totals = new TotalOddsLine[] { new(211.5m, 1.85m, 1.80m), new(212.5m, null, 1.72m) };
        var handicaps = new HandicapOddsLine[] { new(3.5m, "team1", 1.89m, 1.76m), new(3.5m, "team2", 1.78m, 1.91m) };
        var submission = new SaveHalftimeOddsRequest(Guid.NewGuid(), firstObservedAt, false, totals, handicaps);
        var firstSaves = await Task.WhenAll(SaveAsync(client, firstPath, submission), SaveAsync(client, firstPath, submission));
        foreach (var saved in firstSaves)
        {
            Check(saved.SubmissionId == submission.SubmissionId && saved.Source == "bilyoner_manual" && saved.Team1IsHome == false,
                "Both concurrent submissions return the same manual observation and preserve Bilyoner team order.");
            Check(saved.ObservedAtUtc == firstObservedAt && saved.ObservedAtUtc.Offset == TimeSpan.Zero && saved.RecordedAtUtc == RecordedAt,
                "A late manual entry stores the earlier observation and the server recording time separately in UTC.");
            Check(saved.Totals.Count == totals.Length && saved.Totals.ToHashSet().SetEquals(totals)
                && saved.Handicaps.Count == handicaps.Length && saved.Handicaps.ToHashSet().SetEquals(handicaps),
                "Multiple total lines and equal handicap magnitudes on opposite sides are preserved exactly.");
        }

        using var changed = await client.PostAsJsonAsync(firstPath, submission with { Totals = [new(211.5m, 1.86m, 1.80m)] });
        Check(changed.StatusCode == HttpStatusCode.Conflict, "A reused submission ID with changed content is rejected.");
        var later = await SaveAsync(client, firstPath, submission with { SubmissionId = Guid.NewGuid(), ObservedAtUtc = firstObservedAt.AddMinutes(1) });
        Check(later.SubmissionId != submission.SubmissionId && later.ObservedAtUtc > firstSaves[0].ObservedAtUtc,
            "A later observation with a new submission ID is kept independently.");

        var missingTeamOrder = submission with { SubmissionId = Guid.NewGuid(), Team1IsHome = null };
        var invalidLaterLine = submission with { SubmissionId = Guid.NewGuid(), Totals = [totals[0], new(212.5m, 0.99m, 1.72m)] };
        foreach (var invalid in new[] { missingTeamOrder, invalidLaterLine })
        {
            using var rejected = await client.PostAsJsonAsync(firstPath, invalid);
            Check(rejected.StatusCode == HttpStatusCode.BadRequest, "Missing handicap team order or a bad line rejects the whole submission.");
        }

        var secondSaved = await SaveAsync(client, secondPath,
            new SaveHalftimeOddsRequest(Guid.NewGuid(), secondTipoff.AddHours(1), null, [totals[0]], null));
        Check(secondSaved.Totals.SequenceEqual([totals[0]]) && secondSaved.Handicaps.Count == 0 && secondSaved.Team1IsHome is null,
            "Totals can be saved for a game with no NBA observation or handicap team order.");

        var night = await client.GetFromJsonAsync<HalftimeGameResponse[]>($"{GamesPath}?night=2026-11-07");
        Check(night is { Length: 2 } && night[0] is { NbaGameId: BeforeMidnight, HalftimeHomeScore: 56, HalftimeAwayScore: 54, OddsObservationCount: 2 }
            && night[1] is { NbaGameId: AfterMidnight, HalftimeHomeScore: null, HalftimeAwayScore: null, OddsObservationCount: 1 }
            && night[0].ScheduledStartAtUtc == firstTipoff && night[1].ScheduledStartAtUtc == secondTipoff,
            "One Istanbul night contains games on both sides of midnight, with separate NBA and odds status, but excludes the next noon.");
        var nextNight = await client.GetFromJsonAsync<HalftimeGameResponse[]>($"{GamesPath}?night=2026-11-08");
        Check(nextNight is [{ NbaGameId: "0022600191" }], "The exact noon fixture belongs to the next night.");

        var firstOdds = await client.GetFromJsonAsync<HalftimeOddsResponse[]>(firstPath);
        Check(firstOdds is { Length: 2 } && firstOdds.Any(row => row.SubmissionId == later.SubmissionId)
            && firstOdds.Any(row => row.SubmissionId == submission.SubmissionId && row.Totals.ToHashSet().SetEquals(totals)),
            "GET retains the original and later submissions without duplicates or changes from rejected requests.");

        await using var verificationScope = services.CreateAsyncScope();
        var store = verificationScope.ServiceProvider.GetRequiredService<NbaDbContext>();
        Check(await store.ManualHalftimeOddsObservations.CountAsync() == 3 && await store.ManualHalftimeOddsLines.CountAsync() == 9,
            "PostgreSQL contains exactly the accepted observations and lines, with no partial write from invalid requests.");
        Check(await store.HalftimeGames.AnyAsync(game => game.NbaGameId == BeforeMidnight && game.GameId == canonicalGameId)
            && await store.HalftimeGames.AnyAsync(game => game.NbaGameId == AfterMidnight && game.GameId == null)
            && await store.Games.CountAsync() == 1,
            "Registration links a known NBA alias and leaves the unlinked fixture without creating a canonical game.");
    }

    private static async Task<long> SeedCanonicalGameAsync(IServiceProvider services, DateTimeOffset tipoff)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
        var season = new Season { StartYear = 2026, EndYear = 2027, Label = "2026-27" };
        db.Seasons.Add(season);
        await db.SaveChangesAsync();
        var game = new Game
        {
            SeasonId = season.SeasonId, GameDate = new DateOnly(2026, 11, 7), ScheduledStartAt = tipoff,
            Status = GameStatuses.Final, GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true
        };
        db.Games.Add(game);
        await db.SaveChangesAsync();
        db.GameExternalIds.Add(new GameExternalId { Provider = SourceProviders.Nba, ExternalId = BeforeMidnight, GameId = game.GameId });
        await db.SaveChangesAsync();
        return game.GameId;
    }

    private static async Task<HalftimeOddsResponse> SaveAsync(HttpClient client, string path, SaveHalftimeOddsRequest submission)
    {
        using var response = await client.PostAsJsonAsync(path, submission);
        Check(response.StatusCode == HttpStatusCode.OK, $"Saving manual odds returned {(int)response.StatusCode}.");
        return await response.Content.ReadFromJsonAsync<HalftimeOddsResponse>()
            ?? throw new InvalidOperationException("A saved odds response must contain the observation.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class TestClock(DateTimeOffset utcNow) : TimeProvider
    {
        private readonly ManualClock timers = new();

        public DateTimeOffset UtcNow
        {
            get => utcNow + timers.Elapsed;
            set => timers.Advance(value - UtcNow);
        }

        public override DateTimeOffset GetUtcNow() => UtcNow;
        public override long TimestampFrequency => timers.TimestampFrequency;
        public override long GetTimestamp() => timers.GetTimestamp();
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            timers.CreateTimer(callback, state, dueTime, period);
    }

    private sealed class OvernightLiveSource(IReadOnlyDictionary<string, RegisterHalftimeGameRequest> fixtures) : INbaHalftimeLiveSource
    {
        private readonly ConcurrentDictionary<string, int> calls = new();

        public int CallsFor(string nbaGameId) => calls.GetValueOrDefault(nbaGameId);

        public Task<NbaLiveGame> ReadAsync(string nbaGameId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = calls.AddOrUpdate(nbaGameId, 1, (_, previous) => previous + 1);
            if (nbaGameId == RetryGame && count == 1)
                throw new NbaLiveSourceException("access", "NBA kaynağı HTTP 403 döndürdü.");

            var fixture = fixtures[nbaGameId];
            var afterHalftime = nbaGameId == MissedGame || (nbaGameId == PartialGame && count > 1);
            short home = afterHalftime ? (short)83 : (short)57;
            short away = afterHalftime ? (short)76 : (short)53;
            var player = new HalftimePlayer("3001", "Fixture player", "G", true, true, null, new(SecondsPlayed: 600, Pts: 9));
            var stats = new HalftimeBoxScore(
                new("home", fixture.HomeTeam!, new(Pts: home), [player]),
                new("away", fixture.AwayTeam!, new(Pts: away), []));
            return Task.FromResult(new NbaLiveGame(nbaGameId, fixture.HomeTeam!, fixture.AwayTeam!,
                afterHalftime ? NbaLiveState.SecondHalfOrFinal : NbaLiveState.Halftime, null,
                home, away, stats, $"https://www.nba.com/game/{nbaGameId}/box-score", nbaGameId != PartialGame || afterHalftime));
        }
    }
}
