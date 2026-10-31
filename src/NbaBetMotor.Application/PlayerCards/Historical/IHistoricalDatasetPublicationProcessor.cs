namespace NbaBetMotor.Application.PlayerCards.Historical;

/// <summary>Finalizes prepared work under the same shared host lease as historical calculation.</summary>
public interface IHistoricalDatasetPublicationProcessor
{
    Task<long?> ProcessNextAsync(CancellationToken cancellationToken);
}
