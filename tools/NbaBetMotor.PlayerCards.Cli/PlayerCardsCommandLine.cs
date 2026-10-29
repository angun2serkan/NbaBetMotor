using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Application;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Application.Seasons;
using NbaBetMotor.Infrastructure;
using Npgsql;

namespace NbaBetMotor.PlayerCards.Cli;

internal static class PlayerCardsCommandLine
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true
    };

    public static async Task<int> RunAsync(string[] args)
    {
        Options options;
        try { options = Parse(args); }
        catch (ValidationError error) { return ReportError(2, "invalid", error.Code, error.Message); }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return ReportError(2, "invalid", "invalid_arguments", "An argument or file path is invalid or unavailable.");
        }
        if (options.Help)
        {
            Console.WriteLine(HelpText);
            return 0;
        }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, signal) =>
        {
            // A second Ctrl+C retains the console's force-termination behavior.
            if (cancellation.IsCancellationRequested) return;
            signal.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            var clock = TimeProvider.System;
            var manifest = options.ManifestPath is null ? null
                : await ReadManifestAsync(options.ManifestPath, clock, cancellation.Token);
            var configuration = Configure(options.SettingsPath);
            var outcome = await ExecuteAsync(options, manifest, configuration, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            Console.WriteLine(JsonSerializer.Serialize(outcome.Report, JsonOptions));
            return outcome.ExitCode;
        }
        catch (ValidationError error) { return ReportError(2, "invalid", error.Code, error.Message); }
        catch (OperationCanceledException) { return ReportError(130, "cancelled", "cancelled", "Operation cancelled."); }
        catch (ArgumentException)
        {
            return ReportError(2, "invalid", "invalid_request", "The manifest, selected snapshot or generation options are invalid.");
        }
        catch (KeyNotFoundException)
        {
            return ReportError(2, "invalid", "record_not_found", "The requested snapshot or run does not exist.");
        }
        catch (InvalidOperationException)
        {
            return ReportError(3, "blocked", "operation_blocked", "The operation is blocked by its current state or dependencies.");
        }
        catch (Exception)
        {
            // Provider messages and exception details may contain connection strings, SQL or file contents.
            return ReportError(1, "failed", "operation_failed", "The operation failed. Check configuration, database availability and schema readiness.");
        }
        finally { Console.CancelKeyPress -= cancel; }
    }

    private static async Task<Outcome> ExecuteAsync(Options options, CardInputReadRequest? manifest,
        IConfiguration configuration, CancellationToken token)
    {
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.ClearProviders());
        if (options.Command == "prepare")
        {
            var raw = configuration["Scraping:RawHtmlDirectory"] ?? Path.Combine("data", "raw-html");
            var settingsDirectory = Path.GetDirectoryName(options.SettingsPath ?? FindDefaultSettings()) ?? Directory.GetCurrentDirectory();
            configuration = new ConfigurationBuilder().AddConfiguration(configuration).AddInMemoryCollection(
                new Dictionary<string, string?> { ["Scraping:RawHtmlDirectory"] = Path.GetFullPath(raw, settingsDirectory) }).Build();
        }
        services.AddInfrastructure(configuration);
        services.AddApplication();
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var scope = provider.CreateAsyncScope();
        if (options.Command == "prepare")
        {
            var report = await scope.ServiceProvider.GetRequiredService<ISeasonCardManifestBuilder>()
                .BuildAsync(options.SeasonEndYear!.Value, token);
            await using var output = new FileStream(options.OutputPath!, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await JsonSerializer.SerializeAsync(output, report.Request, JsonOptions, token);
            return new(0, new { command = "prepare", status = "prepared", manifestPath = options.OutputPath,
                report.GameCount, report.PlayerCount, report.PostseasonStartsOn, report.SourceCount });
        }
        if (options.Command == "inspect")
        {
            var capture = await scope.ServiceProvider.GetRequiredService<ICardInputReader>().ReadAsync(manifest!, token);
            return new(0, new { command = "inspect", status = "inspected", capture = CaptureSummary(capture) });
        }
        if (options.Command == "capture")
        {
            var snapshot = await scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>().CaptureAsync(manifest!, token);
            return new(0, new { command = "capture", status = "captured", snapshot.SnapshotId,
                snapshot.InputHash, capture = CaptureSummary(snapshot.Capture) });
        }

        var result = await scope.ServiceProvider.GetRequiredService<ISeasonCardGenerationService>().GenerateAsync(
            new(options.SnapshotId!.Value, options.Key!, options.ParentRunId, options.Publish, options.ExpectedHeadId), token);
        var succeeded = result.Run.Status == "succeeded" && (!options.Publish || result.PublicationStatus == "published");
        return new(succeeded ? 0 : 3, new
        {
            command = "generate", status = succeeded ? "completed" : "blocked",
            result.SeasonEndYear,
            run = new
            {
                result.Run.RunId, result.Run.Status, result.Run.ReadinessStatus,
                expectedPlayers = result.Run.ExpectedPlayerIds.Count,
                succeededPlayers = result.Run.Items.Count(item => item.Status == "succeeded"),
                failedPlayers = result.Run.Items.Count(item => item.Status == "failed")
            },
            result.CalculatedPlayers, result.ReusedPlayers, result.Quality,
            publication = new { requested = options.Publish, status = result.PublicationStatus,
                result.PublicationId, result.PublicationErrorCode }
        });
    }

    private static object CaptureSummary(CardInputCapture capture)
    {
        var catalogueComplete = capture.SourceCoverage == "complete" && capture.ExpectedGameIds is not null
            && capture.GameIds.Order().SequenceEqual(capture.ExpectedGameIds.Order());
        var universeComplete = capture.ExpectedPlayerIds is not null
            && !string.IsNullOrWhiteSpace(capture.PlayerUniverseVersion)
            && capture.PlayerIds.Order().SequenceEqual(capture.ExpectedPlayerIds.Order());
        var generationEligible = catalogueComplete && universeComplete && capture.IsSeasonClosed && capture.GameIds.Count > 0;
        return new
        {
            capture.Kind, capture.SeasonEndYear, capture.AsOfDateExclusive, capture.SourceCapturedAt,
            selectedPlayerCount = capture.PlayerIds.Count, expectedPlayerCount = capture.ExpectedPlayerIds?.Count,
            actualGameCount = capture.GameIds.Count, expectedGameCount = capture.ExpectedGameIds?.Count,
            observationCount = capture.Rows.Count,
            capture.SourceCoverage, capture.QualityStatus, capture.IsSeasonClosed,
            capture.ReviewPolicy, excludedGameCount = capture.ExcludedGames?.Count ?? 0,
            includedGameCount = capture.GameIds.Count - (capture.ExcludedGames?.Count ?? 0),
            fullPlayerUniverseAttested = universeComplete,
            generationEligible, publicationReady = generationEligible && capture.QualityStatus == "accepted"
        };
    }

    private static async Task<CardInputReadRequest> ReadManifestAsync(string path, TimeProvider clock, CancellationToken token)
    {
        try
        {
            var text = await File.ReadAllTextAsync(path, token);
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new ValidationError("invalid_manifest", "The manifest must be a JSON object.");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (document.RootElement.EnumerateObject().Any(property => !names.Add(property.Name)))
                throw new ValidationError("invalid_manifest", "The manifest contains duplicate fields.");
            var manifest = JsonSerializer.Deserialize<CardInputReadRequest>(text, JsonOptions)
                ?? throw new ValidationError("invalid_manifest", "The manifest must contain an annual capture request.");
            if (manifest.Kind != "annual" || manifest.AsOfDateExclusive.HasValue)
                throw new ValidationError("annual_only", "This CLI accepts annual manifests without a daily cutoff.");
            if (manifest.ReviewPolicy is not ("block" or "exclude_pending_reviews_v1"))
                throw new ValidationError("invalid_review_policy", "Select block or exclude_pending_reviews_v1.");
            if (manifest.SeasonEndYear < 2 || manifest.SeasonEndYear >= NbaSeasonCalendar.SeasonEndYear(clock.GetUtcNow()))
                throw new ValidationError("past_season_required", "Select a completed previous season; the active or a future season is not accepted.");
            if (!PositiveDistinct(manifest.PlayerIds, allowEmpty: false)
                || manifest.ExpectedGameIds is not null && !PositiveDistinct(manifest.ExpectedGameIds, allowEmpty: true)
                || manifest.ExpectedPlayerIds is not null && (!PositiveDistinct(manifest.ExpectedPlayerIds, allowEmpty: false)
                    || manifest.PlayerIds.Except(manifest.ExpectedPlayerIds).Any()))
                throw new ValidationError("invalid_manifest_ids", "Manifest identities must be positive and distinct; the expected player universe must contain selected players.");
            if (manifest.AttestationEvidenceJson is not null)
            {
                using var evidence = JsonDocument.Parse(manifest.AttestationEvidenceJson);
                if (evidence.RootElement.ValueKind != JsonValueKind.Object)
                    throw new ValidationError("invalid_attestation", "Attestation evidence must be a JSON object encoded as a string.");
                ValidateEvidenceFields(evidence.RootElement);
            }
            return manifest;
        }
        catch (JsonException)
        {
            throw new ValidationError("invalid_manifest", "The manifest is not valid for CardInputReadRequest; check field names and JSON value types.");
        }
        catch (IOException)
        {
            throw new ValidationError("manifest_unavailable", "The manifest file cannot be read.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new ValidationError("manifest_unavailable", "The manifest file cannot be read.");
        }
    }

    private static IConfigurationRoot Configure(string? selectedSettings)
    {
        try
        {
            var builder = new ConfigurationBuilder();
            var settings = selectedSettings ?? FindDefaultSettings();
            if (settings is not null) builder.AddJsonFile(settings, optional: false, reloadOnChange: false);
            var configuration = builder.AddEnvironmentVariables().Build();
            var connection = configuration.GetConnectionString("NbaBetMotor");
            if (string.IsNullOrWhiteSpace(connection))
                throw new ValidationError("connection_not_configured", "Configure ConnectionStrings__NbaBetMotor or supply an absolute --settings JSON path.");
            _ = new NpgsqlConnectionStringBuilder(connection);
            return configuration;
        }
        catch (ValidationError) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
        {
            throw new ValidationError("invalid_configuration", "The settings file or database connection configuration is invalid or unavailable.");
        }
    }

    private static string? FindDefaultSettings()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                foreach (var prefix in new[] { string.Empty, "server" })
                {
                    var candidate = Path.Combine(directory.FullName, prefix, "src", "NbaBetMotor.Api", "appsettings.json");
                    if (File.Exists(candidate)) return candidate;
                }
            }
        }
        return null;
    }

    private static Options Parse(string[] args)
    {
        if (args.Length == 0 || (args.Length == 1 && IsHelp(args[0]))
            || (args.Length == 2 && IsHelp(args[1]) && args[0] is "inspect" or "capture" or "generate" or "prepare"))
            return new(Help: true);
        var command = args[0];
        if (command is not "inspect" and not "capture" and not "generate" and not "prepare")
            throw new ValidationError("invalid_arguments", "Use prepare, inspect, capture or generate; run --help for usage.");
        var allowed = command == "prepare" ? new[] { "--season", "--output", "--settings" } : command == "generate"
            ? new[] { "--snapshot", "--key", "--parent-run", "--publish", "--expected-head", "--settings" }
            : new[] { "--manifest", "--settings" };
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var index = 1; index < args.Length; index++)
        {
            var option = args[index];
            if (!allowed.Contains(option) || values.ContainsKey(option))
                throw new ValidationError("invalid_arguments", "An option is unknown, repeated or unsupported for this command.");
            if (option == "--publish") { values.Add(option, null); continue; }
            if (++index >= args.Length || args[index].StartsWith("--", StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(args[index]))
                throw new ValidationError("invalid_arguments", "A required option value is missing.");
            values.Add(option, args[index]);
        }
        string? settings = null;
        if (values.TryGetValue("--settings", out var settingsValue))
        {
            if (!Path.IsPathFullyQualified(settingsValue!) || !File.Exists(settingsValue))
                throw new ValidationError("invalid_settings_path", "--settings requires an existing absolute JSON file path.");
            settings = settingsValue;
        }
        if (command == "prepare")
        {
            if (!values.TryGetValue("--season", out var yearText) || !int.TryParse(yearText, out var year)
                || year < 1947 || year >= NbaSeasonCalendar.SeasonEndYear(TimeProvider.System.GetUtcNow())
                || !values.TryGetValue("--output", out var output) || !Path.IsPathFullyQualified(output!)
                || File.Exists(output) || !Directory.Exists(Path.GetDirectoryName(output)))
                throw new ValidationError("invalid_arguments", "prepare requires a past --season and a new absolute --output path in an existing directory.");
            return new(Command: command, SettingsPath: settings, SeasonEndYear: year, OutputPath: output);
        }
        if (command != "generate")
        {
            if (!values.TryGetValue("--manifest", out var manifest))
                throw new ValidationError("invalid_arguments", "inspect and capture require --manifest.");
            var manifestPath = Path.GetFullPath(manifest!);
            if (!File.Exists(manifestPath))
                throw new ValidationError("manifest_unavailable", "The manifest file cannot be read.");
            return new(Command: command, ManifestPath: manifestPath, SettingsPath: settings);
        }
        if (!values.TryGetValue("--snapshot", out var snapshot) || !values.TryGetValue("--key", out var key)
            || string.IsNullOrWhiteSpace(key))
            throw new ValidationError("invalid_arguments", "generate requires --snapshot and --key.");
        var snapshotId = PositiveId(snapshot);
        var parentId = values.TryGetValue("--parent-run", out var parent) ? PositiveId(parent) : (long?)null;
        var headId = values.TryGetValue("--expected-head", out var head) ? PositiveId(head) : (long?)null;
        var publish = values.ContainsKey("--publish");
        if (headId.HasValue && !publish)
            throw new ValidationError("invalid_arguments", "--expected-head requires --publish.");
        return new(Command: command, SettingsPath: settings, SnapshotId: snapshotId, Key: key,
            ParentRunId: parentId, Publish: publish, ExpectedHeadId: headId);
    }

    private static bool IsHelp(string argument) => argument is "--help" or "-h" or "help";

    private static void ValidateEvidenceFields(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                    throw new ValidationError("invalid_attestation", "Attestation evidence contains duplicate JSON fields.");
                ValidateEvidenceFields(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) ValidateEvidenceFields(item);
    }

    private static bool PositiveDistinct(IReadOnlyList<long>? values, bool allowEmpty) => values is not null
        && (allowEmpty || values.Count > 0) && values.All(value => value > 0) && values.Distinct().Count() == values.Count;

    private static long PositiveId(string? text)
    {
        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            throw new ValidationError("invalid_arguments", "Snapshot, run and publication identities must be positive integers.");
        return id;
    }

    private static int ReportError(int exitCode, string status, string code, string message)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { status, errorCode = code, message }, JsonOptions));
        return exitCode;
    }

    private sealed record Outcome(int ExitCode, object Report);
    private sealed record Options(bool Help = false, string? Command = null, string? ManifestPath = null,
        string? SettingsPath = null, long? SnapshotId = null, string? Key = null, long? ParentRunId = null,
        bool Publish = false, long? ExpectedHeadId = null, int? SeasonEndYear = null, string? OutputPath = null);
    private sealed class ValidationError(string code, string message) : Exception(message)
    { public string Code { get; } = code; }

    private const string HelpText = """
NBA player cards CLI — explicit annual operations

  prepare  --season <past-end-year> --output <new-absolute-json> [--settings <absolute-json>]
  inspect  --manifest <json> [--settings <absolute-json>]
  capture  --manifest <json> [--settings <absolute-json>]
  generate --snapshot <positive-id> --key <idempotency-key>
           [--parent-run <positive-id>] [--publish] [--expected-head <positive-id>]
           [--settings <absolute-json>]

inspect reads canonical inputs with a read-only transaction and reports counts/readiness.
prepare verifies retained schedule/box-score files and writes an exclusion-policy manifest.
capture explicitly stores a frozen input snapshot; it does not generate or publish cards.
generate consumes an existing annual snapshot and resumes/reuses its exact results.
Publication occurs only with --publish. --expected-head supplies the current publication ID
when explicitly publishing a correction; --parent-run starts a retry of a terminal run.

The manifest is CardInputReadRequest JSON for kind=annual, with no daily cutoff.
Use explicit game catalogue, season closure, player universe, quality and optional
attestation evidence fields. Active and future seasons are rejected before database setup.

ConnectionStrings__NbaBetMotor overrides JSON settings. Without --settings, the CLI looks
for src/NbaBetMotor.Api/appsettings.json under the checkout or its server directory.
Output contains metadata and counts; source rows, evidence and connection details are omitted.

Exit codes: 0 success; 2 invalid arguments/manifest/configuration; 3 blocked/incomplete or
requested publication not completed; 1 operation failure; 130 cancellation.
--help, -h and help display this text without configuration or database access.
""";
}
