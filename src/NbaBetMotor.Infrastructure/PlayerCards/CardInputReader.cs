using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Captures canonical roster metadata and review-aware quarter facts without writing source or ML data.</summary>
public sealed class CardInputReader(NbaDbContext db, TimeProvider clock) : ICardInputReader
{
    public async Task<CardInputCapture> ReadAsync(CardInputReadRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var callerAttestationEvidence = Validate(request);
        var playerIds = request.PlayerIds.Order().ToArray();
        var expectedIds = request.ExpectedGameIds?.Distinct().Order().ToArray();
        var expectedPlayerIds = request.ExpectedPlayerIds?.Order().ToArray();
        var identityIds = playerIds.Concat(expectedPlayerIds ?? []).Distinct().Order().ToArray();
        var catalogueVersion = string.IsNullOrWhiteSpace(request.SourceCatalogVersion)
            ? null : request.SourceCatalogVersion.Trim();
        var playerUniverseVersion = string.IsNullOrWhiteSpace(request.PlayerUniverseVersion)
            ? null : request.PlayerUniverseVersion.Trim();

        if (db.Database.CurrentTransaction is { } existing
            && existing.GetDbTransaction().IsolationLevel is not IsolationLevel.RepeatableRead and not IsolationLevel.Serializable)
            throw new InvalidOperationException("Card input capture requires a repeatable-read or serializable transaction.");
        await using var ownedTransaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken) : null;
        if (ownedTransaction is not null)
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var capturedAt = clock.GetUtcNow();

        var knownPlayers = await db.Players.AsNoTracking().Where(player => identityIds.Contains(player.PlayerId))
            .Select(player => player.PlayerId).OrderBy(id => id).ToArrayAsync(cancellationToken);
        if (!knownPlayers.SequenceEqual(identityIds))
            throw new ArgumentException("Every selected and expected player must have a canonical player identity.", nameof(request));
        var seasonIds = await db.Seasons.AsNoTracking().Where(season => season.EndYear == request.SeasonEndYear)
            .Select(season => season.SeasonId).ToArrayAsync(cancellationToken);
        if (seasonIds.Length != 1)
            throw new ArgumentException("The requested season must have one canonical season identity.", nameof(request));
        var seasonId = seasonIds[0];
        var cutoff = request.AsOfDateExclusive;
        var gameRows = await db.Games.AsNoTracking().Where(game => game.SeasonId == seasonId
                && game.Status == GameStatuses.Final && game.GameType == GameTypes.RegularSeason
                && game.CountsTowardRegularSeason && (!cutoff.HasValue || game.GameDate < cutoff.Value))
            .OrderBy(game => game.GameId)
            .Select(game => new GameRead(game.GameId, game.GameDate, game.Status, game.GameType,
                game.CountsTowardRegularSeason, game.UpdatedAt, game.SourceUrl, game.BrefGameId))
            .ToArrayAsync(cancellationToken);
        // Completeness concerns all eligible games, including games without any selected player's roster row.
        var gameIds = gameRows.Select(game => game.GameId).ToArray();
        var gamesById = gameRows.ToDictionary(game => game.GameId);

        if (expectedPlayerIds is not null)
        {
            // Validate the full canonical roster in this capture's repeatable-read view, even for a selected subset.
            var observedPlayerIds = await db.GamePlayers.AsNoTracking()
                .Where(player => gameIds.Contains(player.GameId))
                .Select(player => player.PlayerId).Distinct().OrderBy(id => id)
                .ToArrayAsync(cancellationToken);
            if (observedPlayerIds.Except(expectedPlayerIds).Any())
                throw new ArgumentException("The expected player universe omits canonical roster players from eligible games.", nameof(request));
        }

        var roster = await (from player in db.GamePlayers.AsNoTracking()
                            join team in db.TeamSeasons.AsNoTracking() on player.TeamSeasonId equals team.TeamSeasonId
                            where gameIds.Contains(player.GameId) && playerIds.Contains(player.PlayerId)
                            orderby player.GameId, player.PlayerId
                            select new RosterRead(player.GameId, player.PlayerId, player.TeamSeasonId,
                                team.FranchiseId, player.ParticipationStatus, player.IsStarter))
            .ToArrayAsync(cancellationToken);

