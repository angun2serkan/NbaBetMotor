using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using NbaBetMotor.Api.Contracts;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application.PlayerCards.Historical;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/player-cards")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class HistoricalPlayerCardsController(IHistoricalReadQueryService queries,
    IHistoricalCardSourceService source, IHistoricalModelReader model) : ControllerBase
{
    [HttpGet("historical-options")]
    [ProducesResponseType(typeof(HistoricalReadOptions), StatusCodes.Status200OK)]
    public async Task<IActionResult> Options([FromQuery] int? seasonEndYear = null, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25, CancellationToken token = default) =>
        Ok(await queries.GetOptionsAsync(seasonEndYear, page, pageSize, token));

    [HttpGet("historical-jobs/preview")]
    [ProducesResponseType(typeof(HistoricalSourcePreview), StatusCodes.Status200OK)]
    public async Task<IActionResult> Preview([FromQuery, BindRequired] int seasonEndYear,
        [FromQuery, BindRequired] long referencePublicationId, [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null, CancellationToken token = default) =>
        Ok(await source.PreviewAsync(new(seasonEndYear, referencePublicationId, fromDate, toDate), token));

    [HttpGet("historical-datasets")]
    [ProducesResponseType(typeof(HistoricalReadPage<HistoricalDatasetReadInfo>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Datasets([FromQuery] int? seasonEndYear = null, [FromQuery] string? status = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken token = default) =>
        Ok(await queries.GetDatasetsAsync(new(seasonEndYear, status, page, pageSize), token));

    [HttpGet("historical-datasets/{datasetId:long}")]
    [ProducesResponseType(typeof(HistoricalDatasetReadInfo), StatusCodes.Status200OK)]
    public async Task<IActionResult> Dataset(long datasetId, CancellationToken token) =>
        Ok(await queries.GetDatasetAsync(datasetId, token));

    [HttpGet("historical-jobs")]
    [ProducesResponseType(typeof(HistoricalReadPage<HistoricalJobReadInfo>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Jobs([FromQuery] int? seasonEndYear = null, [FromQuery] long? datasetId = null,
        [FromQuery] string? status = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        CancellationToken token = default) =>
        Ok(await queries.GetJobsAsync(new(seasonEndYear, datasetId, status, page, pageSize), token));

    [HttpGet("historical-jobs/{jobId:long}")]
    [ProducesResponseType(typeof(HistoricalJobReadInfo), StatusCodes.Status200OK)]
    public async Task<IActionResult> Job(long jobId, CancellationToken token) => Ok(await queries.GetJobAsync(jobId, token));

    [HttpGet("historical-datasets/{datasetId:long}/days")]
    [ProducesResponseType(typeof(HistoricalDatasetDaysReadPage), StatusCodes.Status200OK)]
    public async Task<IActionResult> Days(long datasetId, [FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        CancellationToken token = default) => Ok(await queries.GetDaysAsync(datasetId, page, pageSize, token));

    [HttpGet("historical-datasets/{datasetId:long}/days/{asOfDateExclusive}")]
    [ProducesResponseType(typeof(HistoricalDatasetDayReadInfo), StatusCodes.Status200OK)]
    public async Task<IActionResult> Day(long datasetId, DateOnly asOfDateExclusive, CancellationToken token) =>
        Ok(await queries.GetDayAsync(datasetId, asOfDateExclusive, token));

    [HttpGet("historical-datasets/{datasetId:long}/days/{asOfDateExclusive}/players")]
    [ProducesResponseType(typeof(HistoricalDayPlayersReadPage), StatusCodes.Status200OK)]
    public async Task<IActionResult> Players(long datasetId, DateOnly asOfDateExclusive, [FromQuery] long? playerId = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken token = default) =>
        Ok(await queries.GetPlayersAsync(datasetId, asOfDateExclusive, playerId, page, pageSize, token));

    [HttpGet("historical-datasets/{datasetId:long}/days/{asOfDateExclusive}/players/{playerId:long}")]
    [ProducesResponseType(typeof(HistoricalPlayerDayReadDetail), StatusCodes.Status200OK)]
    public async Task<IActionResult> Player(long datasetId, DateOnly asOfDateExclusive, long playerId,
        [FromQuery] string? expectedManifestHash = null, CancellationToken token = default)
    {
        if (playerId <= 0) throw new ArgumentOutOfRangeException(nameof(playerId));
        var batch = await ReadPublishedAsync(new(datasetId, asOfDateExclusive, asOfDateExclusive, [playerId], 1,
            ExpectedManifestHash: expectedManifestHash), token);
        var value = batch.Items.SingleOrDefault() ?? throw new KeyNotFoundException("Oyuncunun seçili gündeki kaydı bulunamadı.");
        return Ok(new HistoricalPlayerDayReadDetail(batch.ReadContractVersion, batch.Dataset, value));
    }

    [HttpGet("historical-datasets/{datasetId:long}/model-batch")]
    [ProducesResponseType(typeof(HistoricalModelBatchResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ModelBatch(long datasetId, [FromQuery, BindRequired] DateOnly fromDate,
        [FromQuery, BindRequired] DateOnly toDate, [FromQuery] long[]? playerIds = null,
        [FromQuery] int batchSize = HistoricalModelReadContract.DefaultBatchSize, [FromQuery] string? cursor = null,
        [FromQuery] string? expectedManifestHash = null, CancellationToken token = default)
    {
        // MVC can bind an omitted top-level collection as empty; omission means all players in this contract.
        if (playerIds is { Length: 0 } && !Request.Query.Keys.Any(key =>
                key.Equals("playerIds", StringComparison.OrdinalIgnoreCase) || key.StartsWith("playerIds[", StringComparison.OrdinalIgnoreCase)
                || key.Equals("playerIds.index", StringComparison.OrdinalIgnoreCase)))
            playerIds = null;
        var batch = await ReadPublishedAsync(new(datasetId, fromDate, toDate, playerIds, batchSize,
            HistoricalModelCursorCodec.Decode(cursor), expectedManifestHash), token);
        return Ok(new HistoricalModelBatchResponse(batch.ReadContractVersion, batch.Dataset, batch.FromDate, batch.ToDate,
            batch.Items, HistoricalModelCursorCodec.Encode(batch.NextCursor)));
    }

    private async Task<HistoricalModelBatch> ReadPublishedAsync(HistoricalModelReadRequest request, CancellationToken token)
    {
        if (request.ExpectedManifestHash is { } hash && (hash.Length != 64
            || hash.Any(c => !(c is >= '0' and <= '9' or >= 'a' and <= 'f'))))
            throw new ArgumentException("Geçersiz manifest hash'i.", nameof(request));
        var dataset = await queries.GetDatasetAsync(request.DatasetId, token);
        if (dataset.Status == "deleting")
            throw new HistoricalReadConflictException("historical_dataset_deleting", "Bu veri seti temizleniyor; kısmi model verisi okunamaz.");
        if (dataset.Status != "published" || dataset.PublicationJobId is null || dataset.ManifestHash is null)
            throw new HistoricalReadConflictException("historical_dataset_not_published", "Sayısal ayrıntı için tamamlanmış ve yayımlanmış bir veri seti seçin.");
        if (request.ExpectedManifestHash is not null && request.ExpectedManifestHash != dataset.ManifestHash)
            throw new HistoricalReadConflictException("historical_manifest_mismatch", "Seçilen veri seti beklenen yayın manifest'iyle eşleşmiyor.");
        return await model.ReadAsync(request, token);
    }
}
