using System.Data;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Application.Seasons;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class HistoricalDatasetQueue
{
    public async Task<long> EnqueueCaptureAsync(RefreshHistoricalSourceRequest request, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateCaptureRequest(request);
        EnsureOwnTransaction();
        for (var attempt = 0; ; attempt++)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
            try
            {
                await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(186872682, 2)", token);
                await RejectDeletedRequestKeyAsync(request.IdempotencyKey, token);
                var existing = await db.HistoricalDatasetJobs.AsNoTracking()
                    .SingleOrDefaultAsync(j => j.IdempotencyKey == request.IdempotencyKey, token);
                if (existing is not null)
                {
                    if (existing.ParentJobId.HasValue || existing.SourceSelectionMode != "capture_expected"
                        || existing.ExpectedSourceHash != request.ExpectedSourceHash || existing.SeasonEndYear != request.SeasonEndYear
                        || existing.ReferencePublicationId != request.ReferencePublicationId
                        || existing.FromDate != request.FromDate || existing.ToDate != request.ToDate)
                        throw new DailyCardJobConflictException("İstek anahtarı başka bir tarihsel kaynak seçimine ait.");
                    await transaction.CommitAsync(token);
                    return existing.JobId;
                }
                await EnsureIdleAsync(token);
                if (!await db.Seasons.AsNoTracking().AnyAsync(s => s.EndYear == request.SeasonEndYear, token))
                    throw new ArgumentException("Seçilen sezon kaynak veritabanında bulunamadı.", nameof(request));
                await ValidateCaptureReferenceAsync(request, token);
                var profile = await cards.EnsureProfileInCurrentTransactionAsync("daily", token);
                if (await db.HistoricalDatasetJobs.AsNoTracking().AnyAsync(j => j.SourceSelectionMode == "capture_expected"
                    && j.ExpectedSourceHash == request.ExpectedSourceHash && j.SeasonEndYear == request.SeasonEndYear
                    && j.ReferencePublicationId == request.ReferencePublicationId && j.ProfileId == profile.ProfileId
                    && j.FromDate == request.FromDate && j.ToDate == request.ToDate, token))
                    throw new DailyCardJobConflictException("Bu kaynak seçiminin kalıcı işi zaten var. Mevcut isteği veya açık yeniden deneme akışını kullanın.");
                HistoricalDatasetInfo? dataset = null;
                var source = await db.HistoricalCardSources.AsNoTracking().SingleOrDefaultAsync(s =>
                    s.SourceHash == request.ExpectedSourceHash && s.Status == "ready", token);
                if (source is not null)
                {
                    if (source.SeasonEndYear != request.SeasonEndYear)
                        throw new DailyCardJobConflictException("Beklenen kaynak hash'i başka bir sezona ait.");
                    dataset = (await datasets.PrepareInCurrentTransactionAsync(source.SourceId, request.ReferencePublicationId,
                        request.FromDate, request.ToDate, token)).Dataset;
                    if (dataset.ProfileId != profile.ProfileId || dataset.Status != "building"
                        || await db.HistoricalDatasetJobs.AsNoTracking().AnyAsync(j => j.DatasetId == dataset.DatasetId, token))
                        throw new DailyCardJobConflictException("Bu kaynak ve kapsam için bir veri seti/iş zaten var. Mevcut işi veya açık yeniden deneme akışını kullanın.");
                }
                var job = new HistoricalDatasetJobRecord
                {
                    SeasonEndYear = checked((short)request.SeasonEndYear), ReferencePublicationId = request.ReferencePublicationId,
                    FromDate = request.FromDate, ToDate = request.ToDate, ProfileId = profile.ProfileId,
                    SourceSelectionMode = "capture_expected", ExpectedSourceHash = request.ExpectedSourceHash,
                    SourceId = dataset?.SourceId, DatasetId = dataset?.DatasetId,
                    IdempotencyKey = request.IdempotencyKey, CreatedAt = clock.GetUtcNow()
                };
                db.HistoricalDatasetJobs.Add(job);
                await db.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
                return job.JobId;
            }
            catch (Exception exception) when (attempt < 2 && Retryable(exception))
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
            finally { db.ChangeTracker.Clear(); }
        }
    }

    private async Task ValidateCaptureReferenceAsync(RefreshHistoricalSourceRequest request, CancellationToken token)
    {
        var row = await (from publication in db.CardPublications.AsNoTracking()
                         join profile in db.CardProfiles.AsNoTracking() on publication.ProfileId equals profile.ProfileId
                         where publication.PublicationId == request.ReferencePublicationId
                         select new { Publication = publication, Profile = profile }).SingleOrDefaultAsync(token);
        if (row is null || row.Publication.Kind != "annual" || row.Publication.Status != "published"
            || row.Publication.PublicationScope != "full" || row.Publication.SeasonEndYear != request.SeasonEndYear - 1
            || row.Profile.Kind != "annual" || !CardCalculationProfile.IsSupportedSeasonVersion(row.Profile.Version)
            || row.Profile.CalculatorVersion != CardCalculationProfile.CalculatorVersion)
            throw new ArgumentException("Önceki sezonun desteklenen tam ve yayımlanmış sabit kartlarını seçin.", nameof(request));
        var players = await (from item in db.CardPublicationItems.AsNoTracking()
                             join card in db.PlayerSeasonCards.AsNoTracking() on item.AnnualCardId equals card.CardId
                             where item.PublicationId == request.ReferencePublicationId
                             select item.PlayerId).OrderBy(id => id).ToArrayAsync(token);
        if (players.Length == 0 || players.Distinct().Count() != players.Length
            || !players.SequenceEqual(row.Publication.ExpectedPlayerIds.Order()))
            throw new ArgumentException("Seçilen önceki sezon yayınının oyuncu kapsamı doğrulanamadı.", nameof(request));
    }

    private void ValidateCaptureRequest(RefreshHistoricalSourceRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 160)
            throw new ArgumentException("En fazla 160 karakterli bir istek anahtarı gereklidir.", nameof(request));
        if (request.SeasonEndYear is < 1947 or > 9998
            || request.SeasonEndYear >= NbaSeasonCalendar.SeasonEndYear(clock.GetUtcNow())
            || request.ReferencePublicationId <= 0)
            throw new ArgumentException("Tamamlanmış geçmiş sezon ve geçerli önceki yayın seçin.", nameof(request));
        if (request.FromDate < new DateOnly(request.SeasonEndYear - 1, 10, 1)
            || request.ToDate > new DateOnly(request.SeasonEndYear, 10, 1) || request.FromDate > request.ToDate)
            throw new ArgumentException("Hedef sezon içinde geçerli tarih aralığı seçin.", nameof(request));
        if (!IsExpectedSourceHash(request.ExpectedSourceHash))
            throw new ArgumentException("Önizlemeden alınan geçerli kaynak hash'i gerekir.", nameof(request));
    }

    private static bool IsExpectedSourceHash(string? value) => value is { Length: 64 }
        && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
