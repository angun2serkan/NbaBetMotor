using System.Data.Common;
using System.Text;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Scraping.Nba;

/// <summary>Captures one explicitly requested NBA page; source imports own identity resolution and reconciliation.</summary>
public sealed class NbaScrapeWorkflow(ISourceDocumentService documents, INbaPageParser parser,
    INbaSourceImportService imports, IScrapeRunGameRepository tracking) : INbaScrapeWorkflow
{
    public async Task<ScrapeRunOutcome> ExecuteAsync(ScrapeRunContext context,
        Action<ScrapeProgress>? reportProgress = null, CancellationToken cancellationToken = default)
    {
        GameImportValidator.ValidateContext(context);
        if (context.Provider != SourceProviders.Nba || context.Mode != ScrapeRunModes.Manual)
            throw new ArgumentException("NBA kaynağı şimdilik yalnız manuel maç bağlantısıyla kullanılabilir.", nameof(context));
        var url = NbaSourceAddress.Parse(context.SourceGameUrl);
        var sourceGameId = NbaSourceAddress.GameId(url);
        if (context.TargetGameKeys is { Length: > 0 } keys && (keys.Length != 1 || keys[0] != sourceGameId))
            throw new ArgumentException("NBA yeniden denemesi aynı kaynak maçını hedeflemelidir.", nameof(context));
        var registered = false;
        long? snapshotId = null;
        try
        {
            Report("fetching_boxscore", 0, 0, 0, "NBA maç sayfası okunuyor.");
            var captured = await documents.FetchAsync(new SourceCaptureContext(context.RunId, context.ParserVersion,
                ScrapeJobTypes.BoxScores, SourceProviders.Nba), url, cancellationToken);
            snapshotId = captured.Snapshot.SnapshotId;
            if (!captured.IsSuccessful)
            {
                var blocked = captured.Snapshot.HttpStatus == 403 || captured.Snapshot.ErrorText?.Contains("paused", StringComparison.OrdinalIgnoreCase) == true;
                var error = blocked
                    ? captured.Snapshot.HttpStatus == 403
                        ? captured.Body.Length > 0
                            ? "NBA kaynağı erişimi engelledi (HTTP 403). Ham yanıt saklandı; sonraki istekler durduruldu."
                            : "NBA kaynağı erişimi engelledi (HTTP 403). Yanıt gövdesi alınamadı; sonraki istekler durduruldu."
                        : "NBA erişimi önceki HTTP 403 nedeniyle duraklatılmış. Bu çalışmada yeni HTTP isteği gönderilmedi."
                    : $"NBA maç sayfası alınamadı ({(captured.Snapshot.HttpStatus is { } status ? $"HTTP {status}" : "ağ/erişim hatası")}). Kaynak yanıtının ayrıntıları snapshot kaydında saklandı.";
                Report(blocked ? "source_blocked" : "completed", 0, 0, 1, error);
                return new ScrapeRunOutcome(0, 0, 1, error);
            }
            string body;
            try { body = new UTF8Encoding(false, true).GetString(captured.Body); }
            catch (DecoderFallbackException exception) { throw new InvalidDataException("NBA sayfası geçerli UTF-8 içermiyor.", exception); }
            var source = parser.Parse(body, new Uri(captured.Snapshot.Url), sourceGameId, context.SeasonEndYear);
            // A source page establishes the true date and teams before any tracking row is created.
            await tracking.RegisterAsync([new ScrapeRunGame
            {
                RunId = context.RunId, GameKey = sourceGameId, BrefGameId = null,
                GameDate = source.GameDate, AwayTeam = TeamName(source.AwayTeam), HomeTeam = TeamName(source.HomeTeam),
                AwayBrefCode = "", HomeBrefCode = "", SourceUrl = captured.Snapshot.Url,
                AwayScore = source.AwayTeam.Score, HomeScore = source.HomeTeam.Score, SourceSnapshotId = snapshotId
            }], cancellationToken);
            registered = true;
            if ((context.FromDate is { } from && source.GameDate < from) || (context.ToDate is { } to && source.GameDate > to))
            {
                const string outside = "NBA maçının tarihi seçilen tarih aralığının dışında.";
                await tracking.SetStateAsync(context.RunId, sourceGameId, ScrapeGameStatuses.NotReady, snapshotId: snapshotId,
                    error: outside, cancellationToken: cancellationToken);
                Report("completed", 0, 1, 0, outside);
                return new ScrapeRunOutcome(0, 1, 0);
            }
            await tracking.SetStateAsync(context.RunId, sourceGameId, ScrapeGameStatuses.Processing,
                snapshotId: snapshotId, cancellationToken: cancellationToken);
            Report("importing_game", 0, 0, 0, "NBA kaynak verisi kaydediliyor; kimlikler ve mevcut veriler karşılaştırılıyor.");
            var saved = await imports.CaptureAsync(source, captured.Snapshot.SnapshotId, context.RunId, cancellationToken);
            var published = saved.Status == "published";
            var matched = saved.Status == "matched";
            if (!published && !matched && saved.Status is not ("pending_identity" or "conflict"))
                throw new InvalidOperationException("NBA kaynak içe aktarımı beklenmeyen bir durumda tamamlandı.");
            await tracking.SetStateAsync(context.RunId, sourceGameId,
                published ? ScrapeGameStatuses.Succeeded : matched ? ScrapeGameStatuses.AlreadySaved : ScrapeGameStatuses.NeedsReview,
                saved.GameId, snapshotId, published || matched ? null : "NBA kaynak verisi kimlik eşleştirmesi veya kaynak uyuşmazlığı incelemesi bekliyor.", cancellationToken);
            var message = published ? "NBA verisi kaydedildi." : matched ? "NBA kaynak verisi mevcut maç verileriyle eşleşti."
                : "NBA kaynak verisi saklandı; eşleştirme veya inceleme bekliyor.";
            Report("completed", published ? 1 : 0, published ? 0 : 1, 0, message);
            return new ScrapeRunOutcome(published ? 1 : 0, published ? 0 : 1, 0);
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException or InvalidOperationException or DbException)
        {
            var error = exception is InvalidDataException ? exception.Message : exception is DbException
                ? "NBA kaynak verisi kaydedilirken veritabanı işlemi tamamlanamadı."
                : "NBA kaynak verisi doğrulanamadı veya işlenemedi.";
            if (registered)
                await tracking.SetStateAsync(context.RunId, sourceGameId, ScrapeGameStatuses.Failed,
                    snapshotId: snapshotId, error: error, cancellationToken: cancellationToken);
            Report("completed", 0, 0, 1, error);
            return new ScrapeRunOutcome(0, 0, 1, error);
        }

        void Report(string stage, int imported, int skipped, int failed, string message) =>
            reportProgress?.Invoke(new ScrapeProgress(stage, 1, imported, skipped, failed, sourceGameId, message));
    }

    private static string TeamName(ParsedNbaTeam team) => string.Join(" ", new[] { team.City, team.Name }.Where(value => value.Length > 0));
}
