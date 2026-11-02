using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Generation;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class HistoricalDatasetQueue
{
    private async Task RejectDeletedRequestKeyAsync(string key, CancellationToken token)
    {
        // A delayed client must not recreate an explicitly deleted request. Keep only
        // irreversible hashes in the small receipt, rather than the deleted job payload.
        if (await db.Database.SqlQuery<bool>($"SELECT ml.historical_cleanup_request_deleted({key}) AS \"Value\"")
            .SingleAsync(token))
            throw new DailyCardJobConflictException("Bu üretim isteği kalıcı olarak temizlenmiş. Eski isteği yeniden göndermeyin; yeni üretim için açıkça yeni bir istek oluşturun.");
    }
}
