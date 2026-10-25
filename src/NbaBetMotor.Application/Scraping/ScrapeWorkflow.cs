using System.Data.Common;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Scraping;

/// <summary>Discovers monthly schedules and imports completed regular-season games sequentially.</summary>
public sealed class ScrapeWorkflow(
    IScrapeRunGameRepository tracking,
    IGameCompletionRepository completedGames,
    ISourceDocumentService documents,
    IScheduleHtmlParser scheduleParser,
    IBoxScoreHtmlParser boxParser,
    IScheduleGameService scheduleGames,
    IGameImportService importer,
    ITeamSeasonRepository teams,
    IFranchiseRepository franchises,
    IPlayerRepository players,
    IVenueRepository venues,
    ILogger<ScrapeWorkflow> logger,
    IBrefGameIdentityResolver? gameIdentityResolver = null,
    IGameTeamRepository? gameTeamRepository = null) : IScrapeWorkflow
{
    public async Task<ScrapeRunOutcome> ExecuteAsync(ScrapeRunContext context,
        Action<ScrapeProgress>? reportProgress = null, CancellationToken cancellationToken = default)
    {
        GameImportValidator.ValidateContext(context);
        var imported = 0;
        var skipped = 0;
        var failed = 0;
        var total = 0;
        var errors = new List<string>();
        DateOnly? firstPostseason = null, regularEnd = null;
        var resolvedTeams = new Dictionary<string, TeamSeason>(StringComparer.Ordinal);
        var resolvedPlayers = new Dictionary<string, Player>(StringComparer.Ordinal);
        IReadOnlyList<Franchise>? knownFranchises = null;
        IReadOnlyList<Venue>? knownVenues = null;
        var rows = new Dictionary<string, (ParsedScheduleGame Row, long SnapshotId)>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<Uri>();
        queue.Enqueue(context.ScheduleUrl);
        Report("discovering_schedule", message: "Reading the season schedule.");

        while (queue.TryDequeue(out var url))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!visited.Add(url.AbsoluteUri)) continue;
            if (visited.Count > 16) throw new InvalidDataException("The source contains too many monthly schedule pages.");
            var captured = await documents.FetchAsync(context, url, cancellationToken);
            EnsureSuccessful(captured, "Schedule");
            var page = scheduleParser.Parse(Decode(captured.Body), url, context.SeasonEndYear);
            if (page.FirstPostseasonDate is { } first)
                firstPostseason = firstPostseason is null || first < firstPostseason ? first : firstPostseason;
            if (page.RegularSeasonEndDate is { } end)
                regularEnd = regularEnd is null || end < regularEnd ? end : regularEnd;
            foreach (var month in page.MonthUrls.Where(month => MonthCouldMatch(month, context)))
                if (!visited.Contains(month.AbsoluteUri)) queue.Enqueue(month);
            foreach (var row in page.Games.Where(row => DateMatches(row.Game.GameDate, context)))
            {
                var key = row.Game.BrefGameId ?? $"{row.Game.GameDate:yyyyMMdd}:{row.AwayTeam.BrefCode}:{row.HomeTeam.BrefCode}";
                if (rows.TryGetValue(key, out var previous))
                {
                    if (previous.Row.Game.GameDate != row.Game.GameDate ||
                        previous.Row.AwayTeam.BrefCode != row.AwayTeam.BrefCode ||
                        previous.Row.HomeTeam.BrefCode != row.HomeTeam.BrefCode ||
                        previous.Row.AwayScore != row.AwayScore || previous.Row.HomeScore != row.HomeScore)
                        throw new InvalidDataException("The source contains conflicting rows for the same scheduled game.");
                    continue;
                }
                rows.Add(key, (row, captured.Snapshot.SnapshotId));
            }
            Report("discovering_schedule", message: $"Read {visited.Count} schedule page(s).");
        }

        rows = rows.Where(pair => ScrapeScheduleSelection.Includes(pair.Value.Row, context, firstPostseason, regularEnd))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var complete = (await completedGames.GetBySeasonAsync(context.SeasonId, cancellationToken))
            .ToDictionary(game => game.BrefGameId, StringComparer.Ordinal);
        var registered = rows.Values.Select(value =>
        {
            var item = ScrapeScheduleSelection.Tracked(context.RunId, value.Row);
            if (!context.ForceRefresh && item.BrefGameId is { } id && complete.TryGetValue(id, out var saved) && saved.Matches(value.Row))
            { item.Status = saved.NeedsReview ? ScrapeGameStatuses.NeedsReview : ScrapeGameStatuses.AlreadySaved; item.GameId = saved.GameId; }
            else if (value.Row.Game.Status != GameStatuses.Final || item.SourceUrl is null)
            { item.Status = ScrapeGameStatuses.NotReady; item.ErrorText = "The game is not final or has no box-score URL."; }
            return item;
        }).ToArray();
        await tracking.RegisterAsync(registered, cancellationToken);
        foreach (var item in registered.Where(g => g.Status != ScrapeGameStatuses.Pending))
            await tracking.SetStateAsync(context.RunId, item.GameKey, item.Status, item.GameId,
                error: item.ErrorText, cancellationToken: cancellationToken);
        var missingTargets = (await tracking.GetByRunAsync(context.RunId, cancellationToken))
            .Where(g => !rows.ContainsKey(g.GameKey)).ToArray();
        foreach (var missing in missingTargets)
        {
            var reason = "The requested retry game was not found in the current regular-season schedule.";
            await tracking.SetStateAsync(context.RunId, missing.GameKey, ScrapeGameStatuses.Failed,
                error: reason, cancellationToken: cancellationToken);
            failed++;
            if (errors.Count < 5) errors.Add($"{missing.GameKey}: {reason}");
        }
        total = rows.Count + missingTargets.Length;
        Report("processing_games", message: $"Found {total} game(s) in the requested date range.");
        foreach (var (row, scheduleSnapshotId) in rows.Values.OrderBy(value => value.Row.Game.GameDate)
                     .ThenBy(value => value.Row.Game.BrefGameId, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourceId = row.Game.BrefGameId;
            var gameKey = ScrapeScheduleSelection.Key(row);
            if (!context.ForceRefresh && sourceId is not null && complete.TryGetValue(sourceId, out var stored) && stored.Matches(row))
            {
                skipped++;
                Report("processing_games", sourceId, "The complete game is already stored; no box-score request was sent.");
                continue;
            }
            if (row.Game.GameType is not (GameTypes.RegularSeason or GameTypes.Unknown) ||
                row.Game.Status != GameStatuses.Final || sourceId is null || row.Game.SourceUrl is null)
            {
                skipped++;
                Report("processing_games", sourceId, "Skipped a nonregular or unfinished game.");
                continue;
            }
            var stopSourceRequests = false;
            long? capturedSnapshotId = null;
            long? storedGameId = null;
            try
            {
                await tracking.SetStateAsync(context.RunId, gameKey, ScrapeGameStatuses.Processing, cancellationToken: cancellationToken);
                Report("fetching_boxscore", sourceId, "Reading the box score.");
                var captured = await documents.FetchAsync(context, new Uri(row.Game.SourceUrl), cancellationToken);
                capturedSnapshotId = captured.Snapshot.SnapshotId;
                if (!captured.IsSuccessful)
                {
                    stopSourceRequests = captured.Snapshot.HttpStatus == 403 ||
                        captured.Snapshot.ErrorText?.Contains("blocked", StringComparison.OrdinalIgnoreCase) == true;
                    EnsureSuccessful(captured, "Box score");
                }
                var html = Decode(captured.Body);
                var type = boxParser.ClassifyGame(html);
                if (type != GameTypes.RegularSeason)
                {
                    if (type == GameTypes.Unknown) throw new InvalidDataException("The box score does not establish a regular-season game.");
                    await tracking.SetStateAsync(context.RunId, gameKey, ScrapeGameStatuses.Excluded,
                        snapshotId: capturedSnapshotId, error: $"Excluded {type} game.", cancellationToken: cancellationToken);
                    skipped++;
                    Report("processing_games", sourceId, $"Excluded {type} game.");
                    continue;
                }
                var sourcePlayers = boxParser.GetPlayers(html);
                if (sourcePlayers.Count == 0) throw new InvalidDataException("The box score contains no identifiable players.");
                if (sourcePlayers.Any(player => string.IsNullOrWhiteSpace(player.BrefPlayerId)))
                    throw new InvalidDataException("The box score contains a player without a BRef source identity.");
                var duplicatePlayers = sourcePlayers.GroupBy(player => player.BrefPlayerId!, StringComparer.Ordinal)
                    .Any(group => group.Count() > 1);
                if (duplicatePlayers) throw new InvalidDataException("The box score contains duplicate player identities.");

                // Validate the complete source graph before creating game or dimension records.
                var candidate = CopyGame(row.Game, context.SeasonId, 1);
                candidate.GameType = GameTypes.RegularSeason;
                candidate.CountsTowardRegularSeason = true;
                var temporaryTeams = new Dictionary<string, long>(StringComparer.Ordinal)
                { [row.AwayTeam.BrefCode] = 1, [row.HomeTeam.BrefCode] = 2 };
                var temporaryPlayers = sourcePlayers.Select((player, index) => (BrefPlayerId: player.BrefPlayerId!, Id: (long)index + 1))
                    .ToDictionary(value => value.BrefPlayerId, value => value.Id, StringComparer.Ordinal);
                var preflight = boxParser.Parse(html, new BoxScoreParseContext(candidate,
                    captured.Snapshot.SnapshotId, scheduleSnapshotId, temporaryTeams, temporaryPlayers,
                    row.AwayTeam.BrefCode, row.HomeTeam.BrefCode, row.AwayScore, row.HomeScore));
                GameImportValidator.Validate(context, preflight);

                Report("importing_game", sourceId, "Validating and saving the game.");
                var away = await ResolveTeam(row.AwayTeam);
                var home = await ResolveTeam(row.HomeTeam);
                var playerIds = new Dictionary<string, long>(StringComparer.Ordinal);
                foreach (var player in sourcePlayers)
                {
                    if (!resolvedPlayers.TryGetValue(player.BrefPlayerId!, out var storedPlayer))
                    {
                        if (gameIdentityResolver is not null)
                            await gameIdentityResolver.ResolvePlayerAsync(player, cancellationToken);
                        storedPlayer = await players.UpsertAsync(player, cancellationToken);
                        resolvedPlayers.Add(player.BrefPlayerId!, storedPlayer);
                    }
                    playerIds.Add(player.BrefPlayerId!, storedPlayer.PlayerId);
                }
                var game = CopyGame(preflight.Game, context.SeasonId, 0);
                if (!string.IsNullOrWhiteSpace(row.VenueName))
                {
                    knownVenues ??= await venues.GetAllAsync(cancellationToken);
                    var matches = knownVenues.Where(venue => venue.Name == row.VenueName).ToArray();
                    if (matches.Length > 1) throw new InvalidDataException("The arena name matches multiple existing venue records.");
                    var venue = matches.SingleOrDefault();
                    if (venue is null)
                    {
                        venue = await venues.AddAsync(new Venue { Name = row.VenueName }, cancellationToken);
                        knownVenues = knownVenues.Append(venue).ToArray();
                    }
                    game.VenueId = venue.VenueId;
                }
                async Task<Game?> ResolveAndSave(CancellationToken token)
                {
                    if (gameIdentityResolver is not null)
                    {
                        var matched = await gameIdentityResolver.ResolveAsync(game, away.TeamSeasonId, home.TeamSeasonId, token);
                        if (matched is not null) game.GameId = matched.GameId;
                    }
                    var saved = await scheduleGames.SaveAsync(context, game, token);
                    if (saved is not null && saved.Status != GameStatuses.Final && gameTeamRepository is not null)
                    {
                        foreach (var (teamId, side, score) in new[] { (away.TeamSeasonId, GameSides.Away, row.AwayScore), (home.TeamSeasonId, GameSides.Home, row.HomeScore) })
                            await gameTeamRepository.UpsertAsync(new GameTeam
                            {
                                GameId = saved.GameId, SeasonId = context.SeasonId, TeamSeasonId = teamId,
                                Side = side, ReportedScore = score, ScheduleSnapshotId = scheduleSnapshotId
                            }, token);
                    }
                    return saved;
                }
                var scheduled = (gameIdentityResolver is not null
                    ? await gameIdentityResolver.WithFixtureLockAsync(game, away.TeamSeasonId, home.TeamSeasonId, ResolveAndSave, cancellationToken)
                    : await ResolveAndSave(cancellationToken))
                    ?? throw new InvalidDataException("The validated regular-season game could not be scheduled.");
                // Existing final metadata is changed only by the atomic importer.
                game.GameId = scheduled.GameId;
                storedGameId = scheduled.GameId;
                var identities = new Dictionary<string, long>(StringComparer.Ordinal)
                { [row.AwayTeam.BrefCode] = away.TeamSeasonId, [row.HomeTeam.BrefCode] = home.TeamSeasonId };
                var batch = boxParser.Parse(html, new BoxScoreParseContext(game, captured.Snapshot.SnapshotId,
                    scheduleSnapshotId, identities, playerIds, row.AwayTeam.BrefCode, row.HomeTeam.BrefCode,
                    row.AwayScore, row.HomeScore));
                batch.TrackingRunId = context.RunId;
                batch.TrackingGameKey = gameKey;
                var result = await importer.ImportAsync(context, batch, cancellationToken);
                if (!result.Imported)
                    await tracking.SetStateAsync(context.RunId, gameKey, ScrapeGameStatuses.NotReady,
                        storedGameId, capturedSnapshotId, result.SkipReason, cancellationToken);
                if (result.Imported) imported++; else skipped++;
                Report("processing_games", sourceId, result.Imported ? "Game saved." : result.SkipReason);
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException or InvalidOperationException or DbException)
            {
                failed++;
                var reason = exception is InvalidDataException ? exception.Message
                    : exception is DbException database ? $"Database import failed (SQLSTATE {database.SqlState ?? "unknown"})."
                    : $"Game failed ({exception.GetType().Name}).";
                await tracking.SetStateAsync(context.RunId, gameKey, ScrapeGameStatuses.Failed,
                    storedGameId, capturedSnapshotId, reason, cancellationToken);
                if (errors.Count < 5) errors.Add($"{sourceId}: {reason}");
                logger.LogWarning("Scrape game failed. RunId={RunId}; BrefGameId={BrefGameId}; Reason={Reason}.",
                    context.RunId, sourceId, reason);
                Report("processing_games", sourceId, reason);
                if (stopSourceRequests)
                {
                    Report("source_blocked", sourceId, "The source blocked access; further requests stopped.");
                    break;
                }
            }
        }
        Report("completed", message: failed == 0 ? "Scrape completed." : "Scrape completed with errors.");
        return new ScrapeRunOutcome(imported, skipped, failed, errors.Count == 0 ? null : string.Join("\n", errors));

        void Report(string stage, string? gameId = null, string? message = null) =>
            reportProgress?.Invoke(new ScrapeProgress(stage, total, imported, skipped, failed, gameId, message));

        async Task<TeamSeason> ResolveTeam(ParsedTeam source)
        {
            if (resolvedTeams.TryGetValue(source.BrefCode, out var cached)) return cached;
            var stored = await teams.GetByCodeAsync(context.SeasonId, source.BrefCode, cancellationToken);
            if (stored is null)
            {
                // Reuse the known source code across seasons; names alone are not unique franchise IDs.
                var previous = await teams.GetLatestByCodeAsync(source.BrefCode, cancellationToken);
                Franchise? franchise = null;
                if (previous is null)
                {
                    knownFranchises ??= await franchises.GetAllAsync(cancellationToken);
                    var matches = knownFranchises.Where(value => value.Name == source.Name).ToArray();
                    if (matches.Length > 1) throw new InvalidDataException("The team name matches multiple franchise records.");
                    franchise = matches.SingleOrDefault();
                    if (franchise is null)
                    {
                        franchise = await franchises.AddAsync(new Franchise { Name = source.Name }, cancellationToken);
                        knownFranchises = knownFranchises.Append(franchise).ToArray();
                    }
                }
                stored = await teams.UpsertAsync(new TeamSeason
                {
                    SeasonId = context.SeasonId,
                    FranchiseId = previous?.FranchiseId ?? franchise!.FranchiseId,
                    BrefCode = source.BrefCode,
                    Name = source.Name,
                    SourceUrl = source.SourceUrl
                }, cancellationToken);
            }
            if (stored.Name != source.Name || stored.SourceUrl != source.SourceUrl)
            {
                stored.Name = source.Name;
                stored.SourceUrl = source.SourceUrl;
                stored = await teams.UpsertAsync(stored, cancellationToken);
            }
            resolvedTeams.Add(source.BrefCode, stored);
            return stored;
        }
    }

    private static string Decode(byte[] body) => Encoding.UTF8.GetString(body).TrimStart('\uFEFF');
    private static void EnsureSuccessful(CapturedDocument document, string label)
    {
        if (!document.IsSuccessful)
            throw new InvalidDataException($"{label} request failed (HTTP {document.Snapshot.HttpStatus?.ToString(CultureInfo.InvariantCulture) ?? "unavailable"}).");
    }
    private static bool DateMatches(DateOnly date, ScrapeRunContext context) =>
        (context.FromDate is null || date >= context.FromDate) && (context.ToDate is null || date <= context.ToDate);
    private static bool MonthCouldMatch(Uri url, ScrapeRunContext context)
    {
        var name = Path.GetFileNameWithoutExtension(url.AbsolutePath);
        var separator = name.LastIndexOf('-');
        if (separator < 0) return true;
        var monthName = name[(separator + 1)..];
        if (!DateTime.TryParseExact(monthName, "MMMM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return true;
        if (context.FromDate is null && context.ToDate is null) return true;
        foreach (var year in new[] { context.SeasonEndYear - 1, context.SeasonEndYear })
        {
            var first = new DateOnly(year, parsed.Month, 1);
            var last = first.AddMonths(1).AddDays(-1);
            if ((context.FromDate is null || last >= context.FromDate) &&
                (context.ToDate is null || first <= context.ToDate)) return true;
        }
        return false;
    }
    private static Game CopyGame(Game source, long seasonId, long gameId) => new()
    {
        GameId = gameId,
        SeasonId = seasonId,
        BrefGameId = source.BrefGameId,
        SourceUrl = source.SourceUrl,
        GameDate = source.GameDate,
        ScheduledStartAt = source.ScheduledStartAt,
        SourceStartTimeText = source.SourceStartTimeText,
        SourceStartTimezone = source.SourceStartTimezone,
        Status = GameStatuses.Final,
        GameType = source.GameType,
        CountsTowardRegularSeason = source.CountsTowardRegularSeason,
        NeutralSite = source.NeutralSite,
        VenueId = source.VenueId,
        Attendance = source.Attendance,
        ElapsedSeconds = source.ElapsedSeconds,
        OvertimeCount = source.OvertimeCount,
        Notes = source.Notes
    };
}
