using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Persists frozen inputs and calculator outputs; no background work or implicit publishing.</summary>
public sealed partial class CardPersistenceStore(NbaDbContext db, ICardInputReader reader, TimeProvider clock) : ICardPersistenceStore
{
    public Task<CardProfileInfo> EnsureProfileAsync(string kind, CancellationToken cancellationToken = default) =>
        WriteAsync(async () => ProfileInfo(await ProfileAsync(kind, cancellationToken)), cancellationToken);

    public async Task<CardProfileInfo> EnsureProfileInCurrentTransactionAsync(string kind,
        CancellationToken cancellationToken = default)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Transactional profile preparation requires an existing transaction.");
        return ProfileInfo(await ProfileAsync(kind, cancellationToken));
    }

    private async Task<CardProfileRecord> ProfileAsync(string kind, CancellationToken token)
    {
        ValidateKind(kind);
        var version = kind == "annual" ? CardCalculationProfile.SeasonVersion : CardCalculationProfile.DailyVersion;
        var parameters = CardStorageJson.Write(new
        {
            scopes = new[] { "H1", "H2" }, windows = kind == "daily" ? CardCalculationProfile.WindowLengths : Array.Empty<int>(),
            halfLifeEqualsWindow = kind == "daily", shotPriorAttempts = kind == "daily" ? CardCalculationProfile.ShotPriorAttempts : 0m,
            projector = ScopeProjector.Version, counts = "totals-and-per-game",
            missing = "field-paired-nullable-v1", roster = "observed-window-known-denominator-v1",
            whitelist = new[] { "secondsPlayed", "fgm", "fga", "fg2m", "fg2a", "fg3m", "fg3a", "ftm", "fta",
                "orb", "drb", "trb", "ast", "stl", "blk", "tov", "pf", "pts" }
        });
        if (kind == "daily")
        {
            // The policy belongs to the new daily profile only. Existing annual/v2
            // profile encodings and all frozen source identities remain unchanged.
            using var document = System.Text.Json.JsonDocument.Parse(parameters);
            var versioned = document.RootElement.EnumerateObject()
                .ToDictionary(property => property.Name, property => (object)property.Value.Clone());
            versioned.Add("sameDateRoster", "equivalent-inactive-only-v1");
            versioned.Add("sameDateIdentityOrder", "game-id-serialization-not-chronology-v1");
            versioned.Add("sameDateTeamStints", "unavailable-with-issue-v1");
            parameters = CardStorageJson.Write(versioned);
        }
        var hash = CardStorageJson.Hash(new { kind, version, calculator = CardCalculationProfile.CalculatorVersion,
            numeric = "decimal-mathpow-v1", parameters });
        await LockAsync("card-profile:" + kind, token);
        var existing = await db.CardProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.Kind == kind && p.Version == version, token);
        if (existing is not null)
        {
            if (existing.ProfileHash != hash) throw new InvalidOperationException("Changed parameters require a new profile version.");
            return existing;
        }
        var profile = new CardProfileRecord { Kind = kind, Version = version,
            CalculatorVersion = CardCalculationProfile.CalculatorVersion, NumericContractVersion = "decimal-mathpow-v1",
            ParametersJson = parameters, ProfileHash = hash, CreatedAt = clock.GetUtcNow() };
        db.CardProfiles.Add(profile);
        await db.SaveChangesAsync(token);
        return profile;
    }

    public Task<StoredCardSnapshot> CaptureAsync(CardInputReadRequest request, CancellationToken cancellationToken = default) =>
        WriteAsync(() => CaptureCoreAsync(request, cancellationToken), cancellationToken, IsolationLevel.RepeatableRead);

    public Task<StoredCardSnapshot> CaptureInCurrentTransactionAsync(CardInputReadRequest request,
        CancellationToken cancellationToken = default)
    {
        var transaction = db.Database.CurrentTransaction;
        if (transaction is null
            || transaction.GetDbTransaction().IsolationLevel is not IsolationLevel.RepeatableRead and not IsolationLevel.Serializable)
            throw new InvalidOperationException("Transactional card capture requires an existing repeatable-read or serializable transaction.");
        return CaptureCoreAsync(request, cancellationToken);
    }

    /// <summary>The unchanged raw snapshot identity encoding, shared with read-only source previews.</summary>
    internal static string GetCaptureInputHash(CardInputCapture capture) => EncodeCapture(capture).InputHash;

    private static CaptureEncoding EncodeCapture(CardInputCapture capture)
    {
        var rows = capture.Rows.OrderBy(r => r.Game.PlayerId).ThenBy(r => r.Game.GameDate)
            .ThenBy(r => r.Game.GameId).Select(r => new EncodedCaptureRow(r.Game,
                CardStorageJson.Write(r.Game), CardStorageJson.Canonicalize(r.ProvenanceJson))).ToArray();
        var evidence = CardStorageJson.Canonicalize(capture.EvidenceJson);
        var rowHashes = rows.Select(r => CardStorageJson.Hash(new { input = r.Input, provenance = r.Provenance })).ToArray();
        var hash = CardStorageJson.Hash(new
        {
            capture.Kind, capture.SeasonEndYear, capture.AsOfDateExclusive,
            players = capture.PlayerIds.Order().ToArray(), games = capture.GameIds.Order().ToArray(),
            expectedPlayers = capture.ExpectedPlayerIds?.Order().ToArray(), capture.PlayerUniverseVersion,
            expected = capture.ExpectedGameIds?.Order().ToArray(), capture.SourceCoverage,
            capture.QualityStatus, capture.IsSeasonClosed, capture.ReviewPolicy,
            exclusions = capture.ExcludedGames ?? [], evidence, rows = rowHashes
        });
        return new(rows, evidence, rowHashes, hash);
    }

    private sealed record EncodedCaptureRow(CardGameInput Game, string Input, string Provenance);
    private sealed record CaptureEncoding(EncodedCaptureRow[] Rows, string Evidence, string[] RowHashes, string InputHash);

    private async Task<StoredCardSnapshot> CaptureCoreAsync(CardInputReadRequest request, CancellationToken cancellationToken)
    {
        var capture = await reader.ReadAsync(request, cancellationToken);
        var encoded = EncodeCapture(capture);
        var existing = await db.CardInputSnapshots.AsNoTracking()
            .SingleOrDefaultAsync(s => s.InputHash == encoded.InputHash, cancellationToken);
        if (existing is not null) return await LoadSnapshotAsync(existing.SnapshotId, cancellationToken);
        var snapshot = new CardInputSnapshotRecord
        {
            Kind = capture.Kind, SeasonEndYear = capture.SeasonEndYear, AsOfDateExclusive = capture.AsOfDateExclusive,
            InputHash = encoded.InputHash, PlayerIds = capture.PlayerIds.Order().ToArray(), GameIds = capture.GameIds.Order().ToArray(),
            ExpectedGameIds = capture.ExpectedGameIds?.Order().ToArray(), SourceCapturedAt = capture.SourceCapturedAt,
            ExpectedPlayerIds = capture.ExpectedPlayerIds?.Order().ToArray(), PlayerUniverseVersion = capture.PlayerUniverseVersion,
            SourceCoverage = capture.SourceCoverage, QualityStatus = capture.QualityStatus,
            IsSeasonClosed = capture.IsSeasonClosed, EvidenceJson = encoded.Evidence, Status = "capturing",
            ReviewPolicy = capture.ReviewPolicy, ExcludedGamesJson = CardStorageJson.Write(capture.ExcludedGames ?? [])
        };
        db.CardInputSnapshots.Add(snapshot);
        await db.SaveChangesAsync(cancellationToken);
        for (var i = 0; i < encoded.Rows.Length; i++)
        {
            var row = encoded.Rows[i];
            db.CardInputRows.Add(new CardInputRowRecord
            {
                SnapshotId = snapshot.SnapshotId, PlayerId = row.Game.PlayerId, GameId = row.Game.GameId,
                GameDate = row.Game.GameDate, FranchiseId = row.Game.FranchiseId, TeamSeasonId = row.Game.TeamSeasonId,
                InputJson = row.Input, ProvenanceJson = row.Provenance, RowHash = encoded.RowHashes[i]
            });
        }
        await db.SaveChangesAsync(cancellationToken);
        await db.CardInputSnapshots.AsNoTracking().Where(s => s.SnapshotId == snapshot.SnapshotId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, "ready"), cancellationToken);
        return await LoadSnapshotAsync(snapshot.SnapshotId, cancellationToken);
    }

    public Task<StoredCardSnapshot> LoadSnapshotAsync(long snapshotId, CancellationToken cancellationToken = default) =>
        LoadSnapshotCoreAsync(snapshotId, null, cancellationToken);

    private async Task<StoredCardSnapshot> LoadSnapshotCoreAsync(long snapshotId, long? playerId, CancellationToken cancellationToken)
    {
        var headers = db.CardInputSnapshots.AsNoTracking().Where(x => x.SnapshotId == snapshotId);
        if (playerId.HasValue)
            headers = headers.Select(x => new CardInputSnapshotRecord
            {
                SnapshotId = x.SnapshotId, Kind = x.Kind, SeasonEndYear = x.SeasonEndYear,
                AsOfDateExclusive = x.AsOfDateExclusive, InputHash = x.InputHash, PlayerIds = x.PlayerIds,
                GameIds = x.GameIds, ExpectedGameIds = x.ExpectedGameIds, ExpectedPlayerIds = x.ExpectedPlayerIds,
                PlayerUniverseVersion = x.PlayerUniverseVersion, SourceCapturedAt = x.SourceCapturedAt,
                SourceCoverage = x.SourceCoverage, QualityStatus = x.QualityStatus,
                IsSeasonClosed = x.IsSeasonClosed, Status = x.Status, EvidenceJson = "{}",
                ReviewPolicy = x.ReviewPolicy, ExcludedGamesJson = x.ExcludedGamesJson
            });
        var s = await headers.SingleOrDefaultAsync(cancellationToken)
            ?? throw new KeyNotFoundException("Card input snapshot was not found.");
        if (s.Status != "ready") throw new InvalidOperationException("Only sealed input snapshots can be consumed.");
        var inputs = db.CardInputRows.AsNoTracking().Where(r => r.SnapshotId == snapshotId
                && (!playerId.HasValue || r.PlayerId == playerId.Value));
        if (playerId.HasValue)
            inputs = inputs.Select(r => new CardInputRowRecord
            {
                SnapshotId = r.SnapshotId, PlayerId = r.PlayerId, GameId = r.GameId, GameDate = r.GameDate,
                InputJson = r.InputJson, RowHash = r.RowHash, ProvenanceJson = "{}"
            });
        var rows = await inputs.OrderBy(r => r.PlayerId)
            .ThenBy(r => r.GameDate).ThenBy(r => r.GameId).ToArrayAsync(cancellationToken);
        return new(s.SnapshotId, s.InputHash, new(s.Kind, s.SeasonEndYear, s.AsOfDateExclusive,
            Array.AsReadOnly(s.PlayerIds), Array.AsReadOnly(s.GameIds), s.ExpectedGameIds is null ? null : Array.AsReadOnly(s.ExpectedGameIds),
            s.SourceCapturedAt, s.SourceCoverage, s.QualityStatus, s.IsSeasonClosed, s.EvidenceJson,
            Array.AsReadOnly(rows.Select(r => new CardCapturedObservation(CardStorageJson.Read<CardGameInput>(r.InputJson), r.ProvenanceJson)).ToArray()),
            s.ExpectedPlayerIds is null ? null : Array.AsReadOnly(s.ExpectedPlayerIds), s.PlayerUniverseVersion,
            s.ReviewPolicy, Array.AsReadOnly(CardStorageJson.Read<CardGameExclusion[]>(s.ExcludedGamesJson)
                .Select(exclusion => exclusion with { PlayerIds = Array.AsReadOnly(exclusion.PlayerIds.ToArray()),
                    Reviews = Array.AsReadOnly(exclusion.Reviews.ToArray()) }).ToArray())));
    }

    public async Task<StoredSeasonCard> CalculateSeasonAsync(long snapshotId, long playerId, CancellationToken cancellationToken = default)
    {
        var snapshot = await LoadSnapshotCoreAsync(snapshotId, playerId, cancellationToken);
        ValidateSnapshotPlayer(snapshot, "annual", playerId);
        var value = new SeasonCardCalculator().Calculate(playerId, snapshot.Capture.SeasonEndYear,
            snapshot.Capture.Rows.Select(r => r.Game), snapshot.Capture.IsSeasonClosed);
        var exclusions = snapshot.Capture.ExcludedGames ?? [];
        var playerExclusions = exclusions.Where(game => game.PlayerIds.Contains(playerId)).Select(game => game.GameId).Order().ToArray();
        value = value with
        {
            Status = value.Status == "no_history" && playerExclusions.Length > 0 ? "no_usable_history" : value.Status,
            Coverage = new(snapshot.Capture.ReviewPolicy, snapshot.Capture.GameIds.Count,
                snapshot.Capture.GameIds.Count - exclusions.Count, exclusions.Count, value.Summary.GamesObserved,
                playerExclusions.Length, Array.AsReadOnly(playerExclusions),
                value.Summary.GamesObserved == 0 && playerExclusions.Length > 0 ? "all_observed_games_excluded"
                    : exclusions.Count > 0 ? "review_games_excluded" : "complete"),
            Issues = Array.AsReadOnly(value.Issues.Concat(playerExclusions.Select(id => new CardIssue("pending_review_game_excluded", GameId: id))).ToArray())
        };
        var json = CardStorageJson.Write(value);
        var resultHash = CardStorageJson.HashText(json);
        return await WriteAsync(async () =>
        {
            var profile = await ProfileAsync("annual", cancellationToken);
            await LockAsync($"card-annual:{snapshotId}:{playerId}", cancellationToken);
            var existing = await db.PlayerSeasonCards.AsNoTracking().SingleOrDefaultAsync(c => c.PlayerId == playerId
                && c.SeasonEndYear == snapshot.Capture.SeasonEndYear && c.ProfileId == profile.ProfileId
                && c.InputHash == snapshot.InputHash, cancellationToken);
            if (existing is not null)
            {
                EnsureResultHash(existing.ResultHash, resultHash);
                return Season(existing);
            }
            var record = new PlayerSeasonCardRecord { PlayerId = playerId, SeasonEndYear = snapshot.Capture.SeasonEndYear,
                SnapshotId = snapshotId, ProfileId = profile.ProfileId, InputHash = snapshot.InputHash,
                PayloadJson = json, ResultHash = resultHash, CalculatedAt = clock.GetUtcNow() };
            db.PlayerSeasonCards.Add(record);
            await db.SaveChangesAsync(cancellationToken);
            return Season(record);
        }, cancellationToken);
    }

    public async Task<StoredDailyState> CalculateDailyAsync(long snapshotId, long playerId, long? annualCardId = null,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await LoadSnapshotCoreAsync(snapshotId, playerId, cancellationToken);
        ValidateSnapshotPlayer(snapshot, "daily", playerId);
        var prior = annualCardId.HasValue ? await GetSeasonAsync(annualCardId.Value, cancellationToken) : null;
        var dependency = prior is null ? CardStorageJson.MissingAnnualHash : CardStorageJson.HashText(
            "annual:" + prior.CardId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + prior.ResultHash);
        var value = new DailyStateCalculator().Calculate(playerId, snapshot.Capture.SeasonEndYear,
            snapshot.Capture.AsOfDateExclusive!.Value, snapshot.Capture.Rows.Select(r => r.Game), prior?.Value);
        var exclusions = snapshot.Capture.ExcludedGames ?? [];
        var playerExclusions = exclusions.Where(game => game.PlayerIds.Contains(playerId))
            .Select(game => game.GameId).Order().ToArray();
        value = value with
        {
            Status = value.Status == "empty_current_season" && playerExclusions.Length > 0
                ? "no_usable_history" : value.Status,
            Coverage = new(snapshot.Capture.ReviewPolicy, snapshot.Capture.GameIds.Count,
                snapshot.Capture.GameIds.Count - exclusions.Count, exclusions.Count,
                value.SeasonToDate.GamesObserved, playerExclusions.Length, Array.AsReadOnly(playerExclusions),
                value.SeasonToDate.GamesObserved == 0 && playerExclusions.Length > 0 ? "all_observed_games_excluded"
                    : exclusions.Count > 0 ? "review_games_excluded" : "complete"),
            Issues = Array.AsReadOnly(value.Issues.Concat(playerExclusions.Select(id =>
                new CardIssue("pending_review_game_excluded", GameId: id))).ToArray())
        };
        var json = CardStorageJson.Write(value);
        var resultHash = CardStorageJson.HashText(json);
        return await WriteAsync(async () =>
        {
            var profile = await ProfileAsync("daily", cancellationToken);
            await LockAsync($"card-daily:{snapshotId}:{playerId}:{dependency}", cancellationToken);
            var existing = await db.PlayerDailyStates.AsNoTracking().SingleOrDefaultAsync(c => c.PlayerId == playerId
                && c.SeasonEndYear == snapshot.Capture.SeasonEndYear && c.AsOfDateExclusive == snapshot.Capture.AsOfDateExclusive
                && c.ProfileId == profile.ProfileId && c.InputHash == snapshot.InputHash
                && c.AnnualDependencyHash == dependency, cancellationToken);
            if (existing is not null)
            {
                EnsureResultHash(existing.ResultHash, resultHash);
                return Daily(existing);
            }
            var record = new PlayerDailyStateRecord { PlayerId = playerId, SeasonEndYear = snapshot.Capture.SeasonEndYear,
                AsOfDateExclusive = snapshot.Capture.AsOfDateExclusive.Value, SnapshotId = snapshotId, ProfileId = profile.ProfileId,
                AnnualCardId = annualCardId, AnnualDependencyHash = dependency, InputHash = snapshot.InputHash,
                PayloadJson = json, ResultHash = resultHash, CalculatedAt = clock.GetUtcNow() };
            db.PlayerDailyStates.Add(record);
            await db.SaveChangesAsync(cancellationToken);
            return Daily(record);
        }, cancellationToken);
    }

    public async Task<StoredSeasonCard> GetSeasonAsync(long cardId, CancellationToken cancellationToken = default) =>
        Season(await db.PlayerSeasonCards.AsNoTracking().SingleOrDefaultAsync(c => c.CardId == cardId, cancellationToken)
            ?? throw new KeyNotFoundException("Season card was not found."));
    public async Task<StoredDailyState> GetDailyAsync(long stateId, CancellationToken cancellationToken = default) =>
        Daily(await db.PlayerDailyStates.AsNoTracking().SingleOrDefaultAsync(c => c.StateId == stateId, cancellationToken)
            ?? throw new KeyNotFoundException("Daily card state was not found."));

    private static StoredSeasonCard Season(PlayerSeasonCardRecord r) => new(r.CardId, r.SnapshotId, r.ProfileId,
        r.InputHash, r.ResultHash, r.CalculatedAt, CardStorageJson.Read<SeasonCardResult>(r.PayloadJson));
    private static StoredDailyState Daily(PlayerDailyStateRecord r) => new(r.StateId, r.SnapshotId, r.ProfileId,
        r.AnnualCardId, r.AnnualDependencyHash, r.InputHash, r.ResultHash, r.CalculatedAt, CardStorageJson.Read<DailyStateResult>(r.PayloadJson));
    private static CardProfileInfo ProfileInfo(CardProfileRecord r) => new(r.ProfileId, r.Kind, r.Version, r.ProfileHash);

    private static void ValidateSnapshotPlayer(StoredCardSnapshot snapshot, string kind, long playerId)
    {
        if (snapshot.Capture.Kind != kind || !snapshot.Capture.PlayerIds.Contains(playerId))
            throw new ArgumentException("Player or calculation kind does not match the frozen snapshot.");
    }
    private static void ValidateKind(string kind)
    {
        if (kind is not "annual" and not "daily") throw new ArgumentException("Card kind must be annual or daily.", nameof(kind));
    }
    private static void EnsureResultHash(string existing, string calculated)
    {
        if (existing != calculated) throw new InvalidOperationException("The same frozen input/profile produced a different result; version the calculator.");
    }

    private Task LockAsync(string key, CancellationToken token) => db.Database.ExecuteSqlInterpolatedAsync(
        $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", token);

    private async Task<T> WriteAsync<T>(Func<Task<T>> action, CancellationToken token,
        IsolationLevel isolation = IsolationLevel.ReadCommitted)
    {
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Card storage operations own their transaction; nested writes are not supported.");
        for (var attempt = 0; ; attempt++)
        {
            await using var tx = await db.Database.BeginTransactionAsync(isolation, token);
            try
            {
                var result = await action();
                await tx.CommitAsync(token);
                return result;
            }
            catch (Exception e) when (attempt < 2 && Retryable(e))
            {
                await tx.RollbackAsync(CancellationToken.None);
            }
            catch
            {
                await tx.RollbackAsync(CancellationToken.None);
                throw;
            }
            finally { db.ChangeTracker.Clear(); }
        }
    }

    private static bool Retryable(Exception exception)
    {
        var postgres = exception as PostgresException ?? exception.InnerException as PostgresException;
        return postgres?.SqlState is "23505" or "40001" or "40P01";
    }
}