        // Read review decisions before numerical projections so exclusion never falls back to approved facts.
        var reviews = await db.DataReviewCases.AsNoTracking().Where(row => gameIds.Contains(row.GameId)
                && (row.IsCurrent || row.Status == "approved"))
            .OrderBy(row => row.GameId).ThenBy(row => row.ReviewId)
            .Select(row => new ReviewRead(row.ReviewId, row.GameId, row.SourceSnapshotId, row.Status,
                row.IsCurrent, row.KeepsApprovedData, row.Version, row.SourceFingerprint,
                row.UpdatedAt, row.ApprovedAt)).ToArrayAsync(cancellationToken);
        var blockedGameIds = reviews.Where(IsBlocked).Select(row => row.GameId).Distinct().Order().ToArray();
        var blockedGameSet = blockedGameIds.ToHashSet();
        long[] excludedGameIds = request.ReviewPolicy == "exclude_pending_reviews_v1"
            ? reviews.Where(row => row.IsCurrent && row.Status != "approved")
                .Select(row => row.GameId).Distinct().Order().ToArray()
            : [];
        var excludedGameSet = excludedGameIds.ToHashSet();
        var includedGameIds = gameIds.Where(id => !excludedGameSet.Contains(id)).ToArray();
        // Retain complete roster evidence for excluded games even when this capture selects only a subset.
        RosterRead[] excludedRosters = excludedGameIds.Length == 0 ? []
            : await (from player in db.GamePlayers.AsNoTracking()
                     join team in db.TeamSeasons.AsNoTracking() on player.TeamSeasonId equals team.TeamSeasonId
                     where excludedGameIds.Contains(player.GameId)
                     orderby player.GameId, player.PlayerId
                     select new RosterRead(player.GameId, player.PlayerId, player.TeamSeasonId,
                         team.FranchiseId, player.ParticipationStatus, player.IsStarter))
                .ToArrayAsync(cancellationToken);
        var excludedRostersByGame = excludedRosters.ToLookup(row => row.GameId);
        var reviewsByGame = reviews.ToLookup(row => row.GameId);
        var gameExclusions = excludedGameIds.Select(gameId => new CardGameExclusion(gameId,
            "pending_data_review",
            Array.AsReadOnly(excludedRostersByGame[gameId].Select(row => row.PlayerId).Distinct().Order().ToArray()),
            Array.AsReadOnly(reviewsByGame[gameId].Where(row => row.IsCurrent && row.Status != "approved")
                .Select(row => new CardExcludedReview(row.ReviewId, row.Version, row.Status,
                    row.KeepsApprovedData, row.SourceFingerprint)).ToArray()))).ToArray();

        var playerPeriods = await db.PlayerPeriodBoxscore.AsNoTracking()
            .Where(row => row.GameId.HasValue && includedGameIds.Contains(row.GameId.Value)
                && row.PlayerId.HasValue && playerIds.Contains(row.PlayerId.Value)
                && row.TeamSeasonId.HasValue && row.ScopeNo >= 1 && row.ScopeNo <= 4)
            .Select(row => new PlayerPeriodRead(row.GameId!.Value, row.PlayerId!.Value,
                row.TeamSeasonId!.Value, row.ScopeNo!.Value, row.HasBasicBoxscore == true,
                row.BasicCoverageState, row.ParticipatedInScope, row.SourceSnapshotId,
                new CardStats
                {
                    SecondsPlayed = row.SecondsPlayed, Fgm = row.Fgm, Fga = row.Fga,
                    Fg3m = row.Fg3m, Fg3a = row.Fg3a, Ftm = row.Ftm, Fta = row.Fta,
                    Orb = row.Orb, Drb = row.Drb, Trb = row.Trb, Ast = row.Ast, Stl = row.Stl,
                    Blk = row.Blk, Tov = row.Tov, Pf = row.Pf, Pts = row.Pts
                }))
            .ToArrayAsync(cancellationToken);
        var teamPeriods = await db.TeamPeriodBoxscore.AsNoTracking()
            .Where(row => row.GameId.HasValue && includedGameIds.Contains(row.GameId.Value)
                && row.TeamSeasonId.HasValue && row.ScopeNo >= 1 && row.ScopeNo <= 4)
            .Select(row => new TeamPeriodRead(row.GameId!.Value, row.TeamSeasonId!.Value,
                row.ScopeNo!.Value, row.HasBasicBoxscore == true, row.BasicCoverageState,
                row.SourceSnapshotId, new CardStats
                {
                    SecondsPlayed = row.SecondsPlayed, Fgm = row.Fgm, Fga = row.Fga,
                    Fg3m = row.Fg3m, Fg3a = row.Fg3a, Ftm = row.Ftm, Fta = row.Fta,
                    Orb = row.Orb, Drb = row.Drb, Trb = row.Trb, Ast = row.Ast, Stl = row.Stl,
                    Blk = row.Blk, Tov = row.Tov, Pf = row.Pf, Pts = row.Pts
                }))
            .ToArrayAsync(cancellationToken);
        var periodsByPlayer = playerPeriods.ToDictionary(row => (row.GameId, row.PlayerId, row.TeamSeasonId, row.ScopeNo));
        var periodsByTeam = teamPeriods.ToDictionary(row => (row.GameId, row.TeamSeasonId, row.ScopeNo));

