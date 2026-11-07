using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class HistoricalReadQueryService
{
    // Member-initialized query shapes let EF push filters/order/limits into SQL before constructing public records.
    private sealed class DatasetRow
    {
        public HistoricalPlayerDatasetRecord Dataset { get; init; } = null!;
        public HistoricalCardSourceRecord Source { get; init; } = null!;
        public CardPublicationRecord Reference { get; init; } = null!;
        public CardProfileRecord Profile { get; init; } = null!;
        public int ReadyDays { get; init; }
        public long ReadyPlayers { get; init; }
        public long? PublicationJobId { get; init; }
    }

    private IQueryable<DatasetRow> DatasetRows() =>
        from dataset in db.HistoricalPlayerDatasets.AsNoTracking()
        join source in db.HistoricalCardSources.AsNoTracking() on dataset.SourceId equals source.SourceId
        join reference in db.CardPublications.AsNoTracking() on dataset.ReferencePublicationId equals reference.PublicationId
        join profile in db.CardProfiles.AsNoTracking() on dataset.ProfileId equals profile.ProfileId
        select new DatasetRow
        {
            Dataset = dataset, Source = source, Reference = reference, Profile = profile,
            ReadyDays = dataset.Status == "deleting" ? 0 : db.HistoricalDatasetDays.Count(day => day.DatasetId == dataset.DatasetId && day.Status == "ready"),
            ReadyPlayers = dataset.Status == "deleting" ? 0 : db.HistoricalDatasetDays.Where(day => day.DatasetId == dataset.DatasetId && day.Status == "ready")
                .Sum(day => (long?)day.ExpectedPlayerCount) ?? 0L,
            PublicationJobId = db.HistoricalDatasetJobs.Where(job => job.DatasetId == dataset.DatasetId && job.Status == "succeeded"
                && job.SourceId == dataset.SourceId && job.ReferencePublicationId == dataset.ReferencePublicationId
                && job.ProfileId == dataset.ProfileId && job.SeasonEndYear == dataset.SeasonEndYear
                && job.FromDate == dataset.FromDate && job.ToDate == dataset.ToDate)
                .Select(job => (long?)job.JobId).SingleOrDefault()
        };

    private static readonly Expression<Func<DatasetRow, HistoricalDatasetReadInfo>> DatasetProjection = row =>
        new HistoricalDatasetReadInfo(row.Dataset.DatasetId, row.Dataset.SeasonEndYear, row.Dataset.FromDate, row.Dataset.ToDate,
            row.Dataset.SourceId, row.Source.SnapshotId, row.Source.SourceHash, row.Dataset.ReferencePublicationId, row.Reference.ManifestHash,
            row.Dataset.ProfileId, row.Profile.ProfileHash, row.Profile.Version, row.Profile.CalculatorVersion, row.Profile.NumericContractVersion,
            row.Dataset.ContractVersion, row.Dataset.DatasetHash, row.Dataset.Status, row.Dataset.ExpectedDayCount, row.Dataset.ExpectedPlayerDayCount,
            row.ReadyDays, row.ReadyPlayers, row.Dataset.CreatedAt, row.Dataset.PublishedAt, row.Dataset.ManifestHash, row.PublicationJobId,
            row.Dataset.CleanupJobId);

    private sealed class JobRow
    {
        public HistoricalDatasetJobRecord Job { get; init; } = null!;
        public HistoricalPlayerDatasetRecord? Dataset { get; init; }
        public int? ReadyDays { get; init; }
        public long? ReadyPlayers { get; init; }
    }

    private IQueryable<JobRow> JobRows() =>
        from job in db.HistoricalDatasetJobs.AsNoTracking()
        join bound in db.HistoricalPlayerDatasets.AsNoTracking() on job.DatasetId equals (long?)bound.DatasetId into datasets
        from dataset in datasets.DefaultIfEmpty()
        select new JobRow
        {
            Job = job, Dataset = dataset,
            ReadyDays = dataset == null || dataset.Status == "deleting" ? null : db.HistoricalDatasetDays.Count(day => day.DatasetId == dataset.DatasetId && day.Status == "ready"),
            ReadyPlayers = dataset == null || dataset.Status == "deleting" ? null : db.HistoricalDatasetDays.Where(day => day.DatasetId == dataset.DatasetId && day.Status == "ready")
                .Sum(day => (long?)day.ExpectedPlayerCount) ?? 0L
        };

    private static readonly Expression<Func<JobRow, HistoricalJobReadInfo>> JobProjection = row =>
        new HistoricalJobReadInfo(row.Job.JobId, row.Job.SeasonEndYear, row.Job.DatasetId, row.Job.SourceId,
            row.Job.ReferencePublicationId, row.Job.ProfileId, row.Job.FromDate, row.Job.ToDate, row.Job.IdempotencyKey,
            row.Job.Status, row.Job.ParentJobId, row.Job.CreatedAt, row.Job.StartedAt, row.Job.CompletedAt, row.Job.LastCompletedDate,
            row.Job.ErrorCode, row.Job.Message, row.Dataset == null ? null : row.Dataset.Status,
            row.Dataset == null ? null : row.Dataset.DatasetHash, row.Dataset == null ? null : row.Dataset.ManifestHash,
            row.Dataset == null ? null : row.Dataset.ExpectedDayCount, row.Dataset == null ? null : row.Dataset.ExpectedPlayerDayCount,
            row.ReadyDays, row.ReadyPlayers, row.Job.SourceSelectionMode, row.Job.ExpectedSourceHash,
            row.Dataset == null ? null : row.Dataset.CleanupJobId);

    private sealed class DayRow
    {
        public long DatasetId { get; init; }
        public DateOnly Date { get; init; }
        public int Games { get; init; }
        public int Excluded { get; init; }
        public HistoricalDatasetDayRecord? Day { get; init; }
        public int StoredPlayers { get; init; }
    }

    private IQueryable<DayRow> DayRows(DatasetScope scope)
    {
        var calendar = db.HistoricalCardSourceGames.AsNoTracking().Where(game => game.SourceId == scope.SourceId
                && game.GameDate >= scope.FromDate && game.GameDate <= scope.ToDate)
            .GroupBy(game => game.GameDate).Select(g => new { Date = g.Key, Games = g.Count(), Excluded = g.Count(game => game.IsExcluded) });
        return from date in calendar
               join materialized in db.HistoricalDatasetDays.AsNoTracking().Where(day => day.DatasetId == scope.DatasetId)
                   on date.Date equals materialized.AsOfDateExclusive into days
               from day in days.DefaultIfEmpty()
               select new DayRow
               {
                   DatasetId = scope.DatasetId, Date = date.Date, Games = date.Games, Excluded = date.Excluded, Day = day,
                   StoredPlayers = db.HistoricalPlayerDays.Count(player => player.DatasetId == scope.DatasetId && player.AsOfDateExclusive == date.Date)
               };
    }

    private static readonly Expression<Func<DayRow, HistoricalDatasetDayReadInfo>> DayProjection = row =>
        new HistoricalDatasetDayReadInfo(row.DatasetId, row.Date, row.Games, row.Excluded,
            row.Day == null ? "pending" : row.Day.Status, row.Day == null ? null : row.Day.ExpectedPlayerCount,
            row.StoredPlayers, row.Day == null ? null : row.Day.ReadyAt, row.Day == null ? null : row.Day.ErrorCode,
            row.Day == null ? null : row.Day.Message);

    private sealed class ReferenceRow
    {
        public CardPublicationRecord Publication { get; init; } = null!;
        public CardProfileRecord Profile { get; init; } = null!;
    }

    private static readonly Expression<Func<ReferenceRow, HistoricalReferenceReadOption>> ReferenceProjection = row =>
        new HistoricalReferenceReadOption(row.Publication.PublicationId, row.Publication.SeasonEndYear,
            row.Publication.ExpectedPlayerIds.Length, row.Publication.ManifestHash, row.Profile.Version, row.Publication.PublishedAt);
}
