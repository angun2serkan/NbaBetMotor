using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

internal static partial class H2MinutesStudiesVerification
{
    private const string Inventory = "/api/models/h2-minutes/data-inventory";

    private static async Task VerifyInventory(HttpClient client, string connection)
    {
        await Error(client, HttpMethod.Get, Inventory, HttpStatusCode.NotFound);
        await Error(client, HttpMethod.Post, Inventory, HttpStatusCode.BadRequest, new H2DataInventoryRequest(" "));
        var empty = await InventoryPost(client, "r02-empty");
        Check(empty.ReportType == "data_inventory" && empty.Version == "h2-data-inventory-v1" && empty.Status == "completed", "Inventory was misrepresented as model training.");
        Check(empty.Seasons.Count == 4 && empty.Seasons.All(s => s.Metrics.All(m => m.Value == 0)), "Empty source invented inventory coverage.");
        Check(empty.Seasons.All(s => s.Checks.All(c => c.Status != "ready")), "No source data was labeled ready.");
        Check(empty.Fields.Select(x => x.Question).Distinct().Order().SequenceEqual(new[] { "H01", "H02", "H03", "H04", "H05", "H06" }), "Six research questions were not mapped.");
        var before = await SourceCounts(connection);
        var loaded = await Get<H2DataInventoryReport>(client, "/api/reports/" + empty.Id);
        Check(JsonSerializer.Serialize(loaded, Json) == JsonSerializer.Serialize(empty, Json), "Archived inventory was not reloadable exactly.");
        Check(await SourceCounts(connection) == before, "Report browsing changed raw/card/depth sources.");
        await SeedInventoryRaw(connection);
        await VerifyR03GameSource(connection);
        await VerifyR03Cards(connection);
        before = await SourceCounts(connection);
        var replay = await InventoryPost(client, "r02-empty");
        Check(JsonSerializer.Serialize(replay, Json) == JsonSerializer.Serialize(empty, Json), "Retry recomputed and changed the prior source snapshot.");
        var actual = await InventoryPost(client, "r02-raw");
        Check(await SourceCounts(connection) == before, "Inventory generation wrote to raw/card/depth sources.");
        var season = actual.Seasons.Single(x => x.SeasonEndYear == 2023);
        long N(string key) => season.Metrics.Single(x => x.Key == key).Value;
        Check(N("catalogue_games") == 3 && N("warmup_games") == 1 && N("scored_games") == 1 && N("review_excluded_games") == 1, "Review exclusion, Jan cutoff or warmup scope changed.");
        Check(N("roster_player_games") == 6 && N("h1_listed_player_games") == 5 && N("h1_unlisted_other") == 1, "Broad roster and raw quarter sources were conflated.");
        Check(N("h1_complete_player_games") == 2 && N("h1_zero_player_games") == 1, "Absent/unknown/conflicting observations became known zero, or explicit zero was removed.");
        Check(N("h1_complete_stats") == 2 && N("quarter_nonappearance_conflicts") == 2, "False participation with positive data was silently accepted.");
        Check(N("quarter_invalid_seconds") == 1 && season.Checks.Single(x => x.Id == "quarter_time_range").Status == "attention",
            "A true-participation quarter exceeding 720 seconds escaped the explicit range audit.");
        Check(N("h2_complete_player_games") == 2 && N("h1_team_score_games") == 1, "H2 audit targets or halftime team score coverage changed.");
        Check(season.Checks.Single(x => x.Id == "h1_raw").Status == "attention" && season.Checks.Single(x => x.Id == "card_structure").Status == "unavailable", "Partial/absent sources were labeled complete.");
        Check(actual.Seasons.All(s => s.Metrics.Select(m => m.Key).SequenceEqual(actual.Seasons[0].Metrics.Select(m => m.Key))), "Seasons do not share the same metric schema.");
        Check((await Get<H2DataInventoryReport>(client, Inventory)).Id == actual.Id, "Latest inventory did not point to its durable report.");
        var races = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => InventoryPost(client, "r02-race")));
        Check(races.Select(x => x.Id).Distinct().Count() == 1, "Concurrent inventory retries created duplicate reports.");
        var merged = await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports?pageSize=2");
        Check(merged.Total == 4 && merged.Items.Count == 2 && merged.Items.Any(x => x.Id == races[0].Id), "Inventory/model report title pagination was not merged.");
        var second = await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports?page=2&pageSize=2");
        Check(!merged.Items.Select(x => x.Id).Intersect(second.Items.Select(x => x.Id)).Any(), "Merged report pagination duplicated rows.");
        await Error(client, HttpMethod.Delete, Inventory, HttpStatusCode.MethodNotAllowed);
        foreach (var malformed in new[]
        {
            actual with { Seasons = Array.AsReadOnly(new H2InventorySeason[] { null! }) },
            actual with { Fields = Array.AsReadOnly(new H2InventoryField[] { null! }) },
            actual with { Findings = Array.AsReadOnly(new H2InventoryCheck[] { null! }) },
            actual with { Protocol = actual.Protocol with { HistoryCutoff = "future_allowed" } }
        })
        {
            await using var db = Context(connection);
            var row = await db.H2DataInventoryReports.SingleAsync(x => x.Id == actual.Id);
            row.PayloadJson = JsonSerializer.Serialize(malformed, Json);
            row.PayloadHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(row.PayloadJson))).ToLowerInvariant();
            await db.SaveChangesAsync();
            await Error(client, HttpMethod.Get, "/api/reports/" + actual.Id, HttpStatusCode.Conflict);
        }
        await using (var db = Context(connection))
        {
            Check(await db.H2DataInventoryReports.CountAsync() == 3 && await db.H2MinutesReports.CountAsync() == 1, "Inventory created a synthetic model report or definition.");
            var row = await db.H2DataInventoryReports.SingleAsync(x => x.Id == actual.Id);
            row.PayloadJson += " "; await db.SaveChangesAsync();
        }
        await Error(client, HttpMethod.Get, "/api/reports/" + actual.Id, HttpStatusCode.Conflict);
        await VerifyInventoryCards(client, connection);
    }

    private static async Task VerifyInventoryCards(HttpClient client, string connection)
    {
        var fixture = await SeedInventoryCards(connection);
        var before = await SourceCounts(connection);
        var report = await InventoryPost(client, "r02-published-cards");
        var season = report.Seasons.Single(x => x.SeasonEndYear == 2024);
        long N(string key) => season.Metrics.Single(x => x.Key == key).Value;
        Check(N("published_datasets") == 2 && N("selected_dataset_id") == fixture.DatasetId
            && N("card_player_days") == 2, "Inventory combined published versions instead of selecting the latest one.");
        Check(new[] { 0, 5, 10, 20 }.All(w => N($"card_window_{w}") == 2)
            && N("card_half_rows") == 16 && N("card_supported_half_rows") == 16,
            "Nonempty published card windows, halves or valid sample support were not counted.");
        Check(N("card_missing_time_half_rows") == 1 && season.Checks.Single(x => x.Id == "card_structure").Status == "ready",
            "A partial metric sample was silently zero-filled or confused with a missing card shape.");
        Check(N("matched_card_player_games") == 2 && N("matched_h1_card_player_games") == 1,
            "A different-day card or an older published version matched the current game.");
        Check(N("unmatched_card_no_prior") == 3, "First season appearance was conflated with an unmatched player who already had prior roster history.");
        Check(N("card_cutoff_violations") == 0 && N("card_member_violations") == 0
            && N("card_invalid_annual_links") == 0 && N("card_source_review_games") == 0,
            "Clean nonempty card provenance was incorrectly rejected.");
        Check(await SourceCounts(connection) == before, "Inventory generation modified the nonempty card fixture.");

        // Deliberately simulate a damaged immutable archive in this disposable database. Normal
        // storage triggers reject such writes; disabling only the window user guards inside one
        // fixture transaction lets the independent inventory audit prove it detects the damage.
        await using (var db = Context(connection))
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE ml.historical_player_windows DISABLE TRIGGER USER");
            var window = await db.HistoricalPlayerWindows.SingleAsync(x => x.PlayerDayId == fixture.LaterPlayerDayId && x.WindowSize == 5);
            window.LatestObservedDate = new(2024, 1, 2);
            window.LatestPlayedDate = new(2024, 1, 2);
            window.PlayedGameIds = [fixture.LaterGameId];
            window.RosterGameIds = [fixture.LaterGameId];
            db.Add(new DataReviewCase { GameId = fixture.LaterGameId, SourceSnapshotId = fixture.RawSnapshotId,
                SourceFingerprint = new string('b', 64), SourceJson = "{}", IsCurrent = true,
                Status = "pending", KeepsApprovedData = true });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE ml.historical_player_windows ENABLE TRIGGER USER");
            await transaction.CommitAsync();
        }
        before = await SourceCounts(connection);
        var damaged = await InventoryPost(client, "r02-damaged-card-provenance");
        var damagedSeason = damaged.Seasons.Single(x => x.SeasonEndYear == 2024);
        long D(string key) => damagedSeason.Metrics.Single(x => x.Key == key).Value;
        Check(D("card_cutoff_violations") == 1 && D("card_member_violations") == 1,
            "A same-day card window member or cutoff violation escaped the real SQL audit.");
        Check(D("card_source_review_games") == 1 && D("review_excluded_games") == 1
            && D("matched_card_player_games") == 1,
            "A newly reviewed source game remained eligible, or KeepsApprovedData bypassed full exclusion.");
        Check(damagedSeason.Checks.Single(x => x.Id == "card_chronology").Status == "attention",
            "Damaged published card provenance was labeled ready.");
        Check(await SourceCounts(connection) == before, "Provenance auditing repaired or altered source data without authorization.");
        Check((await Get<H2DataInventoryReport>(client, "/api/reports/" + report.Id)).Seasons.Single(x => x.SeasonEndYear == 2024)
            .Metrics.Single(x => x.Key == "card_cutoff_violations").Value == 0,
            "A later source change rewrote the prior archived inventory snapshot.");
    }

    private sealed record InventoryCardFixture(long DatasetId, long LaterPlayerDayId, long LaterGameId, long RawSnapshotId);

    private static async Task<InventoryCardFixture> SeedInventoryCards(string connection)
    {
        await using var db = Context(connection);
        // Compact audit-only fixtures intentionally bypass publication workflow guards. All PK,
        // FK and numeric CHECK constraints remain active; guards are restored before commit.
        // No production connection can reach this helper: RunAsync requires its disposable prefix.
        var tables = new[] { "card_calculation_profiles", "card_input_snapshots", "player_season_cards", "card_publications",
            "historical_card_sources", "historical_card_source_games", "historical_player_datasets", "historical_dataset_days",
            "historical_player_days", "historical_player_windows", "historical_player_window_halves" };
        await using var transaction = await db.Database.BeginTransactionAsync();
        foreach (var table in tables)
        {
            var command = "ALTER TABLE ml." + table + " DISABLE TRIGGER USER"; // Identifiers come only from the fixed list above.
            await db.Database.ExecuteSqlRawAsync(command);
        }
        var stamp = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        var season = new Season { StartYear = 2023, EndYear = 2024, Label = "Isolated inventory card fixture" };
        var players = Enumerable.Range(0, 3).Select(i => new Player { FullName = "Inventory card player " + i }).ToArray();
        db.Add(season); db.AddRange(players); await db.SaveChangesAsync();
        var franchise = await db.Franchises.FirstAsync();
        var team = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = franchise.FranchiseId, Name = "Inventory card team" };
        var games = new[] { new DateOnly(2023, 12, 31), new(2024, 1, 1), new(2024, 1, 2) }.Select(day => new Game
        { SeasonId = season.SeasonId, GameDate = day, Status = "final", GameType = "regular_season", CountsTowardRegularSeason = true }).ToArray();
        db.Add(team); db.AddRange(games); await db.SaveChangesAsync();
        foreach (var game in games)
        {
            db.Add(new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = team.TeamSeasonId, Side = "home" });
            for (short scope = 0; scope <= 4; scope++) db.Add(new GameScope { GameId = game.GameId, ScopeNo = scope, DurationSeconds = scope == 0 ? 2880 : 720 });
        }
        await db.SaveChangesAsync();
        foreach (var player in players.Take(2)) db.Add(new GamePlayer { GameId = games[0].GameId, PlayerId = player.PlayerId, TeamSeasonId = team.TeamSeasonId, ParticipationStatus = "played" });
        foreach (var player in players) db.Add(new GamePlayer { GameId = games[1].GameId, PlayerId = player.PlayerId, TeamSeasonId = team.TeamSeasonId, ParticipationStatus = "played" });
        db.Add(new GamePlayer { GameId = games[2].GameId, PlayerId = players[1].PlayerId, TeamSeasonId = team.TeamSeasonId, ParticipationStatus = "played" });
        await db.SaveChangesAsync();
        var rawSnapshot = await db.SourceSnapshots.FirstAsync();
        foreach (short scope in new short[] { 1, 2 })
            foreach (var player in players.Take(2)) db.Add(new PlayerBoxScore { GameId = games[1].GameId, PlayerId = player.PlayerId,
                TeamSeasonId = team.TeamSeasonId, ScopeNo = scope, ParticipatedInScope = true, SecondsPlayed = 300,
                SourceSnapshotId = rawSnapshot.SnapshotId });
        var annualProfile = new CardProfileRecord { Version = "inventory-annual", CalculatorVersion = "fixture", NumericContractVersion = "fixture", ProfileHash = new('1', 64), CreatedAt = stamp };
        var dailyProfile = new CardProfileRecord { Kind = "daily", Version = "inventory-daily", CalculatorVersion = "fixture", NumericContractVersion = "fixture", ProfileHash = new('2', 64), CreatedAt = stamp };
        var annualInput = new CardInputSnapshotRecord { SeasonEndYear = 2023, InputHash = new('3', 64), PlayerIds = [players[0].PlayerId], SourceCapturedAt = stamp, Status = "ready" };
        var seasonInput = new CardInputSnapshotRecord { SeasonEndYear = 2024, InputHash = new('4', 64), PlayerIds = players.Select(x => x.PlayerId).ToArray(), GameIds = games.Select(x => x.GameId).ToArray(), SourceCapturedAt = stamp, Status = "ready", ReviewPolicy = "exclude_pending_reviews_v1" };
        db.AddRange(annualProfile, dailyProfile, annualInput, seasonInput); await db.SaveChangesAsync();
        var annualCard = new PlayerSeasonCardRecord { SeasonEndYear = 2023, PlayerId = players[0].PlayerId,
            SnapshotId = annualInput.SnapshotId, ProfileId = annualProfile.ProfileId, InputHash = new('3', 64), ResultHash = new('5', 64), CalculatedAt = stamp };
        var publication = new CardPublicationRecord { SeasonEndYear = 2023, ProfileId = annualProfile.ProfileId, SnapshotId = annualInput.SnapshotId,
            ExpectedPlayerIds = [players[0].PlayerId], ManifestHash = new('6', 64), Status = "published", PublishedAt = stamp };
        var source = new HistoricalCardSourceRecord { SeasonEndYear = 2024, SnapshotId = seasonInput.SnapshotId, SourceHash = new('7', 64),
            ExclusionPolicy = "exclude_review_games_v2", Status = "ready", GameCount = 3, ObservationCount = 6, CreatedAt = stamp, SealedAt = stamp };
        db.AddRange(annualCard, publication, source); await db.SaveChangesAsync();
        foreach (var game in games) db.Add(new HistoricalCardSourceGameRecord { SourceId = source.SourceId, GameId = game.GameId,
            GameDate = game.GameDate, RosterPlayerIds = game == games[0] ? players.Take(2).Select(x => x.PlayerId).ToArray()
                : game == games[1] ? players.Select(x => x.PlayerId).ToArray() : [players[1].PlayerId], RowHash = new('8', 64) });
        var older = new HistoricalPlayerDatasetRecord { SourceId = source.SourceId, ReferencePublicationId = publication.PublicationId,
            ProfileId = dailyProfile.ProfileId, SeasonEndYear = 2024, FromDate = games[0].GameDate, ToDate = games[2].GameDate,
            ContractVersion = "historical-player-day-v2", DatasetHash = new('9', 64), Status = "published", ExpectedDayCount = 1,
            ExpectedPlayerDayCount = 1, CreatedAt = stamp, PublishedAt = stamp, ManifestHash = new('a', 64) };
        var latest = new HistoricalPlayerDatasetRecord { SourceId = source.SourceId, ReferencePublicationId = publication.PublicationId,
            ProfileId = dailyProfile.ProfileId, SeasonEndYear = 2024, FromDate = games[0].GameDate, ToDate = games[2].GameDate,
            ContractVersion = "historical-player-day-v2", DatasetHash = new('b', 64), Status = "published", ExpectedDayCount = 2,
            ExpectedPlayerDayCount = 2, CreatedAt = stamp.AddDays(1), PublishedAt = stamp.AddDays(1), ManifestHash = new('c', 64) };
        db.AddRange(older, latest); await db.SaveChangesAsync();
        db.AddRange(new HistoricalDatasetDayRecord { DatasetId = older.DatasetId, AsOfDateExclusive = games[1].GameDate, Status = "ready", ExpectedPlayerCount = 1, ReadyAt = stamp },
            new HistoricalDatasetDayRecord { DatasetId = latest.DatasetId, AsOfDateExclusive = games[1].GameDate, Status = "ready", ExpectedPlayerCount = 1, ReadyAt = stamp },
            new HistoricalDatasetDayRecord { DatasetId = latest.DatasetId, AsOfDateExclusive = games[2].GameDate, Status = "ready", ExpectedPlayerCount = 1, ReadyAt = stamp });
        await db.SaveChangesAsync();
        var oldDay = new HistoricalPlayerDayRecord { DatasetId = older.DatasetId, AsOfDateExclusive = games[1].GameDate, PlayerId = players[2].PlayerId,
            Status = "empty_current_season", InputHash = new('d', 64), ResultHash = new('e', 64), CalculatedAt = stamp };
        var firstDay = new HistoricalPlayerDayRecord { DatasetId = latest.DatasetId, AsOfDateExclusive = games[1].GameDate, PlayerId = players[0].PlayerId,
            AnnualCardId = annualCard.CardId, IncludedPlayerGames = 1, InputHash = new('d', 64), ResultHash = new('e', 64), CalculatedAt = stamp };
        var laterDay = new HistoricalPlayerDayRecord { DatasetId = latest.DatasetId, AsOfDateExclusive = games[2].GameDate, PlayerId = players[1].PlayerId,
            IncludedPlayerGames = 1, InputHash = new('d', 64), ResultHash = new('e', 64), CalculatedAt = stamp };
        db.AddRange(oldDay, firstDay, laterDay); await db.SaveChangesAsync();
        foreach (var day in new[] { oldDay, firstDay, laterDay })
        foreach (short size in new short[] { 0, 5, 10, 20 })
        {
            var observed = day == oldDay ? 0 : 1;
            db.Add(new HistoricalPlayerWindowRecord { PlayerDayId = day.PlayerDayId, WindowSize = size, HalfLife = size == 0 ? null : size,
                GamesObserved = observed, GamesPlayed = observed, GamesParticipationKnown = observed,
                FirstObservedDate = observed == 0 ? null : games[0].GameDate, LatestObservedDate = observed == 0 ? null : games[0].GameDate,
                LatestPlayedDate = observed == 0 ? null : games[0].GameDate, PlayedGameIds = size == 0 ? null : observed == 0 ? [] : [games[0].GameId],
                RosterGameIds = size == 0 ? null : observed == 0 ? [] : [games[0].GameId] });
        }
        await db.SaveChangesAsync();
        foreach (var day in new[] { oldDay, firstDay, laterDay })
        foreach (short size in new short[] { 0, 5, 10, 20 })
        foreach (var scope in new[] { "H1", "H2" })
        {
            var half = new HistoricalPlayerWindowHalfRecord { PlayerDayId = day.PlayerDayId, WindowSize = size, Scope = scope };
            if (day != oldDay) { half.SecondsPlayed.ValidGames = 1; half.SecondsPlayed.Total = 600; half.SecondsPlayed.PerGame = 600; }
            if (day == laterDay && size == 20 && scope == "H2") half.SecondsPlayed.MissingGames = 1;
            db.Add(half);
        }
        await db.SaveChangesAsync();
        foreach (var table in tables)
        {
            var command = "ALTER TABLE ml." + table + " ENABLE TRIGGER USER";
            await db.Database.ExecuteSqlRawAsync(command);
        }
        await transaction.CommitAsync();
        return new(latest.DatasetId, laterDay.PlayerDayId, games[2].GameId, rawSnapshot.SnapshotId);
    }

    private static async Task<H2DataInventoryReport> InventoryPost(HttpClient client, string key)
    {
        using var response = await client.PostAsJsonAsync(Inventory, new H2DataInventoryRequest(key));
        Check(response.StatusCode == HttpStatusCode.Created, "Inventory POST failed: " + await response.Content.ReadAsStringAsync());
        Check(response.Headers.CacheControl?.NoStore == true && response.Headers.Location is not null, "Inventory lost no-store or report Location.");
        return (await response.Content.ReadFromJsonAsync<H2DataInventoryReport>(Json))!;
    }

    private static async Task<(int Games, int Roster, int Periods, int Cards, int Depth)> SourceCounts(string connection)
    {
        await using var db = Context(connection);
        return (await db.Games.CountAsync(), await db.GamePlayers.CountAsync(), await db.PlayerBoxScores.CountAsync(),
            await db.HistoricalPlayerDays.CountAsync(), await db.TeamDepthChartEntries.CountAsync());
    }

    private static async Task SeedInventoryRaw(string connection)
    {
        await using var db = Context(connection);
        var season = new Season { StartYear = 2022, EndYear = 2023, Label = "Isolated inventory fixture" };
        var homeFranchise = new Franchise { Name = "Inventory home" }; var awayFranchise = new Franchise { Name = "Inventory away" };
        var run = new ScrapeRun { Mode = "manual", ParserVersion = "inventory-fixture" };
        var players = Enumerable.Range(0, 6).Select(i => new Player { FullName = "Inventory player " + i }).ToArray();
        db.AddRange(season, homeFranchise, awayFranchise, run); db.AddRange(players); await db.SaveChangesAsync();
        var home = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = homeFranchise.FranchiseId, Name = "Inventory home" };
        var away = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = awayFranchise.FranchiseId, Name = "Inventory away" };
        var snapshot = new SourceSnapshot { RunId = run.RunId, Url = "https://example.test/inventory", ParserVersion = "inventory-fixture" };
        var games = new[] { new DateOnly(2022, 12, 31), new(2023, 1, 1), new(2023, 1, 2) }.Select(day => new Game
        { SeasonId = season.SeasonId, GameDate = day, Status = "final", GameType = "regular_season", CountsTowardRegularSeason = true }).ToArray();
        db.AddRange(home, away, snapshot); db.AddRange(games); await db.SaveChangesAsync();
        foreach (var game in games)
        {
            db.AddRange(new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = home.TeamSeasonId, Side = "home" },
                new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = away.TeamSeasonId, Side = "away" });
            for (short scope = 0; scope <= 4; scope++) db.Add(new GameScope { GameId = game.GameId, ScopeNo = scope, DurationSeconds = scope == 0 ? 2880 : 720 });
        }
        await db.SaveChangesAsync();
        var main = games[1];
        for (var i = 0; i < players.Length; i++) db.Add(new GamePlayer { GameId = main.GameId, PlayerId = players[i].PlayerId, TeamSeasonId = home.TeamSeasonId, ParticipationStatus = i == 4 ? "dnp" : "played" });
        db.Add(new DataReviewCase { GameId = games[2].GameId, SourceSnapshotId = snapshot.SnapshotId, SourceJson = "{}",
            SourceFingerprint = new string('a', 64), KeepsApprovedData = true, IsCurrent = true, Status = "pending" });
        await db.SaveChangesAsync();
        // Player 0 explicitly did not play H1; player 1 has unknown time; player 2 is
        // contradictory false+positive; player 3 has genuine positive time; player 4 has no raw row.
        for (short scope = 1; scope <= 2; scope++)
            for (var i = 0; i < 4; i++) db.Add(new PlayerBoxScore
            {
                GameId = main.GameId, PlayerId = players[i].PlayerId, TeamSeasonId = home.TeamSeasonId, ScopeNo = scope,
                ParticipatedInScope = i is 0 or 2 ? false : i == 1 ? null : true,
                SecondsPlayed = i == 1 || i == 0 ? null : i == 2 ? 30 : 300,
                Fgm = i == 3 ? 0 : null, Fga = i == 3 ? 0 : null, Fg3m = i == 3 ? 0 : null, Fg3a = i == 3 ? 0 : null,
                Ftm = i == 3 ? 0 : null, Fta = i == 3 ? 0 : null, Orb = i == 3 ? 0 : null, Drb = i == 3 ? 0 : null,
                Trb = i == 3 ? 0 : null, Ast = i == 3 ? 0 : null, Stl = i == 3 ? 0 : null, Blk = i == 3 ? 0 : null,
                Tov = i == 3 ? 0 : null, Pf = i == 3 ? 0 : null, Pts = i == 3 ? 0 : null, SourceSnapshotId = snapshot.SnapshotId
            });
        for (short scope = 3; scope <= 4; scope++)
            foreach (var player in new[] { players[0], players[3] }) db.Add(new PlayerBoxScore { GameId = main.GameId,
                PlayerId = player.PlayerId, TeamSeasonId = home.TeamSeasonId, ScopeNo = scope, ParticipatedInScope = true, SecondsPlayed = 300, SourceSnapshotId = snapshot.SnapshotId });
        db.Add(new PlayerBoxScore { GameId = main.GameId, PlayerId = players[5].PlayerId, TeamSeasonId = home.TeamSeasonId,
            ScopeNo = 1, ParticipatedInScope = true, SecondsPlayed = 721, SourceSnapshotId = snapshot.SnapshotId });
        for (short scope = 1; scope <= 2; scope++)
            foreach (var team in new[] { home, away }) db.Add(new TeamBoxScore { GameId = main.GameId, TeamSeasonId = team.TeamSeasonId,
                ScopeNo = scope, Pts = 20, SourceSnapshotId = snapshot.SnapshotId });
        await db.SaveChangesAsync();
    }
}
