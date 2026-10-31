using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Application.Seasons;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.Scraping;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Builds an annual manifest from hash-verified retained schedules; it never fetches or changes canonical data.</summary>
public sealed class SeasonCardManifestBuilder(NbaDbContext db, IScheduleHtmlParser scheduleParser,
    IBoxScoreHtmlParser boxParser, ScrapingOptions options, TimeProvider clock) : ISeasonCardManifestBuilder
{
    public const string Version = "annual-source-manifest-v1";
    private static readonly Regex BoxPath = new(@"\A/boxscores/(?<id>[0-9]{9}[A-Z]{3})\.html\z", RegexOptions.CultureInvariant);
    private static readonly Regex HashText = new(@"\A[a-fA-F0-9]{64}\z", RegexOptions.CultureInvariant);
    private static readonly string[] MonthNames = ["january", "february", "march", "april", "may", "june",
        "july", "august", "september", "october", "november", "december"];

    public Task<SeasonCardManifestReport> BuildAsync(int seasonEndYear, CancellationToken cancellationToken = default) =>
        BuildCoreAsync(seasonEndYear, useExistingTransaction: false, cancellationToken);

    public Task<SeasonCardManifestReport> BuildInCurrentTransactionAsync(int seasonEndYear,
        CancellationToken cancellationToken = default) =>
        BuildCoreAsync(seasonEndYear, useExistingTransaction: true, cancellationToken);

    private async Task<SeasonCardManifestReport> BuildCoreAsync(int seasonEndYear, bool useExistingTransaction,
        CancellationToken cancellationToken)
    {
        if (seasonEndYear < 1947 || seasonEndYear >= NbaSeasonCalendar.SeasonEndYear(clock.GetUtcNow()))
            throw new ArgumentException("An annual source manifest requires a previous NBA season.", nameof(seasonEndYear));
        if (!Path.IsPathFullyQualified(options.RawHtmlDirectory))
            throw new SeasonCardSourceNotReadyException("annual_source_root_invalid", "Annual source verification requires an absolute retained HTML root.");
        var rawRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.RawHtmlDirectory)) + Path.DirectorySeparatorChar;
        var existingTransaction = db.Database.CurrentTransaction;
        if (!useExistingTransaction && existingTransaction is not null)
            throw new SeasonCardSourceNotReadyException("annual_source_transaction_invalid", "Annual manifest preparation owns its read-only transaction.");
        if (useExistingTransaction && (existingTransaction is null
            || existingTransaction.GetDbTransaction().IsolationLevel is not IsolationLevel.RepeatableRead and not IsolationLevel.Serializable))
            throw new SeasonCardSourceNotReadyException("annual_source_transaction_invalid", "Transactional annual manifest preparation requires an existing repeatable-read or serializable transaction.");

        await using var ownedTransaction = useExistingTransaction ? null
            : await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        if (ownedTransaction is not null)
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var season = await db.Seasons.AsNoTracking().SingleOrDefaultAsync(row => row.EndYear == seasonEndYear, cancellationToken)
            ?? throw new SeasonCardSourceNotReadyException("annual_source_season_missing", "The requested annual season has no canonical identity.");
        var urlFragment = $"/leagues/NBA_{seasonEndYear}_games";
        var retained = await db.SourceSnapshots.AsNoTracking()
            .Where(row => row.Provider == SourceProviders.BasketballReference && row.HttpStatus == 200
                && row.RawHtmlPath != null && row.Url.Contains(urlFragment))
            .ToArrayAsync(cancellationToken);
        var candidates = retained.Where(row => ScheduleUrl(row.Url, seasonEndYear) is not null)
            .GroupBy(row => new Uri(row.Url).AbsolutePath, StringComparer.Ordinal)
            .Select(group => group.OrderByDescending(row => row.FetchedAt).ThenByDescending(row => row.SnapshotId).First())
            .OrderBy(row => new Uri(row.Url).AbsolutePath, StringComparer.Ordinal).ToArray();
        if (candidates.Length == 0)
            throw new SeasonCardSourceNotReadyException("annual_source_catalogue_missing", "No retained successful season schedule documents are available.");

        var documents = new Dictionary<string, ScheduleDocument>(StringComparer.Ordinal);
        var usedSources = new Dictionary<long, SourceSnapshot>();
        foreach (var source in candidates)
        {
            var url = new Uri(source.Url);
            var html = await ReadVerifiedHtmlAsync(source, rawRoot, cancellationToken);
            var page = scheduleParser.Parse(html, url, checked((short)seasonEndYear));
            documents.Add(url.AbsolutePath, new(source, page));
            usedSources.Add(source.SnapshotId, source);
        }
        var requiredMonthPaths = documents.Values.SelectMany(document => document.Page.MonthUrls)
            .Where(url => ScheduleUrl(url.AbsoluteUri, seasonEndYear) is not null)
            .Select(url => url.AbsolutePath).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (requiredMonthPaths.Length == 0 || requiredMonthPaths.Any(path => !documents.ContainsKey(path)))
            throw new SeasonCardSourceNotReadyException("annual_source_months_missing", "The retained season schedule does not cover its complete linked monthly chain.");
        var postseasonDates = documents.Values.Where(document => document.Page.FirstPostseasonDate.HasValue)
            .Select(document => document.Page.FirstPostseasonDate!.Value).ToArray();
        if (postseasonDates.Length == 0)
            throw new SeasonCardSourceNotReadyException("annual_source_boundary_missing", "The retained source does not establish a postseason boundary.");
        var postseasonStartsOn = postseasonDates.Min();
        if (postseasonStartsOn.Year != seasonEndYear || postseasonStartsOn >= DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime))
            throw new SeasonCardSourceNotReadyException("annual_source_boundary_conflict", "The source postseason boundary does not establish a closed previous season.");

        var rowsByIdentity = new Dictionary<string, ParsedScheduleGame>(StringComparer.Ordinal);
        foreach (var document in documents.Values)
        foreach (var row in document.Page.Games)
        {
            var key = ScrapeScheduleSelection.Key(row);
            if (rowsByIdentity.TryGetValue(key, out var previous) && !SameFixture(previous, row))
                throw new SeasonCardSourceNotReadyException("annual_source_fixture_conflict", "Retained schedule documents disagree about one fixture.");
            rowsByIdentity.TryAdd(key, row);
        }
        // A global boundary is necessary: standalone May/June pages need not repeat postseason headings.
        var sourceGames = rowsByIdentity.Values.Where(row => row.Game.GameDate < postseasonStartsOn
                && row.Game.GameType is GameTypes.RegularSeason or GameTypes.Unknown or GameTypes.NbaCupFinal)
            .OrderBy(row => row.Game.GameDate).ThenBy(row => ScrapeScheduleSelection.Key(row), StringComparer.Ordinal).ToArray();
        if (sourceGames.Length == 0 || sourceGames.Any(row => row.Game.Status != GameStatuses.Final
                || string.IsNullOrWhiteSpace(row.Game.BrefGameId)))
            throw new SeasonCardSourceNotReadyException("annual_source_fixture_pending", "The complete pre-postseason catalogue must contain identifiable final fixtures.");

        var canonical = await db.Games.AsNoTracking().Where(game => game.SeasonId == season.SeasonId)
            .Select(game => new CanonicalGame(game.GameId, game.GameDate, game.BrefGameId, game.SourceUrl,
                game.Status, game.GameType, game.CountsTowardRegularSeason)).ToArrayAsync(cancellationToken);
        var identifiedCanonical = canonical.Select(game => (Game: game, Key: CanonicalIdentity(game)))
            .Where(item => item.Key is not null).ToArray();
        if (identifiedCanonical.GroupBy(item => item.Key, StringComparer.Ordinal).Any(group => group.Count() != 1))
            throw new SeasonCardSourceNotReadyException("annual_source_identity_ambiguous", "Canonical fixtures contain an ambiguous Basketball Reference identity.");
        var canonicalByIdentity = identifiedCanonical.ToDictionary(item => item.Key!, item => item.Game, StringComparer.Ordinal);
        var participants = await (from participant in db.GameTeams.AsNoTracking()
                                  join team in db.TeamSeasons.AsNoTracking() on participant.TeamSeasonId equals team.TeamSeasonId
                                  where participant.SeasonId == season.SeasonId
                                  select new CanonicalParticipant(participant.GameId, participant.Side, team.BrefCode))
            .ToArrayAsync(cancellationToken);
        var participantsByGame = participants.ToLookup(participant => participant.GameId);

        var ambiguousCupGames = sourceGames.Where(row => CupNote(row.Game.Notes)
                || row.Game.GameType == GameTypes.NbaCupFinal
                || canonicalByIdentity.TryGetValue(row.Game.BrefGameId!, out var game) && game.GameType == GameTypes.NbaCupFinal)
            .ToArray();
        var boxUrls = ambiguousCupGames.SelectMany(row => BoxAliases(row.Game.SourceUrl))
            .Concat(ambiguousCupGames.SelectMany(row => canonicalByIdentity.TryGetValue(row.Game.BrefGameId!, out var game)
                ? BoxAliases(game.SourceUrl) : Array.Empty<string>())).Distinct(StringComparer.Ordinal).ToArray();
        SourceSnapshot[] boxSources = boxUrls.Length == 0 ? [] : await db.SourceSnapshots.AsNoTracking()
            .Where(row => row.Provider == SourceProviders.BasketballReference && row.HttpStatus == 200
                && row.RawHtmlPath != null && boxUrls.Contains(row.Url))
            .ToArrayAsync(cancellationToken);
        var boxesByIdentity = boxSources.Where(source => BoxIdentity(source.Url) is not null)
            .GroupBy(source => BoxIdentity(source.Url)!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key,
                group => group.OrderByDescending(source => source.FetchedAt).ThenByDescending(source => source.SnapshotId).First(), StringComparer.Ordinal);
        var ambiguousIdentities = ambiguousCupGames.Select(row => row.Game.BrefGameId!).ToHashSet(StringComparer.Ordinal);
        var boundGames = new List<object>();
        var expectedGameIds = new List<long>();
        var cupFinalExclusions = new List<object>();
        foreach (var row in sourceGames)
        {
            var identity = row.Game.BrefGameId!;
            canonicalByIdentity.TryGetValue(identity, out var game);
            if (ambiguousIdentities.Contains(identity))
            {
                if (!boxesByIdentity.TryGetValue(identity, out var boxSource))
                    throw new SeasonCardSourceNotReadyException("annual_source_cup_document_missing", "An ambiguous NBA Cup fixture lacks a retained classification document.");
                var classification = boxParser.ClassifyGame(await ReadVerifiedHtmlAsync(boxSource, rawRoot, cancellationToken));
                usedSources.TryAdd(boxSource.SnapshotId, boxSource);
                if (classification == GameTypes.NbaCupFinal)
                {
                    if (game is not null && (game.GameType != GameTypes.NbaCupFinal || game.CountsTowardRegularSeason))
                        throw new SeasonCardSourceNotReadyException("annual_source_cup_classification_conflict", "The authoritative Cup final classification conflicts with canonical eligibility.");
                    cupFinalExclusions.Add(new { brefGameId = identity, canonicalGameId = game?.GameId,
                        row.Game.GameDate, classification, sourceSnapshotId = boxSource.SnapshotId, boxSource.BodySha256 });
                    continue;
                }
                if (classification != GameTypes.RegularSeason || row.Game.GameType == GameTypes.NbaCupFinal)
                    throw new SeasonCardSourceNotReadyException("annual_source_cup_classification_conflict", "The authoritative classification does not confirm a regular-season Cup fixture.");
            }
            if (game is null || game.Status != GameStatuses.Final || game.GameType != GameTypes.RegularSeason
                || !game.CountsTowardRegularSeason || game.GameDate != row.Game.GameDate)
                throw new SeasonCardSourceNotReadyException("annual_source_canonical_fixture_missing", "A source regular-season fixture lacks an exactly matching final canonical game.");
            var sides = participantsByGame[game.GameId].ToArray();
            if (sides.Length != 2 || sides.Count(side => side.Side == GameSides.Away && side.BrefCode == row.AwayTeam.BrefCode) != 1
                || sides.Count(side => side.Side == GameSides.Home && side.BrefCode == row.HomeTeam.BrefCode) != 1)
                throw new SeasonCardSourceNotReadyException("annual_source_participants_mismatch", "Source and canonical fixture participants do not match exactly.");
            expectedGameIds.Add(game.GameId);
            boundGames.Add(new { game.GameId, brefGameId = identity, game.GameDate,
                awayBrefCode = row.AwayTeam.BrefCode, homeBrefCode = row.HomeTeam.BrefCode });
        }
        var games = expectedGameIds.Order().ToArray();
        var canonicalEligible = canonical.Where(game => game.GameType == GameTypes.RegularSeason && game.CountsTowardRegularSeason)
            .ToArray();
        if (games.Length == 0 || games.Distinct().Count() != games.Length
            || canonicalEligible.Any(game => game.Status != GameStatuses.Final)
            || !games.SequenceEqual(canonicalEligible.Select(game => game.GameId).Order()))
            throw new SeasonCardSourceNotReadyException("annual_source_catalogue_mismatch", "The independently reconstructed source catalogue and canonical regular-season games differ.");
        var players = await db.GamePlayers.AsNoTracking().Where(player => games.Contains(player.GameId))
            .Select(player => player.PlayerId).Distinct().OrderBy(id => id).ToArrayAsync(cancellationToken);
        if (players.Length == 0)
            throw new SeasonCardSourceNotReadyException("annual_source_roster_missing", "The completed source season has no canonical roster observations.");

        var sources = usedSources.Values.OrderBy(source => source.SnapshotId).Select(source => new
        {
            source.SnapshotId, source.Url, source.BodySha256, source.ParserVersion, source.FetchedAt,
            bodyHashVerified = true, filenameHashVerified = true
        }).ToArray();
        var evidence = CardStorageJson.Write(new
        {
            contractVersion = Version, seasonEndYear,
            reconstruction = "historical_reconstruction",
            cataloguePolicy = "retained-full-linked-month-chain-and-exact-canonical-fixtures-v1",
            postseasonStartsOn, monthlyChainComplete = true, requiredMonthPaths,
            sourceScheduleParser = scheduleParser.GetType().FullName,
            sourceBoxScoreParser = boxParser.GetType().FullName,
            sources, sourceRegularGameBindings = boundGames, cupFinalExclusions,
            expectedGameIds = games,
            expectedPlayerIds = players,
            playerUniversePolicy = "annual-observed-roster-v1",
            rosterIncludes = "all observed participation states, including pending-review games",
            seasonClosureConfirmed = true,
            closureBasis = "previous season; complete retained monthly chain; observed postseason boundary; all source regular games final and exactly bound",
            qualityPolicy = "accepted-nullable-v1",
            qualityAcceptance = "user-approved nullable field coverage; missing values remain explicit and are not completeness claims",
            reviewPolicy = "exclude_pending_reviews_v1",
            reviewAcceptance = "user-authorized whole-game exclusion; exact current exclusions are frozen by the capture reader"
        });
        var catalogueVersion = Version + ":" + CardStorageJson.HashText(evidence);
        var universeVersion = "annual-observed-roster-v1:" + CardStorageJson.Hash(new { seasonEndYear, games, players });
        var request = new CardInputReadRequest("annual", seasonEndYear, null, Array.AsReadOnly(players),
            Array.AsReadOnly(games), SeasonClosureConfirmed: true, SourceCatalogVersion: catalogueVersion,
            QualityAccepted: true, ExpectedPlayerIds: Array.AsReadOnly(players), PlayerUniverseVersion: universeVersion,
            AttestationEvidenceJson: evidence, ReviewPolicy: "exclude_pending_reviews_v1");
        if (ownedTransaction is not null) await ownedTransaction.CommitAsync(cancellationToken);
        return new(request, games.Length, players.Length, postseasonStartsOn, sources.Length, evidence);
    }

    private static Uri? ScheduleUrl(string text, int year)
    {
        if (!SourceUrl(text, out var url)) return null;
        var prefix = $"/leagues/NBA_{year}_games";
        return url.AbsolutePath == prefix + ".html"
            || MonthNames.Any(month => url.AbsolutePath == prefix + "-" + month + ".html") ? url : null;
    }

    private static bool SourceUrl(string? text, out Uri url)
    {
        if (Uri.TryCreate(text, UriKind.Absolute, out var parsed) && parsed.Scheme == Uri.UriSchemeHttps
            && parsed.Port == 443 && parsed.UserInfo.Length == 0 && parsed.Query.Length == 0 && parsed.Fragment.Length == 0
            && (parsed.Host.Equals("www.basketball-reference.com", StringComparison.OrdinalIgnoreCase)
                || parsed.Host.Equals("basketball-reference.com", StringComparison.OrdinalIgnoreCase)))
        {
            url = parsed;
            return true;
        }
        url = null!;
        return false;
    }

    private static string? BoxIdentity(string? text) => SourceUrl(text, out var url) && BoxPath.Match(url.AbsolutePath) is { Success: true } match
        ? match.Groups["id"].Value : null;

    private static string? CanonicalIdentity(CanonicalGame game) => !string.IsNullOrWhiteSpace(game.BrefGameId)
        ? game.BrefGameId : BoxIdentity(game.SourceUrl);

    private static IEnumerable<string> BoxAliases(string? text)
    {
        if (!SourceUrl(text, out var url) || !BoxPath.IsMatch(url.AbsolutePath)) return [];
        return new[] { "https://www.basketball-reference.com" + url.AbsolutePath,
            "https://basketball-reference.com" + url.AbsolutePath };
    }

    private static bool CupNote(string? notes) => notes is not null
        && (notes.Contains("NBA Cup", StringComparison.OrdinalIgnoreCase)
            || notes.Contains("In-Season Tournament", StringComparison.OrdinalIgnoreCase));

    private static bool SameFixture(ParsedScheduleGame left, ParsedScheduleGame right) =>
        left.Game.GameDate == right.Game.GameDate && left.AwayTeam.BrefCode == right.AwayTeam.BrefCode
        && left.HomeTeam.BrefCode == right.HomeTeam.BrefCode && left.AwayScore == right.AwayScore
        && left.HomeScore == right.HomeScore && left.Game.Status == right.Game.Status
        && left.Game.GameType == right.Game.GameType && left.Game.Notes == right.Game.Notes;

    private static async Task<string> ReadVerifiedHtmlAsync(SourceSnapshot source, string rawRoot, CancellationToken token)
    {
        if (source.RawHtmlPath is null || source.BodySha256 is null || !HashText.IsMatch(source.BodySha256))
            throw new SeasonCardSourceNotReadyException("annual_source_body_missing", $"Retained source snapshot {source.SnapshotId.ToString(CultureInfo.InvariantCulture)} lacks a verifiable HTML body.");
        var path = Path.GetFullPath(source.RawHtmlPath);
        if (!path.StartsWith(rawRoot, StringComparison.Ordinal) || !File.Exists(path)
            || !Path.GetExtension(path).Equals(".html", StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileNameWithoutExtension(path).Equals(source.BodySha256, StringComparison.OrdinalIgnoreCase))
            throw new SeasonCardSourceNotReadyException("annual_source_path_invalid", $"Retained source snapshot {source.SnapshotId.ToString(CultureInfo.InvariantCulture)} is outside its verified HTML store.");
        var body = await File.ReadAllBytesAsync(path, token);
        var hash = Convert.ToHexString(SHA256.HashData(body));
        if (!hash.Equals(source.BodySha256, StringComparison.OrdinalIgnoreCase))
            throw new SeasonCardSourceNotReadyException("annual_source_hash_mismatch", $"Retained source snapshot {source.SnapshotId.ToString(CultureInfo.InvariantCulture)} failed its body hash check.");
        return Encoding.UTF8.GetString(body);
    }

    private sealed record ScheduleDocument(SourceSnapshot Source, ParsedSchedulePage Page);
    private sealed record CanonicalGame(long GameId, DateOnly GameDate, string? BrefGameId, string? SourceUrl,
        string Status, string GameType, bool CountsTowardRegularSeason);
    private sealed record CanonicalParticipant(long GameId, string Side, string? BrefCode);
}