        var coverage = await db.BoxScoreCoverage.AsNoTracking().Where(row => gameIds.Contains(row.GameId)
                && row.ScopeNo >= 1 && row.ScopeNo <= 4
                && (row.Dataset == BoxScoreDatasets.PlayerBasic || row.Dataset == BoxScoreDatasets.TeamBasic))
            .OrderBy(row => row.GameId).ThenBy(row => row.TeamSeasonId).ThenBy(row => row.ScopeNo).ThenBy(row => row.Dataset)
            .Select(row => new CoverageRead(row.GameId, row.TeamSeasonId, row.ScopeNo, row.Dataset,
                row.State, row.SourceSnapshotId, row.CheckedAt, row.ErrorText)).ToArrayAsync(cancellationToken);
        // Keep the existing review-aware warning query filter; hidden source warnings are not numerical inputs.
        var warnings = await db.BoxScoreWarnings.AsNoTracking().Where(row => gameIds.Contains(row.GameId)
                && row.ScopeNo >= 1 && row.ScopeNo <= 4
                && (row.Dataset == BoxScoreDatasets.TeamBasic
                    || row.Dataset == BoxScoreDatasets.PlayerBasic && row.PlayerId.HasValue && playerIds.Contains(row.PlayerId.Value)))
            .OrderBy(row => row.GameId).ThenBy(row => row.TeamSeasonId).ThenBy(row => row.ScopeNo).ThenBy(row => row.WarningId)
            .Select(row => new WarningRead(row.WarningId, row.GameId, row.TeamSeasonId, row.PlayerId,
                row.ScopeNo, row.Dataset, row.Statistic, row.SourceStatistic, row.RawValue,
                row.Reason, row.SourceSnapshotId)).ToArrayAsync(cancellationToken);
        var sourceIds = playerPeriods.Select(row => row.SourceSnapshotId)
            .Concat(teamPeriods.Select(row => row.SourceSnapshotId))
            .Concat(coverage.Select(row => row.SourceSnapshotId))
            .Concat(reviews.Select(row => (long?)row.SourceSnapshotId))
            .Concat(warnings.Select(row => (long?)row.SourceSnapshotId))
            .Where(id => id.HasValue).Select(id => id!.Value).Distinct().Order().ToArray();
        var sources = await db.SourceSnapshots.AsNoTracking().Where(row => sourceIds.Contains(row.SnapshotId))
            .OrderBy(row => row.SnapshotId).Select(row => new SourceRead(row.SnapshotId, row.Provider,
                row.Url, row.FetchedAt, row.HttpStatus, row.BodySha256, row.ParserVersion))
            .ToArrayAsync(cancellationToken);

