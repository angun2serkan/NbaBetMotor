using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Each call owns one bounded transaction. Enqueue commits a fence, never the deletion itself.</summary>
public sealed class HistoricalDatasetCleanupService(NbaDbContext db) : IHistoricalDatasetCleanupService, IHistoricalCleanupProcessor
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> States = ["queued", "running", "pause_requested", "paused", "failed", "succeeded", "cancelled"];

    public async Task<HistoricalCleanupPreview> PreviewAsync(long jobId, CancellationToken cancellationToken = default)
    {
        ValidateJob(jobId);
        return Parse<HistoricalCleanupPreview>(await ExecuteAsync("SELECT ml.historical_cleanup_preview(@job)",
            [new("job", jobId)], true, cancellationToken));
    }

    public async Task<HistoricalCleanupSubmission> EnqueueAsync(long jobId, DeleteHistoricalDatasetRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateRequest(jobId, request);
        return Submission(await ExecuteAsync("SELECT ml.historical_cleanup_enqueue(@job,@key,@fingerprint,@confirmation)",
            [new("job", jobId), new("key", request.IdempotencyKey), new("fingerprint", request.ExpectedFingerprint),
                new("confirmation", request.Confirmation)], false, cancellationToken));
    }

    public async Task<HistoricalCleanupJob> GetAsync(Guid cleanupId, CancellationToken token = default)
    {
        ValidateId(cleanupId);
        return Parse<HistoricalCleanupJob>(await ExecuteAsync("SELECT ml.historical_cleanup_get(@id)", [new("id", cleanupId)], true, token));
    }

    public async Task<HistoricalCleanupSubmission> FindByRequestKeyAsync(string key, CancellationToken token = default)
    {
        ValidateKey(key);
        return Submission(await ExecuteAsync("SELECT ml.historical_cleanup_find(@key)", [new("key", key)], true, token));
    }

    public async Task<IReadOnlyList<HistoricalCleanupJob>> ListAsync(int? seasonEndYear = null, long? datasetId = null,
        string? status = null, int limit = 100, CancellationToken token = default)
    {
        if (seasonEndYear is < 1947 or > 9998 || datasetId is <= 0 || limit is < 1 or > 200
            || status is not null && !States.Contains(status)) throw new ArgumentException("Geçersiz temizleme filtresi.");
        return Parse<HistoricalCleanupJob[]>(await ExecuteAsync("SELECT ml.historical_cleanup_list(@season,@dataset,@status,@limit)",
            [Nullable("season", NpgsqlDbType.Integer, seasonEndYear), Nullable("dataset", NpgsqlDbType.Bigint, datasetId),
                Nullable("status", NpgsqlDbType.Text, status), new("limit", limit)], true, token));
    }

    public async Task<HistoricalCleanupJob> ControlAsync(Guid cleanupId, string action, CancellationToken token = default)
    {
        ValidateId(cleanupId);
        if (action is not ("pause" or "resume" or "cancel")) throw new ArgumentException("Geçersiz temizleme eylemi.");
        return Parse<HistoricalCleanupJob>(await ExecuteAsync("SELECT ml.historical_cleanup_control(@id,@action)",
            [new("id", cleanupId), new("action", action)], false, token));
    }

    public async Task<HistoricalCleanupReceipt> DeleteAsync(long jobId, DeleteHistoricalDatasetRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateRequest(jobId, request);
        // Receipt-only compatibility: the database rejects new synchronous deletion requests.
        return Parse<HistoricalCleanupReceipt>(await ExecuteAsync("SELECT ml.historical_cleanup_delete(@job,@key,@fingerprint,@confirmation)",
            [new("job", jobId), new("key", request.IdempotencyKey), new("fingerprint", request.ExpectedFingerprint),
                new("confirmation", request.Confirmation)], false, cancellationToken));
    }

    public async Task<HistoricalCleanupJob?> ClaimAsync(string owner, int leaseSeconds, CancellationToken token = default)
    {
        ValidateOwner(owner, leaseSeconds);
        var value = await ExecuteAsync("SELECT ml.historical_cleanup_claim(@owner,@lease)",
            [new("owner", owner), new("lease", leaseSeconds)], false, token);
        return IsNull(value) ? null : Parse<HistoricalCleanupJob>(value);
    }

    public async Task<HistoricalCleanupJob> ProcessBatchAsync(Guid cleanupId, string owner, long epoch, int batchSize,
        int leaseSeconds, CancellationToken token = default)
    {
        ValidateId(cleanupId);
        ValidateOwner(owner, leaseSeconds);
        if (epoch < 1 || batchSize is < 1 or > 10000) throw new ArgumentException("Geçersiz temizleme partisi.");
        return Parse<HistoricalCleanupJob>(await ExecuteAsync("SELECT ml.historical_cleanup_batch(@id,@owner,@epoch,@size,@lease)",
            [new("id", cleanupId), new("owner", owner), new("epoch", epoch), new("size", batchSize),
                new("lease", leaseSeconds)], false, token));
    }

    public async Task<HistoricalCleanupJob?> FailAsync(Guid cleanupId, string owner, long epoch, string code, string message,
        CancellationToken token = default)
    {
        ValidateId(cleanupId);
        ValidateOwner(owner, 60);
        if (epoch < 1) throw new ArgumentException("Geçersiz temizleme lease bilgisi.");
        var value = await ExecuteAsync("SELECT ml.historical_cleanup_fail(@id,@owner,@epoch,@code,@message)",
            [new("id", cleanupId), new("owner", owner), new("epoch", epoch),
                new("code", code[..Math.Min(code.Length, 80)]), new("message", message[..Math.Min(message.Length, 500)])], false, token);
        return IsNull(value) ? null : Parse<HistoricalCleanupJob>(value);
    }

    private async Task<JsonElement> ExecuteAsync(string sql, NpgsqlParameter[] parameters, bool readOnly, CancellationToken token)
    {
        if (db.Database.CurrentTransaction is not null) throw new InvalidOperationException("Cleanup owns its transaction.");
        await using var transaction = await db.Database.BeginTransactionAsync(
            readOnly ? IsolationLevel.RepeatableRead : IsolationLevel.ReadCommitted, token);
        if (readOnly) await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", token);
        await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '2s'", token);
        await db.Database.ExecuteSqlRawAsync("SET LOCAL statement_timeout = '25s'", token);
        try
        {
            var connection = (NpgsqlConnection)db.Database.GetDbConnection();
            await using var command = new NpgsqlCommand(sql, connection, (NpgsqlTransaction)transaction.GetDbTransaction())
            { CommandTimeout = 30 };
            command.Parameters.AddRange(parameters);
            var raw = await command.ExecuteScalarAsync(token);
            using var document = JsonDocument.Parse(raw is null or DBNull ? "null" : (string)raw);
            var value = document.RootElement.Clone();
            await transaction.CommitAsync(token);
            return value;
        }
        catch (PostgresException exception) when (exception.SqlState == "P0002")
        { throw new KeyNotFoundException("Tarihsel temizleme veya çalışma bulunamadı."); }
        catch (PostgresException exception) when (exception.SqlState == "22023")
        { throw new ArgumentException("Temizleme onayı veya işlem parametreleri geçersiz."); }
        catch (PostgresException exception) when (exception.SqlState is "P0001" or "23514" or "23503" or "23505")
        { throw new HistoricalCleanupConflictException("Temizleme kapsamı veya iş durumu değişti. Güncel durumu kontrol edin; silinmekte olan, çalışan ve yayımlanmış kapsamlar korunur."); }
    }

    private static HistoricalCleanupSubmission Submission(JsonElement value) => IsNull(value)
        ? throw new KeyNotFoundException("Temizleme isteği bulunamadı.")
        : value.TryGetProperty("status", out _) ? new(Parse<HistoricalCleanupJob>(value), null)
        : new(null, Parse<HistoricalCleanupReceipt>(value));
    private static bool IsNull(JsonElement value) => value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;
    private static T Parse<T>(JsonElement value) => IsNull(value) ? throw new KeyNotFoundException("Temizleme işi bulunamadı.")
        : value.Deserialize<T>(Json) ?? throw new InvalidOperationException("Cleanup response was invalid.");
    private static NpgsqlParameter Nullable(string name, NpgsqlDbType type, object? value) => new(name, type) { Value = value ?? DBNull.Value };
    private static void ValidateJob(long id) { if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id)); }
    private static void ValidateId(Guid id) { if (id == Guid.Empty) throw new ArgumentException("Temizleme kimliği gereklidir."); }
    private static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 160) throw new ArgumentException("Geçerli istek anahtarı gerekir.");
    }
    private static void ValidateOwner(string owner, int leaseSeconds)
    {
        if (string.IsNullOrWhiteSpace(owner) || owner.Length > 160 || leaseSeconds is < 10 or > 300)
            throw new ArgumentException("Geçersiz temizleme lease bilgisi.");
    }
    private static void ValidateRequest(long jobId, DeleteHistoricalDatasetRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateJob(jobId);
        ValidateKey(request.IdempotencyKey);
        if (request.ExpectedFingerprint is null || !Regex.IsMatch(request.ExpectedFingerprint, "^[a-f0-9]{64}$")
            || string.IsNullOrWhiteSpace(request.Confirmation) || request.Confirmation.Length > 120)
            throw new ArgumentException("Geçerli silme önizlemesi ve onay metni gerekir.");
    }
}
