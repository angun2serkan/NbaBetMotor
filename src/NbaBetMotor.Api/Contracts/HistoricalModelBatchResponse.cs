using NbaBetMotor.Application.PlayerCards.Historical;

namespace NbaBetMotor.Api.Contracts;

/// <summary>HTTP transport wraps the Application continuation in a bounded URL-safe string.</summary>
public sealed record HistoricalModelBatchResponse(string ReadContractVersion, HistoricalModelDataset Dataset,
    DateOnly FromDate, DateOnly ToDate, IReadOnlyList<HistoricalModelPlayerDay> Items, string? NextCursor);
