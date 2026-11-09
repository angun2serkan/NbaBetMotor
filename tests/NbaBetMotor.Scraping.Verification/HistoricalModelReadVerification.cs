using System.Collections;
using System.Data;
using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

/// <summary>Read-only, bounded model batches from real synthetic publications in a disposable database.</summary>
internal static class HistoricalModelReadVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Historical model read checks require an isolated workflow database.");
        _checks = 0;
        var name = Prefix + "hread_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = name;
        var isolated = settings.ConnectionString;
        try
        {
            await using (var db = Context(isolated)) await db.Database.MigrateAsync();
            await using var seed = Provider(isolated);
            var fixture = await HistoricalPlayerDayVerification.SeedAsync(isolated, seed);
            await using var provider = Provider(isolated, fixture);
            var source = await Call(provider, async s => (await s.GetRequiredService<IHistoricalCardSourceService>().CaptureAsync(2024)).Source);
            var input = await Call(provider, s => s.GetRequiredService<IHistoricalCalculationInputReader>().LoadAsync(source.SourceId, fixture.PublicationId));
            var main = await Prepare(provider, source.SourceId, fixture.PublicationId, 1, 5, "model-read-main");
            await Reject(() => Read(provider, Request(main.Dataset.DatasetId)), "An unpublished prepared dataset was read as model input.");
            var publication = await Call(provider, s => s.GetRequiredService<IHistoricalDatasetPublicationService>().PublishAsync(main.JobId));
            var newer = await Prepare(provider, source.SourceId, fixture.PublicationId, 2, 5, "model-read-newer");
            await Call(provider, s => s.GetRequiredService<IHistoricalDatasetPublicationService>().PublishAsync(newer.JobId));
            var legacy = await LegacyUnboundPublication(isolated, provider, input);
            var before = await Fingerprint(isolated);
            var all = await Read(provider, Request(main.Dataset.DatasetId));
            VerifyHeader(all, main, publication, input);
            VerifyValues(all.Items, input, fixture);
            await VerifyPaging(provider, all);
            await VerifyFiltersAndCursors(provider, all, fixture, newer.Dataset.DatasetId);
            await VerifyInvalidRequests(provider, main.Dataset.DatasetId, legacy);
            await VerifyBoundedQueries(isolated, fixture, all);
            await VerifyGameCards(provider, fixture, all.Dataset);
            VerifyImmutableCollections(all);
            Check(await Fingerprint(isolated) == before, "Model reads, rejected selections or cancellation changed stored rows.");
            await VerifyHalftimeInputs(isolated, fixture);

            await Sql(isolated, $"UPDATE nba.games SET game_date='2024-01-12' WHERE game_id={fixture.Games[1]}; UPDATE nba.data_review_cases SET status='approved',approved_at=now() WHERE review_id={fixture.ReviewId};");
            var corrected = await Fingerprint(isolated);
            await using var restarted = Provider(isolated, fixture);
            var replay = await Read(restarted, Request(main.Dataset.DatasetId));
            Check(JsonSerializer.Serialize(replay) == JsonSerializer.Serialize(all),
                "A newer publication, canonical correction or new provider changed the selected immutable model dataset.");
            await Reject(() => GameCards(restarted, fixture.Games[1], all.Dataset, [fixture.Known]),
                "A changed canonical date could move the game past its frozen card cutoff.");
            await Reject(() => GameCards(restarted, fixture.Games[0], all.Dataset, [fixture.Known]),
                "A newly approved review reopened an excluded frozen game.");
            Check(await Fingerprint(isolated) == corrected, "Frozen model replay after canonical correction wrote rows.");
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Historical model read verification passed: {_checks} isolated checks for typed numeric parity, bounded read-only batches, chronological cursors, frozen versions, missing histories and immutable output.");
    }

    private static async Task VerifyGameCards(IServiceProvider provider, HistoricalPlayerDayVerification.Fixture fixture,
        HistoricalModelDataset dataset)
    {
        var early = await GameCards(provider, fixture.Games[1], dataset, [fixture.Newcomer, fixture.Known, fixture.Known]);
        Check(early.GameDate == Day(2) && early.DatasetId == dataset.DatasetId && early.ManifestHash == dataset.ManifestHash
            && early.Players.Select(p => p.PlayerId).SequenceEqual(new[] { fixture.Known, fixture.Newcomer }),
            "Match cards did not bind the frozen date/manifest and deduplicate explicit players.");
        var known = early.Players[0];
        Check(known is { Status: "empty_current_season", AnnualCardId: not null, ReferenceSeasonEndYear: 2023 }
            && known.Windows.All(w => w.GamesObserved == 0 && w.H2SecondsPerPlayedGame is null),
            "An existing prior-only card took data from its target game.");
        Check(early.Players[1] is { Status: "missing", PlayerDayId: null, AnnualCardId: null, Windows.Count: 0 },
            "A missing player-day was converted to a card with zero-valued history.");

        var later = await GameCards(provider, fixture.Games[2], dataset, [fixture.Known]);
        Check(later.Players.Single().Windows.Single(w => w.WindowSize == 0) is
            { GamesObserved: 1, GamesPlayed: 1, H2SecondsPerPlayedGame: 1282m } season
            && season.LatestPlayedDate == Day(2), "The same game did not enter history at the next source-day cutoff.");
        await Reject(() => GameCards(provider, fixture.Games[1], dataset with { ManifestHash = new string('0', 64) }, [fixture.Known]),
            "Match cards accepted a different publication manifest.");
        await Reject(() => GameCards(provider, fixture.Games[1], dataset, []), "Empty IDs read every player in the season.");
    }

    private static Task<SecondHalfMinutesGameCards> GameCards(IServiceProvider provider, long gameId,
        HistoricalModelDataset dataset, IReadOnlyList<long> ids) => Call(provider, s =>
            s.GetRequiredService<ISecondHalfMinutesCardReader>().ReadAsync(gameId, dataset.DatasetId,
                dataset.ManifestHash, ids, CancellationToken.None));

    private static async Task VerifyHalftimeInputs(string connection, HistoricalPlayerDayVerification.Fixture fixture)
    {
        var gameId = fixture.Games[4];
        var (homeId, awayId, snapshotId, benchId, zeroId, inactiveId, notDressedId, newIds) = await SeedHalftimeGame(connection, fixture);
        await using var provider = Provider(connection, manifest: new HalftimeManifest(fixture, newIds));
        var source = await Call(provider, async s => (await s.GetRequiredService<IHistoricalCardSourceService>().CaptureAsync(2024)).Source);
        var prepared = await Prepare(provider, source.SourceId, fixture.PublicationId, 5, 5, "model-read-halftime");
        var publication = await Call(provider, s => s.GetRequiredService<IHistoricalDatasetPublicationService>().PublishAsync(prepared.JobId));
        Task<SecondHalfMinutesHalftimeInput> ReadInput(string? manifest = null) => Call(provider, s =>
            s.GetRequiredService<ISecondHalfMinutesHalftimeReader>().ReadAsync(gameId, prepared.Dataset.DatasetId,
                manifest ?? publication.ManifestHash, CancellationToken.None));

        var before = await Fingerprint(connection);
        var first = await ReadInput();
        var home = first.Teams.Single(t => t.TeamSeasonId == homeId);
        var away = first.Teams.Single(t => t.TeamSeasonId == awayId);
        Check(first.GameDate == Day(5) && first.HomeScore == 65 && first.AwayScore == 52 && first.ScoreDifference == 13
            && first.Teams.All(t => t.Quarters.Count == 2 && t.Quarters.All(q => q.Complete)),
            "Halftime input did not use complete Q1/Q2 line scores and independently checked period coverage.");
        Check(home.Players.Count(p => p.Starter == true) == 5 && away.Players.Count(p => p.Starter == true) == 5
            && home.Players.Single(p => p.PlayerId == fixture.Known) is { Played: true, Seconds: 1440, Points: 12, Fouls: 0 },
            "Halftime input lost corroborated starters or known player H1 totals.");
        Check(home.Players.Single(p => p.PlayerId == benchId) is { IsCandidate: true, RosterSource: "archived_game_roster",
                Availability: "unknown", Played: false, Seconds: 0, Card.Status: "missing" }
            && away.Players.Single(p => p.PlayerId == zeroId) is { IsCandidate: true, Availability: "observed", Played: true, Seconds: 0 }
            && away.Players.Single(p => p.PlayerId == inactiveId) is { IsCandidate: false, Availability: "inactive", Card: null },
            "An eligible H1 nonappearance, rounded-zero appearance, or explicit inactive status was misclassified.");
        Check(away.Players.Single(p => p.PlayerId == notDressedId) is { IsCandidate: false, Availability: "inactive", Card: null },
            "An archived Did Not Dress reason did not exclude the player from allocation.");
        await Reject(() => ReadInput(new string('0', 64)), "Halftime input accepted a different publication manifest.");
        Check(await Fingerprint(connection) == before, "Halftime input or manifest rejection wrote stored rows.");

        await Sql(connection, $"""
            UPDATE nba.game_teams SET reported_score=200 WHERE game_id={gameId};
            UPDATE nba.line_scores SET pts=90 WHERE game_id={gameId} AND scope_no IN (3,4);
            UPDATE nba.player_box_scores SET seconds_played=719, pts=60, pf=4
              WHERE game_id={gameId} AND scope_no IN (3,4) AND participated_in_scope;
            UPDATE nba.game_players SET participation_status='played',status_raw=NULL WHERE game_id={gameId} AND player_id={benchId};
            INSERT INTO nba.player_box_scores (game_id,player_id,team_season_id,scope_no,source_snapshot_id,participated_in_scope,seconds_played,pts,pf)
            VALUES ({gameId},{benchId},{homeId},1,{snapshotId},false,NULL,NULL,NULL),
                   ({gameId},{benchId},{homeId},2,{snapshotId},false,NULL,NULL,NULL),
                   ({gameId},{benchId},{homeId},3,{snapshotId},true,700,40,4);
            WITH chart AS (
              INSERT INTO nba.team_depth_chart_versions (team_season_id,source_snapshot_id,parser_version,content_sha256,chart_kind)
              VALUES ({homeId},{snapshotId},'halftime-fixture',repeat('d',64),'season_summary') RETURNING version_id
            ), entry AS (
              INSERT INTO nba.team_depth_chart_entries (version_id,position_code,source_order,player_id,source_player_name,position_raw)
              SELECT version_id,'PG',1,{fixture.Newcomer},'Historical day Newcomer','PG' FROM chart
            )
            INSERT INTO nba.team_depth_charts (team_season_id,current_version_id,last_successful_snapshot_id)
            SELECT {homeId},version_id,{snapshotId} FROM chart;
            """);
        var changed = await ReadInput();
        Check(JsonSerializer.Serialize(changed) == JsonSerializer.Serialize(first),
            "Changing final score, final played/DNP, Q3/Q4, nonappearance row presence or a later depth chart altered the halftime input.");

        await Sql(connection, $"""
            DELETE FROM nba.line_scores WHERE game_id={gameId} AND team_season_id={homeId} AND scope_no=2;
            DELETE FROM nba.box_score_coverage WHERE game_id={gameId} AND team_season_id={homeId}
              AND scope_no=2 AND dataset='player_basic';
            UPDATE nba.game_players SET is_starter=false WHERE game_id={gameId} AND player_id={fixture.Known};
            """);
        var partial = await ReadInput();
        var partialHome = partial.Teams.Single(t => t.TeamSeasonId == homeId);
        Check(partial.HomeScore is null && partial.AwayScore == 52 && partial.ScoreDifference is null
            && partialHome.Quarters.Single(q => q.Quarter == 2) is { Points: null, Complete: false },
            "A missing Q2 score or unavailable coverage was replaced with a zero or final score.");
        Check(partialHome.Players.All(p => p.Starter is null)
            && partialHome.Players.Single(p => p.PlayerId == benchId) is { Played: null, Seconds: null, Points: null, Fouls: null },
            "Incomplete H1 coverage or an incomplete starter set was silently treated as known.");

        await Sql(connection, $"DELETE FROM nba.box_score_coverage WHERE game_id={gameId} AND team_season_id={homeId} AND scope_no=0 AND dataset='player_basic';");
        var fallback = (await ReadInput()).Teams.Single(t => t.TeamSeasonId == homeId);
        Check(fallback.Players.Any(p => p.PlayerId == fixture.Future && p is { IsCandidate: true, RosterSource: "inferred_recent_roster" })
            && fallback.Players.Any(p => p.PlayerId == fixture.Known && p is { IsCandidate: true, RosterSource: "first_half_appearance", Played: true })
            && fallback.Players.All(p => p.PlayerId != benchId && p.PlayerId != fixture.Newcomer),
            "Missing archive coverage did not use only the latest preceding frozen same-team roster and observed H1 players.");
    }

    private static async Task<(long HomeId, long AwayId, long SnapshotId, long BenchId, long ZeroId, long InactiveId, long NotDressedId, long[] NewIds)>
        SeedHalftimeGame(string connection, HistoricalPlayerDayVerification.Fixture fixture)
    {
        await using var db = Context(connection);
        var gameId = fixture.Games[4];
        var teams = await db.GameTeams.Where(t => t.GameId == gameId).ToDictionaryAsync(t => t.Side);
        var home = teams[GameSides.Home];
        var away = teams[GameSides.Away];
        var knownPeriods = await db.PlayerBoxScores.Where(p => p.GameId == gameId && p.PlayerId == fixture.Known).ToArrayAsync();
        var snapshotId = knownPeriods.First().SourceSnapshotId;
        foreach (var row in knownPeriods.Where(p => p.ScopeNo <= 2)) row.SecondsPlayed = 720;
        var players = Enumerable.Range(0, 13).Select(i => new Player { FullName = $"Halftime player {i}", BrefPlayerId = $"hread{i:00}" }).ToArray();
        db.Players.AddRange(players);
        await db.SaveChangesAsync();

        var bench = players[4];
        var zero = players[10];
        var inactive = players[11];
        var notDressed = players[12];
        for (var i = 0; i < players.Length; i++)
        {
            var player = players[i];
            var team = i < 5 ? home : away;
            var hasPeriodRows = player != bench && player != inactive && player != notDressed;
            db.GamePlayers.Add(new GamePlayer
            {
                GameId = gameId, TeamSeasonId = team.TeamSeasonId, PlayerId = player.PlayerId,
                ParticipationStatus = player == inactive ? ParticipationStatuses.Inactive : player == notDressed ? ParticipationStatuses.Dnd
                    : player == bench ? ParticipationStatuses.Dnp : ParticipationStatuses.Played,
                StatusRaw = player == inactive ? "Inactive" : player == notDressed ? "Did Not Dress" : player == bench ? "Did Not Play" : null,
                IsStarter = hasPeriodRows && player != zero
            });
            if (!hasPeriodRows) continue;
            for (short quarter = 1; quarter <= 4; quarter++)
                db.PlayerBoxScores.Add(new PlayerBoxScore
                {
                    GameId = gameId, TeamSeasonId = team.TeamSeasonId, PlayerId = player.PlayerId, ScopeNo = quarter,
                    SourceSnapshotId = snapshotId, ParticipatedInScope = true, SecondsPlayed = player == zero ? 0 : 720,
                    Pts = player == zero ? 0 : 6, Pf = 0
                });
        }
        foreach (var (team, scores) in new[] { (home, new[] { 30, 35, 28, 25 }), (away, new[] { 27, 25, 26, 26 }) })
        {
            team.ReportedScore = scores.Sum();
            for (short quarter = 0; quarter <= 4; quarter++)
            {
                if (team == away || quarter == 0)
                    db.BoxScoreCoverage.Add(new BoxScoreCoverage
                    {
                        GameId = gameId, TeamSeasonId = team.TeamSeasonId, ScopeNo = quarter,
                        Dataset = BoxScoreDatasets.PlayerBasic, State = BoxScoreCoverageStates.Available, SourceSnapshotId = snapshotId
                    });
                if (quarter > 0)
                    db.LineScores.Add(new LineScore
                    {
                        GameId = gameId, TeamSeasonId = team.TeamSeasonId, ScopeNo = quarter,
                        Pts = scores[quarter - 1], SourceSnapshotId = snapshotId
                    });
            }
        }
        await db.SaveChangesAsync();
        return (home.TeamSeasonId, away.TeamSeasonId, snapshotId, bench.PlayerId, zero.PlayerId, inactive.PlayerId, notDressed.PlayerId,
            players.Select(p => p.PlayerId).ToArray());
    }

    private sealed class HalftimeManifest(HistoricalPlayerDayVerification.Fixture fixture, long[] addedPlayerIds) : ISeasonCardManifestBuilder
    {
        public async Task<SeasonCardManifestReport> BuildAsync(int seasonEndYear, CancellationToken cancellationToken = default)
        {
            var report = await new HistoricalPlayerDayVerification.Manifest(fixture).BuildAsync(seasonEndYear, cancellationToken);
            var ids = report.Request.PlayerIds.Concat(addedPlayerIds).ToArray();
            return report with { PlayerCount = ids.Length, Request = report.Request with { PlayerIds = ids, ExpectedPlayerIds = ids } };
        }

        public Task<SeasonCardManifestReport> BuildInCurrentTransactionAsync(int seasonEndYear, CancellationToken cancellationToken = default) =>
            BuildAsync(seasonEndYear, cancellationToken);
    }

    private static void VerifyHeader(HistoricalModelBatch batch, HistoricalDatasetJobInfo main,
        HistoricalDatasetPublicationInfo publication, HistoricalCalculationInput input)
    {
        var header = batch.Dataset;
        Check(batch.ReadContractVersion == HistoricalModelReadContract.Version && batch.FromDate == Day(1) && batch.ToDate == Day(5)
            && batch.Items.Count == 13 && batch.NextCursor is null,
            "A complete model batch lost its explicit read contract, selected inclusive dates or complete player-day count.");
        Check(header.DatasetId == main.Dataset.DatasetId && header.PublicationJobId == main.JobId
            && header.DatasetHash == main.Dataset.DatasetHash && header.ManifestHash == publication.ManifestHash
            && header.PublishedAt == publication.PublishedAt && header.SeasonEndYear == 2024
            && header.FromDate == Day(1) && header.ToDate == Day(5) && header.ExpectedDayCount == 5
            && header.ExpectedPlayerDayCount == 13 && header.ContractVersion == "historical-player-day-v2",
            "Model provenance is not tied to the selected published dataset and exact successful owner.");
        Check(header.SourceId == input.Source.SourceId && header.SourceHash == input.Source.SourceHash
            && header.SnapshotId == input.Source.SnapshotId && header.ReferencePublicationId == input.ReferencePublicationId
            && header.ReferenceManifestHash == input.ReferenceManifestHash && header.ProfileId == main.Dataset.ProfileId
            && header.ProfileHash.Length == 64 && header.ProfileVersion == CardCalculationProfile.DailyVersion
            && header.CalculatorVersion == CardCalculationProfile.CalculatorVersion && header.NumericContractVersion == "decimal-mathpow-v1",
            "The model batch switched its fixed source/reference/profile or omitted its numeric contract.");
    }

    private static void VerifyValues(IReadOnlyList<HistoricalModelPlayerDay> actual, HistoricalCalculationInput input,
        HistoricalPlayerDayVerification.Fixture fixture)
    {
        var calculator = new HistoricalPlayerDayCalculator();
        var expected = Enumerable.Range(1, 5).SelectMany(n => calculator.Calculate(input, Day(n)).Players
            .Select(p => (Day: Day(n), Player: p))).OrderBy(x => x.Day).ThenBy(x => x.Player.PlayerId).ToArray();
        Check(actual.Select(p => (p.AsOfDateExclusive, p.PlayerId)).SequenceEqual(expected.Select(p => (p.Day, p.Player.PlayerId))),
            "Stored model rows are missing or duplicate a chronological frozen player/day identity.");
        foreach (var (row, expectedRow) in actual.Zip(expected))
        {
            var value = expectedRow.Player.Value;
            Check(row.PlayerDayId > 0 && row.DatasetId > 0 && row.AnnualCardId == expectedRow.Player.AnnualCardId
                && row.ReferenceStatus == value.ReferenceStatus && row.ReferenceSeasonEndYear == value.ReferenceSeasonEndYear
                && row.Status == value.Status && row.IncludedPlayerGames == value.Coverage!.IncludedPlayerGames
                && row.ExcludedPlayerGames == (row.AsOfDateExclusive == Day(1) ? 0 : (int?)null) && row.CoverageStatus == value.Coverage.Status
                && row.DaysSinceLastObservation == value.DaysSinceLastObservation
                && row.DaysSinceLastParticipation == value.DaysSinceLastParticipation
                && row.InputHash.Length == 64 && row.ResultHash.Length == 64,
                "A player/day model projection lost its status, nullable annual reference, quality or dependency identity.");
            Check(JsonSerializer.Serialize(row.TeamStints) == JsonSerializer.Serialize(value.TeamStints)
                && JsonSerializer.Serialize(row.Issues) == JsonSerializer.Serialize(value.Issues),
                "Stored explanatory metadata changed or borrowed a later player's team history.");
            Check(row.Windows.Keys.Order().SequenceEqual(new[] { 0, 5, 10, 20 }), "Model output lacks one of its four stored windows.");
            foreach (var (size, expectedWindow) in new[] { (0, value.SeasonToDate) }.Concat(value.Windows.Select(x => (x.Key, x.Value))))
            {
                var window = row.Windows[size];
                Check(window.WindowSize == size && window.HalfLife == expectedWindow.HalfLife
                    && window.GamesObserved == expectedWindow.GamesObserved && window.GamesPlayed == expectedWindow.GamesPlayed
                    && window.GamesParticipationKnown == expectedWindow.GamesParticipationKnown
                    && window.FirstObservedDate == expectedWindow.FirstObservedDate && window.LatestObservedDate == expectedWindow.LatestObservedDate
                    && window.LatestPlayedDate == expectedWindow.LatestPlayedDate,
                    "Model window support or date boundaries differ from the approved frozen calculator.");
                Check(size == 0 ? window.PlayedGameIds is null && window.RosterGameIds is null
                    : window.PlayedGameIds!.SequenceEqual(expectedWindow.PlayedGameIds) && window.RosterGameIds!.SequenceEqual(expectedWindow.RosterGameIds),
                    "Model output materialized unbounded season IDs or changed independent recent membership lists.");
                Check(window.Participation == expectedWindow.Participation && window.StarterFrequency == expectedWindow.StarterFrequency
                    && window.H2TimeShare == expectedWindow.H2TimeShare,
                    "Model window global ratios lost paired denominators or exact decimal/null support.");
                Check(window.Halves.Keys.Order().SequenceEqual(new[] { CardScope.H1, CardScope.H2 }.Order()),
                    "Stored historical H1/H2 boundaries changed or full-game/overtime scope was added.");
                foreach (var (scope, half) in expectedWindow.Halves)
                {
                    var projected = window.Halves[scope];
                    Check(projected.Scope == scope && Same(projected.Metrics, half.Metrics) && projected.Metrics.Count == 20,
                        "A numeric metric differs from the frozen calculator, including stored fractional minutes.");
                    Check(Same(projected.Ratios, half.Ratios) && projected.Ratios.Count == 9,
                        "A model ratio lost its exact weighted values, paired denominators or missing support.");
                    Check(Same(projected.Shooting, half.Shooting) && projected.Shooting.Count == 3,
                        "A model shooting summary changed raw/weighted/smoothed values or its twenty-attempt annual prior.");
                    Check(JsonSerializer.Serialize(projected.Issues) == JsonSerializer.Serialize(half.Issues),
                        "Half-level issues changed during numeric reading.");
                }
            }
        }
        var opening = actual.Where(x => x.AsOfDateExclusive == Day(1)).ToArray();
        Check(opening.Length == 2 && opening.All(x => x.Status == "empty_current_season")
            && actual.All(x => x.PlayerId != fixture.Future || x.AsOfDateExclusive >= Day(5)),
            "Same-day/future identities or observations leaked into an earlier model day.");
        var known = actual.Single(x => x.PlayerId == fixture.Known && x.AsOfDateExclusive == Day(3));
        Check(known.Windows[0].Halves[CardScope.H1].Metrics["ast"].Total is null
            && known.Windows[0].Halves[CardScope.H1].Metrics["stl"].Total == 0m,
            "A missing numeric value was coerced to real zero or vice versa.");
        Check(actual.All(x => x.PlayerId != fixture.Newcomer || x.AsOfDateExclusive >= Day(4))
            && actual.Single(x => x.PlayerId == fixture.Newcomer && x.AsOfDateExclusive == Day(4)) is
            { AnnualCardId: null, Status: "ready", ReferenceStatus: "annual_reference_missing", ExcludedPlayerGames: null }
            && actual.Where(x => x.AsOfDateExclusive > Day(1)).All(x => x.ExcludedPlayerGames is null),
            "A fully excluded roster leaked an early identity, replaced a missing annual, or exposed unknown membership as zero.");
    }

    private static async Task VerifyPaging(IServiceProvider provider, HistoricalModelBatch all)
    {
        var rows = new List<HistoricalModelPlayerDay>();
        HistoricalModelReadCursor? after = null;
        var pages = 0;
        do
        {
            var page = await Read(provider, Request(all.Dataset.DatasetId) with { BatchSize = pages % 2 == 0 ? 1 : 2, After = after });
            Check(page.Items.Count is >= 1 and <= 2 && page.Dataset == all.Dataset,
                "Keyset paging lost its stable header or exceeded the requested player/day capacity.");
            rows.AddRange(page.Items); after = page.NextCursor; pages++;
            Check(pages <= all.Items.Count, "Model cursor did not advance.");
        } while (after is not null);
        Check(JsonSerializer.Serialize(rows) == JsonSerializer.Serialize(all.Items)
            && rows.Select(p => p.PlayerDayId).Distinct().Count() == all.Items.Count,
            "Paging across the middle of a game day duplicated, skipped or reordered player/day rows.");
        var first = await Read(provider, Request(all.Dataset.DatasetId) with { BatchSize = 1 });
        var replay = await Read(provider, Request(all.Dataset.DatasetId) with { BatchSize = 1 });
        Check(first.NextCursor is not null && JsonSerializer.Serialize(first) == JsonSerializer.Serialize(replay),
            "Identical first-page reads do not provide deterministic continuation.");
    }

    private static async Task VerifyFiltersAndCursors(IServiceProvider provider, HistoricalModelBatch all,
        HistoricalPlayerDayVerification.Fixture fixture, long newerId)
    {
        var filtered = Request(all.Dataset.DatasetId) with { PlayerIds = new[] { fixture.Newcomer, fixture.Known, fixture.Known }, BatchSize = 2 };
        var first = await Read(provider, filtered);
        var normalized = await Read(provider, filtered with { PlayerIds = new[] { fixture.Known, fixture.Newcomer } });
        Check(first.NextCursor is not null && JsonSerializer.Serialize(first) == JsonSerializer.Serialize(normalized),
            "Equivalent reordered/duplicate player filters changed cursor identity.");
        var continuation = await Read(provider, filtered with { PlayerIds = new[] { fixture.Known, fixture.Newcomer }, After = first.NextCursor });
        Check(continuation.Items.All(p => p.PlayerId == fixture.Known || p.PlayerId == fixture.Newcomer)
            && continuation.Items.All(p => Compare(p, first.Items[^1]) > 0),
            "Filtered continuation changed player selection or failed to advance date/player order.");
        var singleDate = await Read(provider, filtered with { FromDate = Day(3), ToDate = Day(3), BatchSize = 250 });
        Check(singleDate.Items.Count == 1 && singleDate.Items.All(p => p.AsOfDateExclusive == Day(3)) && singleDate.NextCursor is null,
            "Inclusive day filtering read another game's cutoff or an unnecessary continuation.");
        var absent = await Read(provider, Request(all.Dataset.DatasetId) with { PlayerIds = new[] { long.MaxValue } });
        var early = await Read(provider, Request(all.Dataset.DatasetId) with { FromDate = Day(1), ToDate = Day(4), PlayerIds = new[] { fixture.Future } });
        Check(absent.Items.Count == 0 && absent.NextCursor is null && early.Items.Count == 0 && early.NextCursor is null,
            "An absent/early player used a future, latest or fabricated zero-history fallback.");
        var pinned = await Read(provider, Request(all.Dataset.DatasetId) with { ExpectedManifestHash = all.Dataset.ManifestHash });
        Check(JsonSerializer.Serialize(pinned) == JsonSerializer.Serialize(all), "Pinning the correct manifest changed the projection.");
        var cursor = first.NextCursor!;
        await Reject(() => Read(provider, filtered with { After = cursor, PlayerIds = new[] { fixture.Dormant } }), "A cursor escaped its player selection.");
        await Reject(() => Read(provider, filtered with { After = cursor, FromDate = Day(2) }), "A cursor escaped its selected dates.");
        await Reject(() => Read(provider, filtered with { DatasetId = newerId, FromDate = Day(2), After = cursor }), "A cursor escaped its published dataset.");
        await Reject(() => Read(provider, filtered with { After = cursor with { ManifestHash = new('a', 64) } }), "A cursor escaped its published manifest.");
        await Reject(() => Read(provider, filtered with { After = cursor with { SelectionHash = new('b', 64) } }), "A modified selection hash was accepted.");
        await Reject(() => Read(provider, filtered with { After = cursor with { ReadContractVersion = "future-reader" } }), "An unsupported cursor contract was accepted.");
        await Reject(() => Read(provider, filtered with { After = cursor with { PlayerId = long.MaxValue } }), "A nonexistent cursor anchor skipped stored history.");
        await Reject(() => Read(provider, filtered with { After = cursor with { AsOfDateExclusive = Day(6) } }), "An out-of-range cursor anchor was accepted.");
        await Reject(() => Read(provider, filtered with { ExpectedManifestHash = new('f', 64) }), "A different expected manifest was silently read.");
    }

    private static async Task VerifyInvalidRequests(IServiceProvider provider, long datasetId, long legacyId)
    {
        var valid = Request(datasetId);
        foreach (var request in new[]
        {
            valid with { DatasetId = 0 }, valid with { DatasetId = long.MaxValue },
            valid with { FromDate = Day(4), ToDate = Day(3) }, valid with { FromDate = new DateOnly(2023,12,31) },
            valid with { ToDate = Day(6) }, valid with { BatchSize = 0 }, valid with { BatchSize = 251 },
            valid with { PlayerIds = Array.Empty<long>() }, valid with { PlayerIds = new long[] { 0 } },
            valid with { PlayerIds = new long[] { -1 } }, valid with { PlayerIds = Enumerable.Range(1,501).Select(x => (long)x).ToArray() },
            valid with { ExpectedManifestHash = "invalid" }, valid with { ExpectedManifestHash = new string('A',64) },
            valid with { DatasetId = legacyId, ToDate = Day(2) }
        }) await Reject(() => Read(provider, request), "An invalid/beyond-scope/unowned model selection was accepted.");
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        var observed = false;
        try { await Read(provider, valid, cancelled.Token); } catch (OperationCanceledException) { observed = true; }
        Check(observed, "A cancelled model read ignored its caller token.");
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await Reject(() => scope.ServiceProvider.GetRequiredService<IHistoricalModelReader>().ReadAsync(valid),
            "A model reader silently reused or committed a caller-owned transaction.");
    }

    private static async Task VerifyBoundedQueries(string connection, HistoricalPlayerDayVerification.Fixture fixture, HistoricalModelBatch all)
    {
        var probe = new QueryProbe();
        await using var provider = Provider(connection, fixture, probe);
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
        var reader = scope.ServiceProvider.GetRequiredService<IHistoricalModelReader>();
        var request = Request(all.Dataset.DatasetId) with { BatchSize = 1 };
        probe.Reset();
        var first = await reader.ReadAsync(request);
        VerifyQueryShape(probe, expectedSelects: 4, maximumRows: 1);
        Check(db.ChangeTracker.Entries().Count() == 0, "Read-only model projection began tracking EF entities.");
        var smallCount = probe.Commands.Count(x => x.Sql.Contains("SELECT", StringComparison.OrdinalIgnoreCase));
        probe.Reset();
        await reader.ReadAsync(request with { BatchSize = 250 });
        VerifyQueryShape(probe, expectedSelects: 4, maximumRows: 250);
        Check(smallCount == probe.Commands.Count(x => x.Sql.Contains("SELECT", StringComparison.OrdinalIgnoreCase)),
            "The model reader performs additional SQL for each returned player.");
        probe.Reset();
        await reader.ReadAsync(request with { After = first.NextCursor });
        VerifyQueryShape(probe, expectedSelects: 5, maximumRows: 1);
        probe.Reset();
        await Reject(() => reader.ReadAsync(request with { After = first.NextCursor! with { PlayerId = long.MaxValue } }),
            "A nonexistent anchor in an otherwise valid all-player cursor was accepted.");
        Check(probe.Commands.Any(x => x.Sql.Contains("HistoricalModelRead/anchor", StringComparison.Ordinal))
            && probe.Commands.All(x => !x.Sql.Contains("HistoricalModelRead/players", StringComparison.Ordinal)),
            "A cursor with a nonexistent anchor bypassed its exact dataset/day/player existence check.");
        probe.Reset();
        await reader.ReadAsync(request with { PlayerIds = new[] { long.MaxValue } });
        Check(probe.Commands.Count(x => x.Sql.Contains("SELECT", StringComparison.OrdinalIgnoreCase)) == 2
            && probe.Commands.All(x => !x.Sql.Contains("historical_player_windows", StringComparison.OrdinalIgnoreCase)
                && !x.Sql.Contains("historical_player_window_halves", StringComparison.OrdinalIgnoreCase)),
            "An empty model page read numeric rows or ran whole-dataset shape/manifest queries.");
        probe.Reset();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        probe.HoldWindows = true;
        var pending = reader.ReadAsync(request, cancellation.Token);
        try
        {
            await probe.WindowsEntered.Task.WaitAsync(TimeSpan.FromSeconds(8));
            cancellation.Cancel();
            var cancelled = false;
            try { await pending; } catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && db.Database.CurrentTransaction is null,
                "Cancellation after header/player reads ignored the token or left a context transaction open.");
        }
        finally { cancellation.Cancel(); probe.HoldWindows = false; }
        probe.Reset();
        var resumed = await reader.ReadAsync(request);
        Check(JsonSerializer.Serialize(resumed) == JsonSerializer.Serialize(first) && db.ChangeTracker.Entries().Count() == 0,
            "The same context could not resume a deterministic model read after in-flight cancellation.");
    }

    private static void VerifyQueryShape(QueryProbe probe, int expectedSelects, int maximumRows)
    {
        var reads = probe.Commands.Where(x => x.Sql.Contains("SELECT", StringComparison.OrdinalIgnoreCase)).ToArray();
        Check(reads.Length == expectedSelects && reads.All(x => x.Isolation == IsolationLevel.RepeatableRead)
            && probe.Commands.Any(x => x.Sql.Contains("SET TRANSACTION READ ONLY", StringComparison.OrdinalIgnoreCase))
            && probe.ReadOnlySetting == "on", "Model query count, database read-only mode or repeatable-read isolation is incorrect.");
        Check(reads.All(x => !new[] { "nba.", "historical_card_source_games", "card_input_observations", "card_input_roster",
            "card_input_snapshots", "card_publication_items", "player_season_cards", "result_json" }
            .Any(forbidden => x.Sql.Contains(forbidden, StringComparison.OrdinalIgnoreCase))),
            "Model reads loaded mutable canonical data, raw history, full results or rebuilt the entire publication manifest.");
        Check(reads.Any(x => x.Sql.Contains("historical_player_days", StringComparison.OrdinalIgnoreCase)
            && x.Sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase))
            && reads.All(x => !x.Sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase)),
            "Player/day data was loaded without a database limit or used offset pagination.");
        var numeric = reads.Where(x => x.Sql.Contains("historical_player_windows", StringComparison.OrdinalIgnoreCase)
            || x.Sql.Contains("historical_player_window_halves", StringComparison.OrdinalIgnoreCase)).ToArray();
        Check(numeric.Length == 2 && numeric.All(x => x.LongArrayLengths.Count > 0 && x.LongArrayLengths.All(n => n <= maximumRows)),
            "Window/half queries were not limited to the current player/day batch.");
    }

    private static void VerifyImmutableCollections(HistoricalModelBatch batch)
    {
        CheckReadOnly(batch.Items, "batch items");
        foreach (var row in batch.Items)
        {
            CheckReadOnly(row.Windows, "window map"); CheckReadOnly(row.TeamStints, "team stints"); CheckReadOnly(row.Issues, "player issues");
            foreach (var stint in row.TeamStints) CheckReadOnly(stint.TeamSeasonIds, "team season IDs");
            foreach (var window in row.Windows.Values)
            {
                if (window.PlayedGameIds is not null) CheckReadOnly(window.PlayedGameIds, "played IDs");
                if (window.RosterGameIds is not null) CheckReadOnly(window.RosterGameIds, "roster IDs");
                CheckReadOnly(window.Halves, "halves");
                foreach (var half in window.Halves.Values)
                {
                    CheckReadOnly(half.Metrics, "metrics"); CheckReadOnly(half.Ratios, "ratios");
                    CheckReadOnly(half.Shooting, "shooting"); CheckReadOnly(half.Issues, "half issues");
                }
            }
        }
    }

    private static void CheckReadOnly(object value, string description)
    {
        Check(value is not IList list || list.IsReadOnly, "Mutable model collection: " + description);
        Check(value is not IDictionary dictionary || dictionary.IsReadOnly, "Mutable model dictionary: " + description);
    }

    private static async Task<long> LegacyUnboundPublication(string connection, IServiceProvider provider, HistoricalCalculationInput input)
    {
        var prepared = await Call(provider, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>().PrepareAsync(input.Source.SourceId,
            input.ReferencePublicationId, Day(1), Day(2)));
        foreach (var n in new[] { 1, 2 }) await Call(provider, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>()
            .WriteDayAsync(prepared.Dataset.DatasetId, new HistoricalPlayerDayCalculator().Calculate(input, Day(n))));
        await Sql(connection, $"UPDATE ml.historical_player_datasets SET status='published',published_at=now(),manifest_hash=repeat('c',64) WHERE dataset_id={prepared.Dataset.DatasetId}");
        return prepared.Dataset.DatasetId;
    }

    private static async Task<HistoricalDatasetJobInfo> Prepare(IServiceProvider provider, long source, long reference, int from, int to, string key)
    {
        var queued = await Call(provider, s => s.GetRequiredService<IHistoricalDatasetQueue>().EnqueueAsync(new(2024, source, reference, Day(from), Day(to), key)));
        Check(await Call(provider, s => s.GetRequiredService<IHistoricalDatasetJobProcessor>().ProcessNextAsync(CancellationToken.None)) == queued.JobId,
            "The model fixture did not execute its actual queued historical preparation.");
        return await Call(provider, s => s.GetRequiredService<IHistoricalDatasetQueue>().GetJobAsync(queued.JobId));
    }
    private static HistoricalModelReadRequest Request(long id) => new(id, Day(1), Day(5));
    private static DateOnly Day(int day) => new(2024,1,day);
    private static int Compare(HistoricalModelPlayerDay left, HistoricalModelPlayerDay right) => left.AsOfDateExclusive != right.AsOfDateExclusive
        ? left.AsOfDateExclusive.CompareTo(right.AsOfDateExclusive) : left.PlayerId.CompareTo(right.PlayerId);
    private static bool Same<T>(IReadOnlyDictionary<string,T> actual, IReadOnlyDictionary<string,T> expected) => actual.Count == expected.Count
        && expected.All(pair => actual.TryGetValue(pair.Key, out var value) && Equals(value, pair.Value));
    private static Task<HistoricalModelBatch> Read(IServiceProvider provider, HistoricalModelReadRequest request, CancellationToken token = default) =>
        Call(provider, s => s.GetRequiredService<IHistoricalModelReader>().ReadAsync(request, token));
    private static async Task<T> Call<T>(IServiceProvider provider, Func<IServiceProvider,Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider); }
    private static ServiceProvider Provider(string connection, HistoricalPlayerDayVerification.Fixture? fixture = null,
        QueryProbe? probe = null, ISeasonCardManifestBuilder? manifest = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["ConnectionStrings:NbaBetMotor"] = connection }).Build();
        var services = new ServiceCollection(); services.AddLogging(); services.AddApplication(); services.AddInfrastructure(config);
        services.AddScoped<NbaDbContext>(_ => Context(connection, probe));
        if (manifest is not null) services.AddSingleton(manifest);
        else if (fixture is not null) services.AddSingleton<ISeasonCardManifestBuilder>(new HistoricalPlayerDayVerification.Manifest(fixture));
        return services.BuildServiceProvider();
    }
    private static NbaDbContext Context(string connection, QueryProbe? probe = null)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection, p => p.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(options); if (probe is not null) options.AddInterceptors(probe); return new(options.Options);
    }
    private static async Task Sql(string connection, string sql)
    { await using var c = new NpgsqlConnection(connection); await c.OpenAsync(); await using var command = new NpgsqlCommand(sql,c); await command.ExecuteNonQueryAsync(); }
    private static async Task<string> Fingerprint(string connection)
    {
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        var tables = new List<(string Schema,string Name)>();
        await using (var command = new NpgsqlCommand("SELECT table_schema,table_name FROM information_schema.tables WHERE table_schema IN ('nba','ml') AND table_type='BASE TABLE' ORDER BY table_schema,table_name",c))
        await using (var reader = await command.ExecuteReaderAsync()) while (await reader.ReadAsync()) tables.Add((reader.GetString(0),reader.GetString(1)));
        var hashes = new List<string>();
        foreach (var (schema,table) in tables)
        {
            await using var command = new NpgsqlCommand("SELECT count(*)::text||':'||md5(coalesce(string_agg(h,'' ORDER BY h),'')) FROM (SELECT md5(to_jsonb(t)::text) h FROM \""+schema+"\".\""+table+"\" t) rows",c);
            hashes.Add(schema+'.'+table+':'+(string)(await command.ExecuteScalarAsync())!);
        }
        return string.Join('|',hashes);
    }
    private static async Task Reject(Func<Task> action, string message)
    { var rejected=false; try { await action(); } catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException) { rejected=true; } Check(rejected,message); }
    private static void Check(bool condition,string message) { if (!condition) throw new InvalidOperationException(message); _checks++; }
    private sealed record Observed(string Sql, IsolationLevel? Isolation, IReadOnlyList<int> LongArrayLengths);
    private sealed class QueryProbe : DbCommandInterceptor
    {
        public List<Observed> Commands { get; } = [];
        public string? ReadOnlySetting { get; private set; }
        public bool HoldWindows { get; set; }
        public TaskCompletionSource WindowsEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Reset() { Commands.Clear(); ReadOnlySetting=null; }
        private void Capture(DbCommand command) => Commands.Add(new(command.CommandText, command.Transaction?.IsolationLevel,
            command.Parameters.Cast<DbParameter>().Where(p => p.Value is long[]).Select(p => ((long[])p.Value!).Length).ToArray()));
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData data,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken=default)
        {
            Capture(command);
            if (ReadOnlySetting is null && command.Transaction is NpgsqlTransaction transaction && command.Connection is NpgsqlConnection connection)
            {
                await using var verify = new NpgsqlCommand("SELECT current_setting('transaction_read_only')",connection,transaction);
                ReadOnlySetting = (string)(await verify.ExecuteScalarAsync(cancellationToken))!;
            }
            if (HoldWindows && command.CommandText.Contains("HistoricalModelRead/windows", StringComparison.Ordinal))
            {
                WindowsEntered.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            return await base.ReaderExecutingAsync(command,data,result,cancellationToken);
        }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData data,
            InterceptionResult<int> result, CancellationToken cancellationToken=default)
        { Capture(command); return base.NonQueryExecutingAsync(command,data,result,cancellationToken); }
        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData data,
            InterceptionResult<object> result, CancellationToken cancellationToken=default)
        { Capture(command); return base.ScalarExecutingAsync(command,data,result,cancellationToken); }
    }
}
