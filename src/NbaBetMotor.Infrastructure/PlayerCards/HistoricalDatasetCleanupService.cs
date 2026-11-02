using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed class HistoricalDatasetCleanupService(NbaDbContext db) : IHistoricalDatasetCleanupService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<HistoricalCleanupPreview> PreviewAsync(long jobId, CancellationToken cancellationToken = default)
    {
        if (jobId <= 0) throw new ArgumentOutOfRangeException(nameof(jobId));
        EnsureOwnTransaction();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        try
        {
            var value = await ReadAsync<HistoricalCleanupPreview>("SELECT ml.historical_cleanup_preview(@job)",
                [new("job", jobId)], cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return value;
        }
        catch (PostgresException exception) when (exception.SqlState == "P0002")
        { throw new KeyNotFoundException("Tarihsel çalışma bulunamadı."); }
    }

    public async Task<HistoricalCleanupReceipt> DeleteAsync(long jobId, DeleteHistoricalDatasetRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (jobId <= 0) throw new ArgumentOutOfRangeException(nameof(jobId));
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 160
            || request.ExpectedFingerprint is null || !Regex.IsMatch(request.ExpectedFingerprint, "^[a-f0-9]{64}$")
            || string.IsNullOrWhiteSpace(request.Confirmation) || request.Confirmation.Length > 120)
            throw new ArgumentException("Geçerli istek anahtarı, silme önizlemesi ve onay metni gerekir.");
        EnsureOwnTransaction();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var result = await ReadAsync<HistoricalCleanupReceipt>(
                "SELECT ml.historical_cleanup_delete(@job,@key,@fingerprint,@confirmation)",
                [new("job", jobId), new("key", request.IdempotencyKey), new("fingerprint", request.ExpectedFingerprint),
                    new("confirmation", request.Confirmation)], cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (PostgresException exception) when (exception.SqlState == "P0002")
        { throw new KeyNotFoundException("Tarihsel çalışma bulunamadı."); }
        catch (PostgresException exception) when (exception.SqlState == "22023")
        { throw new ArgumentException("Silme onay metni önizlemeyle eşleşmiyor."); }
        catch (PostgresException exception) when (exception.SqlState is "P0001" or "23514" or "23503" or "23505")
        { throw new HistoricalCleanupConflictException("Silme kapsamı değişti veya bu kayıtlar temizlenemiyor. Önizlemeyi yenileyin; çalışan ve yayımlanmış sonuçlar korunur."); }
    }

    private async Task<T> ReadAsync<T>(string sql, NpgsqlParameter[] parameters, CancellationToken token)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await using var command = new NpgsqlCommand(sql, connection, (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction())
        { CommandTimeout = 300 };
        command.Parameters.AddRange(parameters);
        var json = (string?)await command.ExecuteScalarAsync(token)
            ?? throw new InvalidOperationException("Cleanup returned no result.");
        return JsonSerializer.Deserialize<T>(json, Json) ?? throw new InvalidOperationException("Cleanup response was invalid.");
    }

    private void EnsureOwnTransaction()
    {
        if (db.Database.CurrentTransaction is not null) throw new InvalidOperationException("Cleanup owns its transaction.");
    }
}
