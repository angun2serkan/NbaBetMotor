using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

/// <summary>One freshly started, runner-owned worker: no benchmark-only result graph is retained across days.</summary>
internal static class HistoricalMonthlyScaleVerification
{
    private const string Prefix = "nba_scrape_workflow_test_monthly_";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static int _checks;

    public static async Task SetupAsync(string connection)
    {
        ValidateConnection(connection);
        var path = RequiredPath("NBA_MONTHLY_SCALE_FIXTURE");
        await using var provider = HistoricalWeeklyPilotVerification.ScaleProvider(connection, new WeeklyPilotMeasurements());
        await Call(provider, async s => { await s.GetRequiredService<NbaDbContext>().Database.MigrateAsync(); return true; });
        var fixture = await HistoricalWeeklyPilotFixture.SeedAsync(connection, provider, 31);
        Check(fixture.Games.Count == 72 && fixture.Cutoffs.Length == 31, "The monthly source fixture is incomplete.");
        var metadata = new FixtureMetadata(fixture.PublicationId, fixture.AnnualSnapshotId, fixture.AnnualPlayerIds,
            fixture.RegularPlayerIds, fixture.Known, fixture.Dormant, fixture.MissingAnnual, fixture.Newcomer,
            fixture.Future, fixture.ReviewIds, fixture.Games.ToArray(), fixture.CutoffCount);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(metadata, Json));
        Console.WriteLine("Historical monthly scale setup verification passed: deterministic 72-game source, 31 cutoffs and fixed prior annual publication.");
    }

    public static async Task RunWorkerAsync(string connection, string pathKind, int dayCount)
    {
        ValidateConnection(connection);
        if (pathKind is not ("legacy" or "shared") || dayCount is not (7 or 31)) throw new ArgumentException("Select legacy/shared and 7/31 cutoffs.");
        var metadata = JsonSerializer.Deserialize<FixtureMetadata>(await File.ReadAllTextAsync(RequiredPath("NBA_MONTHLY_SCALE_FIXTURE")), Json)
            ?? throw new InvalidOperationException("Monthly source fixture metadata is missing.");
        if (metadata.CutoffCount != 31 || metadata.Games.Length != 72) throw new InvalidOperationException("All workers must use the same monthly source.");
        var month = metadata.ToFixture();
        var fixture = month with { CutoffCount = dayCount };
        _checks = 0;
        var meter = new WeeklyPilotMeasurements();
        var measurements = new MonthlyScaleMeasurements(meter);
        await using var provider = HistoricalWeeklyPilotVerification.ScaleProvider(connection, meter, fixture);
        var before = await HistoricalWeeklyPilotVerification.ScaleStorage(connection);
        var annual = await Call(provider, s => s.GetRequiredService<ICardPersistenceStore>().GetPublicationAsync(fixture.PublicationId));
        Check(annual.Kind == "annual" && annual.PublicationScope == "full" && annual.SeasonEndYear == 2023, "An exact prior annual publication is required.");
        // Only scalar IDs and hashes survive iterations. Full captures and daily result values remain scoped.
        var snapshots = new List<SnapshotIdentity>();
        var states = new List<StateIdentity>();
        HistoricalDatasetJobInfo? job = null;
        long? sourceId = null;
        var production = await measurements.MeasureAsync("streamed_capture_generate_publish", async () =>
        {
            if (pathKind == "legacy")
            {
                foreach (var cutoff in fixture.Cutoffs)
                {
                    var snapshotId = await CaptureLegacy(provider, fixture, cutoff);
                    snapshots.Add(new(cutoff, snapshotId));
                    var generated = await Call(provider, s => s.GetRequiredService<IDailyStateGenerationService>().GenerateAsync(
                        new(snapshotId, $"monthly-legacy-{cutoff:yyyy-MM-dd}", fixture.PublicationId)));
                    Check(generated.Run.Status == "succeeded" && generated.PublicationStatus == "published", "A streamed legacy day did not publish.");
                    foreach (var item in generated.Run.Items)
                        states.Add(new(cutoff, item.PlayerId, item.DailyStateId ?? throw new InvalidOperationException("A completed state ID is missing.")));
                }
            }
            else
            {
                var capture = await Call(provider, s => s.GetRequiredService<IHistoricalCardSourceService>().CaptureAsync(fixture.SeasonEndYear));
                sourceId = capture.Source.SourceId;
                job = await Call(provider, s => s.GetRequiredService<IHistoricalDatasetQueue>().EnqueueAsync(
                    new(fixture.SeasonEndYear, sourceId.Value, fixture.PublicationId, fixture.FromDate, fixture.ToDate, $"monthly-shared-{dayCount}")));
                Check(await Call(provider, s => s.GetRequiredService<IHistoricalDatasetJobProcessor>().ProcessNextAsync(CancellationToken.None)) == job.JobId,
                    "The monthly shared processor did not claim its exact job.");
                await Call(provider, s => s.GetRequiredService<IHistoricalDatasetPublicationService>().PublishAsync(job.JobId));
                job = await Call(provider, s => s.GetRequiredService<IHistoricalDatasetQueue>().GetJobAsync(job.JobId));
                Check(job.Status == "succeeded" && job.Dataset.Status == "published", "The monthly shared dataset did not publish.");
            }
        });
        var after = await HistoricalWeeklyPilotVerification.ScaleStorage(connection);
        var expected = dayCount == 7 ? 179 : 803;
        var rows = new List<RowDigest>(expected);
        var support = new Dictionary<string, int>(StringComparer.Ordinal);
        // Source catalogue metadata is small; raw observations are loaded only in the later unmeasured audit.
        StoredHistoricalCardSource? source = sourceId.HasValue
            ? await Call(provider, s => s.GetRequiredService<IHistoricalCardSourceService>().GetAsync(sourceId.Value)) : null;
        var reads = await measurements.MeasureAsync("result_reads_and_semantic_digests", async () =>
        {
            if (pathKind == "legacy")
            {
                foreach (var identity in states.OrderBy(s => s.Date).ThenBy(s => s.PlayerId))
                {
                    var stored = await Call(provider, s => s.GetRequiredService<ICardPersistenceStore>().GetDailyAsync(identity.StateId));
                    Check(stored.Value.PlayerId == identity.PlayerId && stored.Value.AsOfDateExclusive == identity.Date,
                        "The legacy state crossed a selected player/day identity.");
                    Add(rows, support, LegacyValue(stored));
                }
            }
            else
            {
                HistoricalModelReadCursor? cursor = null;
                string? manifest = null;
                do
                {
                    var batch = await Call(provider, s => s.GetRequiredService<IHistoricalModelReader>().ReadAsync(
                        new(job!.Dataset.DatasetId, fixture.FromDate, fixture.ToDate, BatchSize: 100, After: cursor, ExpectedManifestHash: manifest)));
                    manifest ??= batch.Dataset.ManifestHash;
                    foreach (var value in batch.Items)
                    {
                        Check(value.DatasetId == job!.Dataset.DatasetId, "The model reader changed selected datasets.");
                        Add(rows, support, SharedValue(value, source!));
                    }
                    cursor = batch.NextCursor;
                } while (cursor is not null);
            }
        });
        Check(rows.Count == expected && rows.Select(r => (r.Date, r.PlayerId)).Distinct().Count() == expected,
            "The selected cutoff player universe is incomplete or duplicated.");
        Check(rows.All(r => r.PlayerId != fixture.Future), "A future-only player leaked into a measured cutoff.");
        Check(rows.Where(r => r.PlayerId == fixture.Newcomer).All(r => r.Date >= new DateOnly(2024, 1, 4)), "A same-day newcomer leaked into an earlier cutoff.");

        var rawPrefixes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (pathKind == "legacy")
        {
            // Audit reads and JSON hashing are intentionally outside the production/read measurements.
            foreach (var identity in snapshots)
            {
                var stored = await Call(provider, s => s.GetRequiredService<ICardPersistenceStore>().LoadSnapshotAsync(identity.SnapshotId));
                rawPrefixes.Add(Iso(identity.Date), HistoricalWeeklyPilotVerification.ScaleRawDigest(stored.Capture));
            }
        }
        else
        {
            var input = await Call(provider, s => s.GetRequiredService<IHistoricalCalculationInputReader>().LoadAsync(sourceId!.Value, fixture.PublicationId));
            var frozen = await Call(provider, s => s.GetRequiredService<ICardPersistenceStore>().LoadSnapshotAsync(input.Source.SnapshotId));
            foreach (var cutoff in fixture.Cutoffs)
            {
                var prefix = input.Source.Games.Where(g => g.GameDate < cutoff).ToArray();
                var gameIds = prefix.Select(g => g.GameId).ToHashSet();
                var comparable = new
                {
                    observations = input.Observations.Where(g => g.GameDate < cutoff).OrderBy(g => g.PlayerId).ThenBy(g => g.GameDate).ThenBy(g => g.GameId),
                    games = prefix.Select(g => g.GameId).Order(),
                    players = input.References.Select(r => r.PlayerId).Concat(prefix.SelectMany(g => g.RosterPlayerIds)).Distinct().Order(),
                    exclusions = (frozen.Capture.ExcludedGames ?? []).Where(g => gameIds.Contains(g.GameId)).OrderBy(g => g.GameId)
                };
                rawPrefixes.Add(Iso(cutoff), HistoricalWeeklyPilotVerification.ScaleDigest(comparable));
            }
        }
        await using var profileScope = provider.CreateAsyncScope();
        var auditDb = profileScope.ServiceProvider.GetRequiredService<NbaDbContext>();
        var profile = await auditDb.CardProfiles.AsNoTracking().SingleAsync(p => p.Kind == "daily");
        var canonicalPlayerCount = await auditDb.Players.CountAsync();
        var result = new
        {
            reportVersion = "historical-monthly-scale-worker-v1", passed = true, checks = _checks,
            pathKind, dayCount, generatedAtUtc = DateTimeOffset.UtcNow,
            environment = new { runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
                os = System.Runtime.InteropServices.RuntimeInformation.OSDescription, processorCount = Environment.ProcessorCount,
                processId = Environment.ProcessId, processIsolation = "one fresh dotnet process per cohort" },
            scope = new { fixture.SeasonEndYear, fixture.FromDate, fixture.ToDate, canonicalPlayerCount,
                annualPlayerCount = fixture.AnnualPlayerIds.Length, sourceCatalogGames = fixture.Games.Count,
                expectedPlayerDays = expected, actualPlayerDays = rows.Count,
                playerDaysPerCutoff = rows.GroupBy(r => r.Date).Select(g => new { date = g.Key, players = g.Count() }) },
            equality = new { passed = true, checks = _checks, statuses = support,
                compared = "Full common model values, exact decimal/null windows/halves, roles, shooting, coverage, recent IDs, reference, recency, team stints, issues and approved derived differences.",
                normalized = "Storage-generated IDs/timestamps/hash encodings and unbounded season membership are excluded; all model numeric and explanatory fields remain." },
            immutableReference = new { publicationId = fixture.PublicationId, referenceManifestHash = annual.ManifestHash,
                profileId = profile.ProfileId, profileHash = profile.ProfileHash,
                profileVersion = profile.Version, profile.CalculatorVersion, profile.NumericContractVersion },
            phases = new[] { production, reads }, productionAggregate = production,
            before, after, delta = HistoricalWeeklyPilotVerification.ScaleDelta(before, after),
            rawPrefixDigests = rawPrefixes, rowSemanticDigests = rows,
            semanticDigestAggregate = HistoricalWeeklyPilotVerification.ScaleDigest(rows),
            measurementContract = new { trials = 1, noForcedGc = true,
                production = "Sequential capture/generate/publish for legacy days; one source and real shared queue/processor/publication; only IDs retained by the harness.",
                reads = "Legacy one stored result at a time; shared model batches <=100; both include semantic normalization and SHA256 generation.",
                audit = "Storage inventory, raw-prefix JSON hashing, final metadata and source preservation are outside measured phases.",
                memory = "Per-phase allocations and sampled managed heap/RSS; lifecycle RSS includes .NET startup. Sampling is a lower bound, not an exact instantaneous peak or PostgreSQL memory measurement." }
        };
        await File.WriteAllTextAsync(RequiredPath("NBA_MONTHLY_SCALE_REPORT"), JsonSerializer.Serialize(result, Json) + Environment.NewLine);
        Console.WriteLine($"Historical monthly scale worker verification passed: {pathKind}/{dayCount}, {_checks} checks, {rows.Count} player-days.");
    }

    private static async Task<long> CaptureLegacy(IServiceProvider provider, HistoricalWeeklyPilotFixture.Fixture fixture, DateOnly cutoff)
    {
        var snapshot = await Call(provider, s => s.GetRequiredService<ICardPersistenceStore>().CaptureAsync(fixture.DailyRequest(cutoff)));
        return snapshot.SnapshotId;
    }
    private static void Add(List<RowDigest> rows, IDictionary<string, int> statuses, ComparableValue value)
    {
        Check(value.Windows.Keys.Order().SequenceEqual(new[] { 0, 5, 10, 20 }), "A compared state lacks four approved windows.");
        foreach (var (size, window) in value.Windows)
        {
            Check(window.WindowSize == size && (size == 0 ? window.HalfLife is null : window.HalfLife == size), "A window changed its half-life.");
            Check(new[] { window.FirstObservedDate, window.LatestObservedDate, window.LatestPlayedDate }.All(d => d is null || d < value.AsOfDateExclusive), "A window crossed its strict cutoff.");
            foreach (var half in new[] { CardScope.H1, CardScope.H2 })
                Check(window.Halves.TryGetValue(half, out var summary) && summary.Scope == half && summary.Metrics.Count == 20
                    && summary.Ratios.Count == 9 && summary.Shooting.Count == 3, "A compared state lost its typed numeric shape.");
        }
        rows.Add(new(value.AsOfDateExclusive, value.PlayerId, HistoricalWeeklyPilotVerification.ScaleDigest(value)));
        statuses.TryGetValue(value.Status, out var previousCount);
        statuses[value.Status] = previousCount + 1;
    }
    private static ComparableValue LegacyValue(StoredDailyState stored)
    {
        var v = stored.Value;
        var windows = new Dictionary<int, HistoricalModelWindow> { [0] = Window(0, v.SeasonToDate) };
        foreach (var (size, w) in v.Windows) windows.Add(size, Window(size, w));
        return new(v.PlayerId, v.AsOfDateExclusive, stored.AnnualCardId, v.ReferenceStatus, v.ReferenceSeasonEndYear,
            v.Status, v.Coverage!.IncludedPlayerGames, v.Coverage.ExcludedPlayerGames, v.Coverage.Status,
            v.DaysSinceLastObservation, v.DaysSinceLastParticipation, windows, v.TeamStints, v.Issues, v.Coverage, v.Differences);
    }
    private static HistoricalModelWindow Window(int size, CardWindowSummary w) => new(size, w.HalfLife,
        w.GamesObserved, w.GamesPlayed, w.GamesParticipationKnown, w.FirstObservedDate, w.LatestObservedDate,
        w.LatestPlayedDate, size == 0 ? null : w.PlayedGameIds, size == 0 ? null : w.RosterGameIds,
        w.Participation, w.StarterFrequency, w.H2TimeShare, w.Halves);
    private static ComparableValue SharedValue(HistoricalModelPlayerDay v, StoredHistoricalCardSource source)
    {
        var prefix = source.Games.Where(g => g.GameDate < v.AsOfDateExclusive).ToArray();
        var excluded = prefix.Where(g => g.IsExcluded).ToArray();
        var coverage = new CardSeasonCoverage("exclude_pending_reviews_v1", prefix.Length, prefix.Length - excluded.Length,
            excluded.Length, v.IncludedPlayerGames, v.ExcludedPlayerGames ?? throw new InvalidOperationException("The archived legacy scale benchmark requires known excluded-player membership."),
            excluded.Where(g => g.RosterPlayerIds.Contains(v.PlayerId)).Select(g => g.GameId).Order().ToArray(), v.CoverageStatus);
        var converted = v.Windows.Where(p => p.Key != 0).ToDictionary(p => p.Key, p => new CardWindowSummary(p.Key,
            p.Value.HalfLife, p.Value.GamesObserved, p.Value.GamesPlayed, p.Value.GamesParticipationKnown,
            p.Value.PlayedGameIds!, p.Value.RosterGameIds!, p.Value.FirstObservedDate, p.Value.LatestObservedDate,
            p.Value.LatestPlayedDate, p.Value.Participation, p.Value.StarterFrequency, p.Value.Halves, p.Value.H2TimeShare));
        var engine = typeof(DailyStateCalculator).Assembly.GetType("NbaBetMotor.Application.PlayerCards.CardCalculationEngine")!;
        var differences = (IReadOnlyList<CardWindowDifference>)engine.GetMethod("Differences", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [converted])!;
        return new(v.PlayerId, v.AsOfDateExclusive, v.AnnualCardId, v.ReferenceStatus, v.ReferenceSeasonEndYear,
            v.Status, v.IncludedPlayerGames, v.ExcludedPlayerGames, v.CoverageStatus, v.DaysSinceLastObservation,
            v.DaysSinceLastParticipation, v.Windows, v.TeamStints, v.Issues, coverage, differences);
    }

    private static void ValidateConnection(string connection)
    {
        var name = new NpgsqlConnectionStringBuilder(connection).Database ?? "";
        if (!name.StartsWith(Prefix, StringComparison.Ordinal) || name.Length > 63
            || name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '_')))
            throw new InvalidOperationException("Monthly scale modes require a runner-owned disposable database.");
    }
    private static string RequiredPath(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } path ? path
        : throw new InvalidOperationException($"{name} must be supplied by the isolated runner.");
    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); _checks++; }
    private static async Task<T> Call<T>(IServiceProvider provider, Func<IServiceProvider, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider); }

    private sealed record FixtureMetadata(long PublicationId, long AnnualSnapshotId, long[] AnnualPlayerIds,
        long[] RegularPlayerIds, long Known, long Dormant, long MissingAnnual, long Newcomer, long Future,
        long[] ReviewIds, HistoricalWeeklyPilotFixture.GameBinding[] Games, int CutoffCount)
    {
        public HistoricalWeeklyPilotFixture.Fixture ToFixture() => new(PublicationId, AnnualSnapshotId, AnnualPlayerIds,
            RegularPlayerIds, Known, Dormant, MissingAnnual, Newcomer, Future, ReviewIds, Games, CutoffCount);
    }
    private sealed record SnapshotIdentity(DateOnly Date, long SnapshotId);
    private sealed record StateIdentity(DateOnly Date, long PlayerId, long StateId);
    private sealed record RowDigest(DateOnly Date, long PlayerId, string Hash);
    private sealed record ComparableValue(long PlayerId, DateOnly AsOfDateExclusive, long? AnnualCardId,
        string ReferenceStatus, int? ReferenceSeasonEndYear, string Status, int IncludedPlayerGames,
        int? ExcludedPlayerGames, string CoverageStatus, int? DaysSinceLastObservation,
        int? DaysSinceLastParticipation, IReadOnlyDictionary<int, HistoricalModelWindow> Windows,
        IReadOnlyList<CardTeamStint> TeamStints, IReadOnlyList<CardIssue> Issues, CardSeasonCoverage Coverage,
        IReadOnlyList<CardWindowDifference> Differences);
}

// Reuse the reviewed weekly storage/canonical helpers without changing the Step18 behavior or evidence format.
internal static partial class HistoricalWeeklyPilotVerification
{
    internal static ServiceProvider ScaleProvider(string connection, WeeklyPilotMeasurements meter,
        HistoricalWeeklyPilotFixture.Fixture? fixture = null) => Provider(connection, meter, fixture);
    internal static async Task<object> ScaleStorage(string connection) => await Storage(connection);
    internal static object ScaleDelta(object before, object after) => Delta((StorageSize)before, (StorageSize)after);
    internal static string ScaleRawDigest(CardInputCapture value) => Digest(RawPrefix(value));
    internal static string ScaleDigest(object? value) => Digest(value);
}
