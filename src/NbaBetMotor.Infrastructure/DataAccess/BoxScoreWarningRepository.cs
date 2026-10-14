using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class BoxScoreWarningRepository(PostgresSession session) : PostgresRepository(session), IBoxScoreWarningRepository
{
    public Task<IReadOnlyList<BoxScoreWarning>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default) =>
        ReadAsync(Db.BoxScoreWarnings.Where(x => x.GameId == gameId)
            .OrderBy(x => x.ScopeNo).ThenBy(x => x.TeamSeasonId).ThenBy(x => x.PlayerId).ThenBy(x => x.Statistic), cancellationToken);

    public async Task ReplaceAsync(long gameId, long teamSeasonId, short scopeNo, string dataset,
        IReadOnlyList<BoxScoreWarning> warnings, CancellationToken cancellationToken = default)
    {
        if (Db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Warnings must be saved in the game import transaction.");
        await Db.BoxScoreWarnings.Where(x => x.GameId == gameId && x.TeamSeasonId == teamSeasonId
            && x.ScopeNo == scopeNo && x.Dataset == dataset).ExecuteDeleteAsync(cancellationToken);
        if (warnings.Count == 0) return;
        Db.BoxScoreWarnings.AddRange(warnings.Select(x => new BoxScoreWarning
        {
            GameId = x.GameId, TeamSeasonId = x.TeamSeasonId, PlayerId = x.PlayerId, ScopeNo = x.ScopeNo,
            Dataset = x.Dataset, Statistic = x.Statistic, SourceStatistic = x.SourceStatistic,
            RawValue = x.RawValue, Reason = x.Reason, SourceSnapshotId = x.SourceSnapshotId
        }));
        try { await SaveChangesAsync(cancellationToken); }
        finally { Db.ChangeTracker.Clear(); }
    }
}