        var coverageByGameTeam = coverage.ToLookup(row => (row.GameId, row.TeamSeasonId));
        var warningsByGameTeam = warnings.ToLookup(row => (row.GameId, row.TeamSeasonId));
        var sourcesById = sources.ToDictionary(row => row.SourceSnapshotId);
        var observations = new List<CardCapturedObservation>(roster.Length);
        var missingPlayerPeriods = 0;
        var missingTeamPeriods = 0;
        foreach (var row in roster)
        {
            if (excludedGameSet.Contains(row.GameId)) continue;
            var game = gamesById[row.GameId];
            var gameReviews = reviewsByGame[row.GameId].ToArray();
            var rowCoverage = coverageByGameTeam[(row.GameId, row.TeamSeasonId)].ToArray();
            var rowWarnings = warningsByGameTeam[(row.GameId, row.TeamSeasonId)]
                .Where(warning => !warning.PlayerId.HasValue || warning.PlayerId == row.PlayerId).ToArray();
            var periodInputs = new List<CardPeriodInput>(4);
            var periodEvidence = new List<object>(4);
            var periodSourceIds = new HashSet<long>();
            for (short scope = 1; scope <= 4; scope++)
            {
                periodsByPlayer.TryGetValue((row.GameId, row.PlayerId, row.TeamSeasonId, scope), out var playerPeriod);
                periodsByTeam.TryGetValue((row.GameId, row.TeamSeasonId, scope), out var teamPeriod);
                if (playerPeriod?.SourceSnapshotId is { } playerSourceId) periodSourceIds.Add(playerSourceId);
                if (teamPeriod?.SourceSnapshotId is { } teamSourceId) periodSourceIds.Add(teamSourceId);
                var playerAvailable = playerPeriod is { HasBasicBoxscore: true, CoverageState: BoxScoreCoverageStates.Available };
                var teamAvailable = teamPeriod is { HasBasicBoxscore: true, CoverageState: BoxScoreCoverageStates.Available };
                var issues = new List<CardIssue>();
                if (!playerAvailable)
                {
                    missingPlayerPeriods++;
                    issues.Add(new(playerPeriod is null ? "missing_player_period_view_row" : "player_basic_unavailable",
                        GameId: row.GameId, ScopeNo: scope));
                }
                if (!teamAvailable)
                {
                    missingTeamPeriods++;
                    issues.Add(new(teamPeriod is null ? "missing_team_period_view_row" : "team_basic_unavailable",
                        GameId: row.GameId, ScopeNo: scope));
                }
                if (blockedGameSet.Contains(row.GameId))
                    issues.Add(new("review_hidden", GameId: row.GameId, ScopeNo: scope));
                foreach (var warning in rowWarnings.Where(warning => warning.ScopeNo == scope))
                    issues.Add(new(warning.PlayerId.HasValue ? "source_field_warning" : "team_source_field_warning",
                        warning.Statistic, row.GameId, scope));
                periodInputs.Add(new(scope, playerAvailable, playerAvailable ? playerPeriod!.Participated : null,
                    playerAvailable ? playerPeriod!.Stats : new(), teamAvailable ? teamPeriod!.Stats : null,
                    Array.AsReadOnly(issues.ToArray())));
                periodEvidence.Add(new
                {
                    scopeNo = scope,
                    hasPlayerPeriodViewRow = playerPeriod is not null,
                    playerHasBasicBoxscore = playerPeriod?.HasBasicBoxscore,
                    effectivePlayerCoverage = playerPeriod?.CoverageState,
                    playerSourceSnapshotId = playerPeriod?.SourceSnapshotId,
                    hasTeamPeriodViewRow = teamPeriod is not null,
                    teamHasBasicBoxscore = teamPeriod?.HasBasicBoxscore,
                    effectiveTeamCoverage = teamPeriod?.CoverageState,
                    teamSourceSnapshotId = teamPeriod?.SourceSnapshotId
                });
            }
            var input = new CardGameInput(row.GameId, row.PlayerId, request.SeasonEndYear, game.GameDate,
                row.FranchiseId, row.TeamSeasonId, Participation(row.ParticipationStatus), row.IsStarter,
                Array.AsReadOnly(periodInputs.ToArray()), game.Status == GameStatuses.Final,
                game.CountsTowardRegularSeason, game.GameType);
            var rowSourceIds = rowCoverage.Select(item => item.SourceSnapshotId)
                .Concat(gameReviews.Select(item => (long?)item.SourceSnapshotId))
                .Concat(rowWarnings.Select(item => (long?)item.SourceSnapshotId))
                .Concat(periodSourceIds.Select(id => (long?)id))
                .Where(id => id.HasValue).Select(id => id!.Value).Distinct().Order().ToArray();
            observations.Add(new(input, JsonSerializer.Serialize(new
            {
                contractVersion = "card-input-capture-v1",
                reconstruction = "historical_reconstruction",
                sourceProjection = "review-aware canonical quarter views",
                game,
                roster = row,
                periods = periodEvidence,
                coverage = rowCoverage,
                reviews = gameReviews,
                warnings = rowWarnings,
                sourceSnapshotIds = rowSourceIds,
                sources = rowSourceIds.Where(sourcesById.ContainsKey).Select(id => sourcesById[id]).ToArray()
            })));
        }

