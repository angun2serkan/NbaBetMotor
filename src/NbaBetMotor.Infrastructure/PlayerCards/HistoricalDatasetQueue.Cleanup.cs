using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Generation;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class HistoricalDatasetQueue
{
    private async Task RejectDeletedRequestKeyAsync(string key, CancellationToken token)
    {
        // Pending cleanup jobs and final receipts both fence delayed production requests.
        if (await db.Database.SqlQuery<bool>($"SELECT ml.historical_cleanup_request_deleted({key}) AS \"Value\"")
            .SingleAsync(token))
            throw new DailyCardJobConflictException("Bu üretim isteği temizlemeye ayrılmış veya kalıcı olarak temizlenmiş. Eski isteği yeniden göndermeyin; ilgili temizleme işinin durumunu kontrol edin.");
    }
}
