using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.PlayerCards;

namespace NbaBetMotor.Infrastructure.Models;

internal sealed partial class SecondHalfMinutesRuns(NbaDbContext db, ISecondHalfMinutesBaselines baselines,
    TimeProvider clock, ILogger<SecondHalfMinutesRuns> logger) : ISecondHalfMinutesRuns, ISecondHalfMinutesRunProcessor
{
    private const string Mode = "historical_reconstruction";
    private const string LabelVersion = "regulation-q3-q4-v1";
    private const string ScoringVersion = "candidate-absolute-error-v1";
    private const string Queued = "queued";
    private const string Running = "running";
    private const string Completed = "completed";
    private const string Cancelled = "cancelled";
    private const string Failed = "failed";
    private const string Pending = "pending";
    private const string Predicted = "predicted";
    private const string Skipped = "skipped";

    public async Task<SecondHalfMinutesRunSummary> CreateAsync(CreateSecondHalfMinutesRunRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        var key = request.IdempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 160 || key.Any(char.IsControl)
            || request.SeasonEndYear is not (2024 or 2025) || request.DatasetId <= 0
            || request.GameId <= 0 || request.FromDate > request.ToDate || !IsHash(request.ExpectedManifestHash))
            throw new ArgumentException("Geçerli geliştirme veya doğrulama sezonu, tarih aralığı, manifest ve istek anahtarı gerekir.", nameof(request));
        if (request.SeasonEndYear == 2025 && (request.DatasetId != SecondHalfMinutesReferenceSeason.Validation.DatasetId
            || request.ExpectedManifestHash != SecondHalfMinutesReferenceSeason.Validation.ManifestHash))
            throw Conflict("historical_manifest_mismatch", "Doğrulama için sabit 2024–25 kart seti gerekir.");
        if (request.Mode != Mode)
            throw Conflict("historical_replay_mode_unavailable", "Pilot koşuları arşivden yeniden kurma modunda çalışır.");
        var settings = SecondHalfMinutesBaselines.Settings(request.B2FirstHalfWeight);
        var requestHash = CardStorageJson.Hash(new
        {
            request.SeasonEndYear, request.DatasetId, request.ExpectedManifestHash, request.FromDate, request.ToDate,
            request.GameId, request.B2FirstHalfWeight, request.Mode
        });

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        // Serializes retries of the same key, including concurrent requests from different API instances.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(186872682, hashtext({key}))", token);
        var existing = await db.SecondHalfMinutesRuns.AsNoTracking().SingleOrDefaultAsync(r => r.IdempotencyKey == key, token);
        if (existing is not null)
        {
            if (existing.RequestHash != requestHash)
                throw Conflict("second_half_run_key_conflict", "Bu istek anahtarı farklı ayarlarla kullanılmış.");
            var summary = await ReadAsync(existing.RunId, token);
            await transaction.CommitAsync(token);
            return summary;
        }

        var pinned = await (from dataset in db.HistoricalPlayerDatasets.AsNoTracking()
            join source in db.HistoricalCardSources.AsNoTracking() on dataset.SourceId equals source.SourceId
            join reference in db.CardPublications.AsNoTracking() on dataset.ReferencePublicationId equals reference.PublicationId
            join profile in db.CardProfiles.AsNoTracking() on dataset.ProfileId equals profile.ProfileId
            where dataset.DatasetId == request.DatasetId && dataset.SeasonEndYear == request.SeasonEndYear
            select new { Dataset = dataset, Source = source, Reference = reference, Profile = profile })
            .SingleOrDefaultAsync(token) ?? throw new KeyNotFoundException("Seçili pilot kart veri seti bulunamadı.");
        if (pinned.Dataset.Status != "published" || pinned.Dataset.ContractVersion != HistoricalExclusionPolicy.FullContract
            || pinned.Source.Status != "ready" || pinned.Source.SealedAt is null
            || pinned.Source.ExclusionPolicy != HistoricalExclusionPolicy.Full || pinned.Source.SeasonEndYear != request.SeasonEndYear
            || pinned.Reference.Status != "published" || pinned.Reference.Kind != "annual" || pinned.Reference.PublicationScope != "full"
            || pinned.Reference.SeasonEndYear != request.SeasonEndYear - 1
            || !CardCalculationProfile.IsSupportedDailyVersion(pinned.Profile.Version))
            throw Conflict("historical_dataset_not_published", "Sabit kaynaklı, tam dışlama kurallarıyla yayımlanmış veri seti gerekir.");
        if (pinned.Dataset.ManifestHash != request.ExpectedManifestHash)
            throw Conflict("historical_manifest_mismatch", "Veri seti beklenen yayın manifestiyle eşleşmiyor.");
        if (request.FromDate < pinned.Dataset.FromDate || request.ToDate > pinned.Dataset.ToDate)
            throw new ArgumentOutOfRangeException(nameof(request), "Tarih aralığı yayımlanmış veri setinin içinde olmalı.");

        var games = await db.HistoricalCardSourceGames.AsNoTracking().Where(g => g.SourceId == pinned.Source.SourceId
                && g.GameDate >= request.FromDate && g.GameDate <= request.ToDate
                && (request.GameId == null || g.GameId == request.GameId))
            .OrderBy(g => g.GameDate).ThenBy(g => g.GameId).Select(g => new { g.GameId, g.GameDate }).ToArrayAsync(token);
        if (games.Length == 0) throw new KeyNotFoundException("Seçilen koşu aralığında maç bulunamadı.");

        var definition = new SecondHalfMinutesRunDefinition(request.SeasonEndYear, request.DatasetId, request.ExpectedManifestHash,
            pinned.Source.SourceId, pinned.Source.SourceHash, pinned.Reference.PublicationId, pinned.Reference.ManifestHash,
            pinned.Profile.Version, Mode, SecondHalfMinutesReplay.InputVersion, LabelVersion, ScoringVersion, settings,
            SecondHalfMinutesBaselines.BaselineIds, request.GameId);
        var now = clock.GetUtcNow();
        var run = new SecondHalfMinutesRunRecord
        {
            RunId = Guid.NewGuid(), IdempotencyKey = key, RequestHash = requestHash, DatasetId = request.DatasetId,
            SeasonEndYear = request.SeasonEndYear, ManifestHash = request.ExpectedManifestHash, Status = Queued,
            SettingsJson = CardStorageJson.Write(definition), FromDate = request.FromDate, ToDate = request.ToDate,
            CreatedAt = now, UpdatedAt = now
        };
        db.SecondHalfMinutesRuns.Add(run);
        db.SecondHalfMinutesRunGames.AddRange(games.Select(g => new SecondHalfMinutesRunGameRecord
        {
            RunId = run.RunId, GameId = g.GameId, GameDate = g.GameDate, Status = Pending, UpdatedAt = now
        }));
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Summary(new(run, games.Length, 0, 0));
    }

    public async Task<SecondHalfMinutesRunPage> ListAsync(int page, int pageSize, CancellationToken token)
    {
        var offset = PageOffset(page, pageSize);
        var query = db.SecondHalfMinutesRuns.AsNoTracking();
        var total = await query.CountAsync(token);
        var rows = await Summaries(query.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.RunId)
            .Skip(offset).Take(pageSize)).ToArrayAsync(token);
        return new(page, pageSize, total, rows.Select(Summary).ToArray());
    }

    public async Task<SecondHalfMinutesRunSummary> ReadAsync(Guid runId, CancellationToken token) =>
        Summary(await Summaries(db.SecondHalfMinutesRuns.AsNoTracking().Where(r => r.RunId == runId)).SingleOrDefaultAsync(token)
            ?? throw RunMissing());

    public async Task<SecondHalfMinutesRunGamePage> ListGamesAsync(Guid runId, int page, int pageSize, CancellationToken token)
    {
        var offset = PageOffset(page, pageSize);
        await RequireRunAsync(runId, token);
        var query = db.SecondHalfMinutesRunGames.AsNoTracking().Where(g => g.RunId == runId);
        var total = await query.CountAsync(token);
        var games = await GameSummaries(query.OrderBy(g => g.GameDate).ThenBy(g => g.GameId).Skip(offset).Take(pageSize))
            .ToArrayAsync(token);
        return new(runId, page, pageSize, total, games);
    }

    public async Task<SecondHalfMinutesRunGameDetail> ReadGameAsync(Guid runId, long gameId, int? scoreRevision, CancellationToken token)
    {
        if (gameId <= 0 || scoreRevision <= 0) throw new ArgumentOutOfRangeException(nameof(gameId));
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", token);
        var query = db.SecondHalfMinutesRunGames.AsNoTracking().Where(g => g.RunId == runId && g.GameId == gameId);
        var game = await GameSummaries(query).SingleOrDefaultAsync(token) ?? throw GameMissing();
        var prediction = await query.Select(g => g.PredictionJson).SingleAsync(token);
        var revision = scoreRevision ?? game.LatestScoreRevision;
        var score = revision.HasValue
            ? await db.SecondHalfMinutesRunScores.AsNoTracking().SingleOrDefaultAsync(s => s.RunId == runId
                && s.GameId == gameId && s.Revision == revision.Value, token)
                ?? throw new KeyNotFoundException("Bu maç için skor sürümü bulunamadı.")
            : null;
        await transaction.CommitAsync(token);
        return new(runId, game, prediction is null ? null : CardStorageJson.Read<SecondHalfMinutesBaselinePrediction>(prediction),
            score is null ? null : new(score.Revision, score.TruthHash, score.CreatedAt,
                CardStorageJson.Read<SecondHalfMinutesBaselineEvaluation>(score.ScoreJson)));
    }

    public async Task<SecondHalfMinutesRunSummary> CancelAsync(Guid runId, CancellationToken token)
    {
        await using (var transaction = await db.Database.BeginTransactionAsync(token))
        {
            var run = await LockRunAsync(runId, token) ?? throw RunMissing();
            if (run.Status is Queued or Running) End(run, Cancelled, clock.GetUtcNow());
            else if (run.Status != Cancelled) throw Conflict("second_half_run_not_cancellable", "Bu koşu artık iptal edilemiyor.");
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }
        return await ReadAsync(runId, token);
    }

    public async Task<SecondHalfMinutesRunSummary> RetryAsync(Guid runId, CancellationToken token)
    {
        await using (var transaction = await db.Database.BeginTransactionAsync(token))
        {
            var run = await LockRunAsync(runId, token) ?? throw RunMissing();
            if (run.Status is Failed or Cancelled)
            {
                EnsureVersions(Definition(run));
                var now = clock.GetUtcNow();
                End(run, Queued, now);
                await db.SecondHalfMinutesRunGames.Where(g => g.RunId == runId && g.Status == Failed)
                    .ExecuteUpdateAsync(set => set.SetProperty(g => g.Status, g => g.PredictionJson == null ? Pending : Predicted)
                        .SetProperty(g => g.ErrorCode, (string?)null).SetProperty(g => g.UpdatedAt, now), token);
            }
            else if (run.Status is not (Queued or Running))
                throw Conflict("second_half_run_not_retryable", "Yeniden deneme yalnız yarıda kesilen koşular için kullanılabilir.");
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }
        return await ReadAsync(runId, token);
    }

    public async Task<SecondHalfMinutesRunGameDetail> RescoreAsync(Guid runId, long gameId, CancellationToken token)
    {
        var run = await ReadAsync(runId, token);
        if (run.Status is Queued or Running) throw RescoreUnavailable();
        EnsureVersions(run.Definition);
        var game = await ReadGameAsync(runId, gameId, null, token);
        if (game.Game.Status != Completed || game.Prediction is null || game.Score is null) throw RescoreUnavailable();
        var evaluation = await baselines.EvaluateAsync(game.Prediction, token);
        var truthHash = TruthHash(evaluation.Actuals);

        await using (var transaction = await db.Database.BeginTransactionAsync(token))
        {
            var locked = await LockRunAsync(runId, token) ?? throw RunMissing();
            if (locked.Status is Queued or Running) throw RescoreUnavailable();
            var latest = await LatestScoreAsync(runId, gameId, token) ?? throw RescoreUnavailable();
            if (latest.TruthHash != truthHash)
            {
                if (latest.Revision != game.Score.Revision)
                    throw Conflict("second_half_score_changed", "Skor bu sırada güncellendi. Yeniden deneyin.");
                var now = clock.GetUtcNow();
                AddScore(runId, gameId, latest.Revision + 1, truthHash, evaluation, now);
                locked.UpdatedAt = now;
                await db.SaveChangesAsync(token);
            }
            await transaction.CommitAsync(token);
        }
        return await ReadGameAsync(runId, gameId, null, token);
    }

    private IQueryable<RunCounts> Summaries(IQueryable<SecondHalfMinutesRunRecord> query) => query.Select(run => new RunCounts(run,
        db.SecondHalfMinutesRunGames.Count(g => g.RunId == run.RunId),
        db.SecondHalfMinutesRunGames.Count(g => g.RunId == run.RunId && (g.Status == Completed || g.Status == Skipped)),
        db.SecondHalfMinutesRunGames.Count(g => g.RunId == run.RunId && g.Status == Skipped)));

    private IQueryable<SecondHalfMinutesRunGameSummary> GameSummaries(IQueryable<SecondHalfMinutesRunGameRecord> query) =>
        query.Select(g => new SecondHalfMinutesRunGameSummary(g.GameId, g.GameDate, g.Status, g.ErrorCode,
            db.SecondHalfMinutesRunScores.Where(s => s.RunId == g.RunId && s.GameId == g.GameId)
                .Max(s => (int?)s.Revision),
            db.SecondHalfMinutesRunScores.Where(s => s.RunId == g.RunId && s.GameId == g.GameId)
                .OrderByDescending(s => s.Revision).Select(s => s.LabelStatus).FirstOrDefault(), g.UpdatedAt));

    private async Task RequireRunAsync(Guid runId, CancellationToken token)
    {
        if (!await db.SecondHalfMinutesRuns.AsNoTracking().AnyAsync(r => r.RunId == runId, token)) throw RunMissing();
    }

    private Task<SecondHalfMinutesRunRecord?> LockRunAsync(Guid runId, CancellationToken token)
    {
        db.ChangeTracker.Clear();
        return db.SecondHalfMinutesRuns.FromSqlInterpolated($"SELECT * FROM ml.second_half_minutes_runs WHERE run_id = {runId} FOR UPDATE")
            .AsTracking().SingleOrDefaultAsync(token);
    }

    private Task<SecondHalfMinutesRunScoreRecord?> LatestScoreAsync(Guid runId, long gameId, CancellationToken token) =>
        db.SecondHalfMinutesRunScores.AsNoTracking().Where(s => s.RunId == runId && s.GameId == gameId)
            .OrderByDescending(s => s.Revision).FirstOrDefaultAsync(token);

    private void AddScore(Guid runId, long gameId, int revision, string truthHash,
        SecondHalfMinutesBaselineEvaluation evaluation, DateTimeOffset now) => db.SecondHalfMinutesRunScores.Add(new()
    {
        RunId = runId, GameId = gameId, Revision = revision, TruthHash = truthHash, LabelStatus = evaluation.Actuals.Status,
        ScoreJson = CardStorageJson.Write(evaluation), CreatedAt = now
    });

    private static string TruthHash(SecondHalfMinutesActuals actuals) => CardStorageJson.Hash(new
    {
        LabelVersion, actuals.Status, actuals.ReasonCodes,
        Teams = actuals.Teams.Select(t => new
        {
            t.TeamSeasonId, t.Side, t.Quarters, t.OutsideCandidatePlayerCount, t.OutsideCandidateSeconds,
            Players = t.Players.Select(p => new { p.PlayerId, p.IsCandidate, p.Q3, p.Q4, p.SecondsPlayed, p.Status })
        })
    });

    private static void EnsureVersions(SecondHalfMinutesRunDefinition definition)
    {
        if (definition.Mode != Mode || definition.InputVersion != SecondHalfMinutesReplay.InputVersion
            || definition.LabelVersion != LabelVersion || definition.ScoringVersion != ScoringVersion
            || definition.BaselineSettings != SecondHalfMinutesBaselines.Settings(definition.BaselineSettings.B2FirstHalfWeight)
            || !definition.BaselineIds.SequenceEqual(SecondHalfMinutesBaselines.BaselineIds))
            throw Conflict("second_half_run_version_unavailable", "Koşunun sabit hesaplama sürümü artık çalıştırılamıyor.");
    }

    private static void End(SecondHalfMinutesRunRecord run, string status, DateTimeOffset now, string? error = null)
    {
        run.Status = status;
        run.UpdatedAt = now;
        run.CompletedAt = status == Queued ? null : now;
        run.ErrorCode = error;
        run.LeaseToken = null;
        run.LeaseExpiresAt = null;
    }

    private static int PageOffset(int page, int pageSize) => page >= 1 && pageSize is >= 1 and <= 100
        && ((long)page - 1) * pageSize <= int.MaxValue ? (page - 1) * pageSize : throw new ArgumentOutOfRangeException(nameof(page));
    private static bool IsHash(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static SecondHalfMinutesRunDefinition Definition(SecondHalfMinutesRunRecord run) =>
        CardStorageJson.Read<SecondHalfMinutesRunDefinition>(run.SettingsJson);
    private static SecondHalfMinutesRunSummary Summary(RunCounts row) => new(row.Run.RunId, row.Run.Status, Definition(row.Run),
        row.Run.FromDate, row.Run.ToDate, row.Total, row.Processed, row.Skipped, row.Run.ErrorCode,
        row.Run.CreatedAt, row.Run.UpdatedAt, row.Run.CompletedAt);
    private static KeyNotFoundException RunMissing() => new("Koşu bulunamadı.");
    private static KeyNotFoundException GameMissing() => new("Maç bu koşuda bulunamadı.");
    private static HistoricalReadConflictException Conflict(string code, string message) => new(code, message);
    private static HistoricalReadConflictException RescoreUnavailable() =>
        Conflict("second_half_rescore_unavailable", "Skor yenileme, sabit tahmini olan tamamlanmış bir maç için kullanılabilir.");
    private sealed record RunCounts(SecondHalfMinutesRunRecord Run, int Total, int Processed, int Skipped);
}