        var sourceCoverage = expectedIds is null || catalogueVersion is null ? "unknown"
            : expectedIds.SequenceEqual(gameIds) ? "complete" : "partial";
        var quality = request.ReviewPolicy == "block" && blockedGameIds.Length > 0
            ? "blocked" : request.QualityAccepted ? "accepted" : "unknown";
        var isClosed = request.Kind == "annual" && request.SeasonClosureConfirmed && sourceCoverage == "complete";
        var evidence = JsonSerializer.Serialize(new
        {
            contractVersion = "card-input-capture-v1", request.Kind, request.SeasonEndYear,
            request.AsOfDateExclusive, targetPlayerIds = playerIds,
            expectedPlayerIds, playerUniverseVersion,
            sourceCatalogVersion = catalogueVersion,
            expectedGameIds = expectedIds, actualGameIds = gameIds,
            reviewPolicy = request.ReviewPolicy, includedGameIds, gameExclusions,
            excludedRosters,
            missingExpectedGameIds = expectedIds?.Except(gameIds).ToArray(),
            unexpectedGameIds = expectedIds is null ? null : gameIds.Except(expectedIds).ToArray(),
            sourceCoverage, qualityStatus = quality,
            callerQualityAccepted = request.QualityAccepted,
            seasonClosureConfirmed = request.SeasonClosureConfirmed, isSeasonClosed = isClosed,
            callerAttestationEvidence,
            includedThroughGameDate = gameRows.Where(game => !excludedGameSet.Contains(game.GameId))
                .Select(game => (DateOnly?)game.GameDate).Max(),
            sourceThroughGameDate = gameRows.Length == 0 ? (DateOnly?)null : gameRows.Max(game => game.GameDate),
            qualityCounts = new
            {
                rosterObservations = roster.Length, includedObservations = observations.Count,
                excludedGames = excludedGameIds.Length,
                excludedRosterObservations = roster.Count(row => excludedGameSet.Contains(row.GameId)),
                excludedCanonicalRosterRows = excludedRosters.Length,
                excludedPlayers = excludedRosters.Select(row => row.PlayerId).Distinct().Count(),
                missingPlayerPeriods, missingTeamPeriods,
                blockedReviewGames = blockedGameIds.Length, visibleFieldWarnings = warnings.Length
            },
            blockedGameIds, reviews, coverage, warnings, sources
        });
        var capture = new CardInputCapture(request.Kind, checked((short)request.SeasonEndYear), request.AsOfDateExclusive,
            Array.AsReadOnly(playerIds), Array.AsReadOnly(gameIds), expectedIds is null ? null : Array.AsReadOnly(expectedIds),
            capturedAt, sourceCoverage, quality, isClosed, evidence, Array.AsReadOnly(observations.ToArray()),
            expectedPlayerIds is null ? null : Array.AsReadOnly(expectedPlayerIds), playerUniverseVersion,
            request.ReviewPolicy, Array.AsReadOnly(gameExclusions));
        if (ownedTransaction is not null) await ownedTransaction.CommitAsync(cancellationToken);
        return capture;
    }

    private static bool IsBlocked(ReviewRead review) => review.IsCurrent && review.Status != "approved" && !review.KeepsApprovedData;

    private static CardParticipation Participation(string status) => status switch
    {
        ParticipationStatuses.Played => CardParticipation.Played,
        ParticipationStatuses.Dnp => CardParticipation.DidNotPlay,
        ParticipationStatuses.Dnd => CardParticipation.DidNotDress,
        ParticipationStatuses.Inactive => CardParticipation.Inactive,
        _ => CardParticipation.Unknown
    };

    private static JsonElement? Validate(CardInputReadRequest request)
    {
        if (request.Kind is not "annual" and not "daily")
            throw new ArgumentException("Capture kind must be annual or daily.", nameof(request));
        if (request.ReviewPolicy is not "block" and not "exclude_pending_reviews_v1")
            throw new ArgumentException("Review policy must be block or exclude_pending_reviews_v1.", nameof(request));
        if (request.SeasonEndYear is < 2 or > 9998)
            throw new ArgumentOutOfRangeException(nameof(request.SeasonEndYear));
        if (request.Kind == "annual" && request.AsOfDateExclusive.HasValue)
            throw new ArgumentException("Annual capture cannot have a daily cutoff.", nameof(request));
        if (request.Kind == "daily" && (!request.AsOfDateExclusive.HasValue
            || request.AsOfDateExclusive.Value < new DateOnly(request.SeasonEndYear - 1, 10, 1)
            || request.AsOfDateExclusive.Value > new DateOnly(request.SeasonEndYear, 10, 1)))
            throw new ArgumentException("Daily cutoff must belong to its target season.", nameof(request));
        if (request.PlayerIds is null || request.PlayerIds.Count == 0 || request.PlayerIds.Any(id => id <= 0)
            || request.PlayerIds.Distinct().Count() != request.PlayerIds.Count)
            throw new ArgumentException("Capture requires distinct positive player identities.", nameof(request));
        if (request.ExpectedGameIds?.Any(id => id <= 0) == true)
            throw new ArgumentException("Expected game identities must be positive.", nameof(request));
        if (request.ExpectedPlayerIds is { } universe
            && (universe.Count == 0 || universe.Any(id => id <= 0)
                || universe.Distinct().Count() != universe.Count || request.PlayerIds.Except(universe).Any()))
            throw new ArgumentException("Expected players must be positive, distinct and contain every selected player.", nameof(request));
        if (request.AttestationEvidenceJson is null) return null;
        try
        {
            using var evidence = JsonDocument.Parse(request.AttestationEvidenceJson);
            if (evidence.RootElement.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("Caller attestation evidence must be a JSON object.", nameof(request));
            return evidence.RootElement.Clone();
        }
        catch (JsonException error)
        {
            throw new ArgumentException("Caller attestation evidence must be a valid JSON object.", nameof(request), error);
        }
    }

    private sealed record GameRead(long GameId, DateOnly GameDate, string Status, string GameType,
        bool CountsTowardRegularSeason, DateTimeOffset UpdatedAt, string? SourceUrl, string? BrefGameId);
    private sealed record RosterRead(long GameId, long PlayerId, long TeamSeasonId, long FranchiseId,
        string ParticipationStatus, bool? IsStarter);
    private sealed record PlayerPeriodRead(long GameId, long PlayerId, long TeamSeasonId, short ScopeNo,
        bool HasBasicBoxscore, string? CoverageState, bool? Participated, long? SourceSnapshotId, CardStats Stats);
    private sealed record TeamPeriodRead(long GameId, long TeamSeasonId, short ScopeNo, bool HasBasicBoxscore,
        string? CoverageState, long? SourceSnapshotId, CardStats Stats);
    private sealed record CoverageRead(long GameId, long TeamSeasonId, short ScopeNo, string Dataset,
        string State, long? SourceSnapshotId, DateTimeOffset? CheckedAt, string? ErrorText);
    private sealed record ReviewRead(long ReviewId, long GameId, long SourceSnapshotId, string Status,
        bool IsCurrent, bool KeepsApprovedData, int Version, string SourceFingerprint,
        DateTimeOffset UpdatedAt, DateTimeOffset? ApprovedAt);
    private sealed record WarningRead(long WarningId, long GameId, long TeamSeasonId, long? PlayerId,
        short ScopeNo, string Dataset, string Statistic, string SourceStatistic, string RawValue,
        string Reason, long SourceSnapshotId);
    private sealed record SourceRead(long SourceSnapshotId, string Provider, string Url, DateTimeOffset FetchedAt,
        short? HttpStatus, string? BodySha256, string ParserVersion);
}
