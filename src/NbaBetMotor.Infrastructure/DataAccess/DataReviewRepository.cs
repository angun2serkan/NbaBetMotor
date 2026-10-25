using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Reviews;
using NbaBetMotor.Domain.Entities;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class DataReviewRepository : PostgresRepository, IDataReviewRepository
{
    private readonly PostgresSession session;
    public DataReviewRepository(PostgresSession session) : base(session) => this.session = session;
    public Task<DataReviewCase?> GetAsync(long id, CancellationToken ct) => Db.DataReviewCases.SingleOrDefaultAsync(x => x.ReviewId == id, ct);
    public Task<DataReviewCase?> GetCurrentAsync(long gameId, CancellationToken ct) => Db.DataReviewCases.SingleOrDefaultAsync(x => x.GameId == gameId && x.IsCurrent, ct);
    public async Task<(IReadOnlyList<DataReviewCase> Items, int Total)> ListAsync(ReviewFilter filter, CancellationToken ct)
    {
        var query = from review in Db.DataReviewCases
                    join game in Db.Games on review.GameId equals game.GameId
                    join season in Db.Seasons on game.SeasonId equals season.SeasonId
                    where review.IsCurrent
                    select new { Review = review, Game = game, Season = season };
        if (filter.SeasonEndYear is { } year) query = query.Where(x => x.Season.EndYear == year);
        if (filter.FromDate is { } from) query = query.Where(x => x.Game.GameDate >= from);
        if (filter.ToDate is { } to) query = query.Where(x => x.Game.GameDate <= to);
        if (!string.IsNullOrWhiteSpace(filter.Status)) query = query.Where(x => x.Review.Status == filter.Status);
        if (!string.IsNullOrWhiteSpace(filter.Team))
        {
            var pattern = "%" + filter.Team.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(x => Db.GameTeams.Any(gt => gt.GameId == x.Game.GameId
                && Db.TeamSeasons.Any(t => t.TeamSeasonId == gt.TeamSeasonId
                    && (EF.Functions.ILike(t.Name, pattern, "\\") || (t.BrefCode != null && EF.Functions.ILike(t.BrefCode, pattern, "\\"))))));
        }
        var count = await query.CountAsync(ct);
        return (await query.OrderByDescending(x => x.Game.GameDate).ThenByDescending(x => x.Review.ReviewId)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).Select(x => x.Review).ToArrayAsync(ct), count);
    }
    public async Task<IReadOnlyList<DataReviewChange>> HistoryAsync(long gameId, CancellationToken ct) =>
        await Db.DataReviewChanges.Where(x => Db.DataReviewCases.Any(r => r.ReviewId == x.ReviewId && r.GameId == gameId)).OrderByDescending(x => x.ChangeId).ToArrayAsync(ct);
    public async Task LockGameAsync(long gameId, CancellationToken ct)
    {
        await using var command = await session.CreateCommandAsync("SELECT pg_advisory_xact_lock($1);", ct);
        command.Parameters.Add(Parameter(NpgsqlDbType.Bigint, gameId)); await command.ExecuteNonQueryAsync(ct);
    }
    public async Task SaveAsync(DataReviewCase review, CancellationToken ct)
    {
        if (review.ReviewId == 0) Db.DataReviewCases.Add(review); else Db.DataReviewCases.Update(review);
        await SaveChangesAsync(ct); Db.ChangeTracker.Clear();
    }
    public async Task AddChangeAsync(DataReviewChange change, CancellationToken ct)
    { Db.DataReviewChanges.Add(change); await SaveChangesAsync(ct); Db.ChangeTracker.Clear(); }
}
