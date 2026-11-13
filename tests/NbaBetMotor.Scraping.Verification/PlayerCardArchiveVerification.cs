using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.PlayerCards;
using Npgsql;

/// <summary>Reuses real published management fixtures; synthetic extra rows are rolled back before returning.</summary>
internal static class PlayerCardArchiveVerification
{
    private static int _checks;
    public static async Task RunAsync(IServiceProvider provider, long publicationId)
    {
        _checks = 0;
        var probe = new Probe();
        var options = new DbContextOptionsBuilder<NbaDbContext>();
        NbaDbContextOptions.Configure(options, provider.GetRequiredService<NpgsqlDataSource>());
        options.AddInterceptors(probe);
        await using var db = new NbaDbContext(options.Options);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var original = await db.CardPublications.AsNoTracking().SingleAsync(p => p.PublicationId == publicationId);
        var originalItems = await db.CardPublicationItems.AsNoTracking().Where(p => p.PublicationId == publicationId).ToArrayAsync();
        var kind = original.Kind;
        var store = new CardPersistenceStore(db, null!, TimeProvider.System);
        var annual = new AnnualCardManagementService(db, store, null!, null!, null!, TimeProvider.System, null!, NullLogger<AnnualCardManagementService>.Instance);
        var daily = new DailyCardManagementService(db, store, null!, null!, TimeProvider.System, null!, NullLogger<DailyCardManagementService>.Instance);
        var archive = new PlayerCardArchiveService(db);
        var initialCount = await db.CardPublications.CountAsync(p => p.Kind == kind && p.SeasonEndYear == original.SeasonEndYear
            && p.Status == "published" && p.PublicationScope == "full");
        var clones = Enumerable.Range(0, 57).Select(index => new CardPublicationRecord
        {
            Kind = kind, SeasonEndYear = original.SeasonEndYear, AsOfDateExclusive = original.AsOfDateExclusive,
            ProfileId = original.ProfileId, SnapshotId = original.SnapshotId, ReferencePublicationId = original.ReferencePublicationId,
            PublicationScope = index == 56 ? "subset" : "full", ExpectedPlayerIds = index == 56 ? [originalItems[0].PlayerId] : original.ExpectedPlayerIds,
            ManifestHash = Convert.ToHexString(SHA256.HashData(Guid.NewGuid().ToByteArray())).ToLowerInvariant()
        }).ToArray();
        // A different sealed snapshot for the same player/year proves exact result membership.
        var replacement = await CloneSnapshotResultsAsync(db, original, originalItems);
        clones[0].SnapshotId = replacement.SnapshotId;
        db.CardPublications.AddRange(clones); await db.SaveChangesAsync();
        var replacementId = replacement.Results[originalItems[0].PlayerId];
        foreach (var clone in clones)
            foreach (var item in originalItems.Where(item => clone.ExpectedPlayerIds.Contains(item.PlayerId)))
                db.CardPublicationItems.Add(new() { PublicationId = clone.PublicationId, PlayerId = item.PlayerId,
                    AnnualCardId = kind == "annual" && clone == clones[0] ? replacement.Results[item.PlayerId] : item.AnnualCardId,
                    DailyStateId = kind == "daily" && clone == clones[0] ? replacement.Results[item.PlayerId] : item.DailyStateId });
        await db.SaveChangesAsync();
        // 55 full published + 1 draft + 1 published subset. The archive exposes only the first group.
        for (var index = 0; index < clones.Length; index++)
            if (index != 55) { clones[index].Status = "published"; clones[index].PublishedAt = DateTimeOffset.UtcNow; }
        await db.SaveChangesAsync();

        probe.Start();
        var choices = await archive.GetOptionsAsync();
        Check(probe.Commands.Count == 3 && probe.Commands.All(sql => !sql.Contains("card_jobs") && !sql.Contains("payload_json")
            && !sql.Contains("card_input_snapshots")), "Archive options read production jobs, snapshots or card bodies.");
        var option = choices.Seasons.Single(item => item.SeasonEndYear == original.SeasonEndYear);
        Check((kind == "annual" ? option.AnnualPublicationCount : option.DailyPublicationCount) == initialCount + 55,
            "Archive counts include unpublished/subset cards or omit a published full batch.");

        if (kind == "annual")
        {
            probe.Start(); var first = await annual.GetPublicationsAsync(original.SeasonEndYear, 1, 25);
            Check(probe.Commands.Count == 3 && first.Items.Count == 25 && first.Total == initialCount + 55,
                "Annual publication page is unbounded or loses the total.");
            var second = await annual.GetPublicationsAsync(original.SeasonEndYear, 2, 25);
            var third = await annual.GetPublicationsAsync(original.SeasonEndYear, 3, 25);
            var all = first.Items.Concat(second.Items).Concat(third.Items).ToArray();
            Check(all.Length == first.Total && all.Select(row => row.PublicationId).Distinct().Count() == first.Total
                && all.Select(row => row.PublicationId).SequenceEqual(all.Select(row => row.PublicationId).OrderDescending())
                && all.All(row => row.SeasonEndYear == original.SeasonEndYear), "Annual publications beyond 50 are skipped, duplicated or mixed across seasons.");
            Check((await annual.GetBatchesAsync(original.SeasonEndYear)).Count == 50, "Legacy annual last-50 contract changed.");
            probe.Start(); var players = await annual.GetBatchPlayersAsync(publicationId, 1, 1);
            CheckBoundedPlayers(probe, players.Total, players.Items.Count, originalItems.Length);
            var offPage = await annual.GetBatchPlayersAsync(publicationId, 2, 1);
            probe.Start(); var detail = await annual.GetCardAsync(offPage.Items.Single().AnnualCardId, publicationId: publicationId);
            Check(detail.CardId == offPage.Items.Single().AnnualCardId && probe.Commands.Count == 3
                && probe.Commands[0].Contains("EXISTS") && probe.Commands.All(sql => !sql.Contains("expected_player_ids")),
                "Scoped annual detail rejects an off-page member or loads the full manifest.");
            await RejectAsync(() => annual.GetCardAsync(originalItems[0].AnnualCardId!.Value, publicationId: clones[0].PublicationId), typeof(KeyNotFoundException));
            await RejectAsync(() => annual.GetCardAsync(replacementId, publicationId: publicationId), typeof(KeyNotFoundException));
            await RejectAsync(() => annual.GetCardAsync(detail.CardId, publicationId: clones[55].PublicationId), typeof(KeyNotFoundException));
            await RejectAsync(() => annual.GetCardAsync(originalItems[0].AnnualCardId!.Value, publicationId: clones[56].PublicationId), typeof(KeyNotFoundException));
            await RejectAsync(() => annual.GetCardAsync(detail.CardId, publicationId: 0), typeof(ArgumentException));
            await RejectAsync(() => annual.GetBatchPlayersAsync(clones[55].PublicationId), typeof(KeyNotFoundException));
            await RejectAsync(() => annual.GetBatchPlayersAsync(clones[56].PublicationId), typeof(ArgumentException));
            await RejectAsync(() => annual.GetPublicationsAsync(original.SeasonEndYear, 0), typeof(ArgumentException));
            await RejectAsync(() => annual.GetPublicationsAsync(original.SeasonEndYear, 1, 101), typeof(ArgumentException));
            var sourceJob = await db.AnnualCardJobs.AsNoTracking().FirstAsync(job => job.PublicationId == publicationId);
            db.AnnualCardJobs.AddRange(Enumerable.Range(0, 28).Select(index => new AnnualCardJobRecord
            {
                SeasonEndYear = original.SeasonEndYear, IdempotencyKey = $"archive-fixture-{Guid.NewGuid():N}", Status = "failed",
                RunId = sourceJob.RunId, CreatedAt = DateTimeOffset.UtcNow
            }));
            await db.SaveChangesAsync();
            probe.Start(); var jobs = await annual.GetJobsAsync(25);
            Check(probe.Commands.Count == 2 && jobs.Count == 25 && jobs.All(job => job.SucceededPlayers == originalItems.Length),
                "Annual history retains per-job queries or changes aggregate player counts.");
        }
        else
        {
            probe.Start(); var first = await daily.GetPublicationsAsync(original.SeasonEndYear, page: 1, pageSize: 25);
            Check(probe.Commands.Count == 3 && first.Items.Count == 25 && first.Total == initialCount + 55,
                "Daily publication page is unbounded or loses the total.");
            var second = await daily.GetPublicationsAsync(original.SeasonEndYear, page: 2, pageSize: 25);
            var third = await daily.GetPublicationsAsync(original.SeasonEndYear, page: 3, pageSize: 25);
            var all = first.Items.Concat(second.Items).Concat(third.Items).ToArray();
            Check(all.Length == first.Total && all.Select(row => row.PublicationId).Distinct().Count() == first.Total
                && all.Select(row => (row.AsOfDateExclusive, row.PublicationId)).SequenceEqual(all.OrderByDescending(row => row.AsOfDateExclusive)
                    .ThenByDescending(row => row.PublicationId).Select(row => (row.AsOfDateExclusive, row.PublicationId))),
                "Daily publications beyond 50 are skipped, duplicated or reordered.");
            var filtered = await daily.GetPublicationsAsync(original.SeasonEndYear, original.AsOfDateExclusive, pageSize: 100);
            Check(filtered.Items.All(row => row.AsOfDateExclusive == original.AsOfDateExclusive)
                && filtered.Total == filtered.Items.Count && filtered.Total >= 56, "Daily date filter changes totals or mixes cutoffs.");
            Check((await daily.GetBatchesAsync(original.SeasonEndYear)).Count == 50, "Legacy daily last-50 contract changed.");
            probe.Start(); var players = await daily.GetBatchPlayersAsync(publicationId, 1, 1);
            CheckBoundedPlayers(probe, players.Total, players.Items.Count, originalItems.Length);
            var offPage = await daily.GetBatchPlayersAsync(publicationId, 2, 1);
            probe.Start(); var detail = await daily.GetStateAsync(offPage.Items.Single().DailyStateId, publicationId: publicationId);
            Check(detail.StateId == offPage.Items.Single().DailyStateId && probe.Commands.Count == 4
                && probe.Commands[0].Contains("EXISTS") && probe.Commands.All(sql => !sql.Contains("expected_player_ids")),
                "Scoped daily detail rejects an off-page member or loads the full manifest.");
            await RejectAsync(() => daily.GetStateAsync(originalItems[0].DailyStateId!.Value, publicationId: clones[0].PublicationId), typeof(KeyNotFoundException));
            await RejectAsync(() => daily.GetStateAsync(replacementId, publicationId: publicationId), typeof(KeyNotFoundException));
            await RejectAsync(() => daily.GetStateAsync(detail.StateId, publicationId: clones[55].PublicationId), typeof(KeyNotFoundException));
            await RejectAsync(() => daily.GetStateAsync(originalItems[0].DailyStateId!.Value, publicationId: clones[56].PublicationId), typeof(KeyNotFoundException));
            await RejectAsync(() => daily.GetStateAsync(detail.StateId, publicationId: -1), typeof(ArgumentException));
            await RejectAsync(() => daily.GetBatchPlayersAsync(clones[55].PublicationId), typeof(KeyNotFoundException));
            await RejectAsync(() => daily.GetBatchPlayersAsync(clones[56].PublicationId), typeof(ArgumentException));
            await RejectAsync(() => daily.GetPublicationsAsync(original.SeasonEndYear, page: 0), typeof(ArgumentException));
            await RejectAsync(() => daily.GetPublicationsAsync(original.SeasonEndYear, pageSize: 101), typeof(ArgumentException));
            var originalDay = await db.DailyCardJobDays.AsNoTracking().FirstAsync(day => day.PublicationId == publicationId);
            var jobsToAdd = Enumerable.Range(0, 28).Select(index => new DailyCardJobRecord
            {
                SeasonEndYear = original.SeasonEndYear, FromDate = original.AsOfDateExclusive!.Value,
                ToDate = original.AsOfDateExclusive.Value.AddDays(2), ReferencePublicationId = original.ReferencePublicationId!.Value,
                IdempotencyKey = $"archive-fixture-{Guid.NewGuid():N}", Status = "failed", CreatedAt = DateTimeOffset.UtcNow
            }).ToArray();
            db.DailyCardJobs.AddRange(jobsToAdd); await db.SaveChangesAsync();
            foreach (var job in jobsToAdd)
            {
                db.DailyCardJobDays.Add(new() { JobId = job.JobId, AsOfDateExclusive = job.FromDate, Status = "succeeded",
                    SnapshotId = original.SnapshotId, RunId = originalDay.RunId, PublicationId = publicationId });
                db.DailyCardJobDays.Add(new() { JobId = job.JobId, AsOfDateExclusive = job.FromDate.AddDays(1), Status = "failed" });
                db.DailyCardJobDays.Add(new() { JobId = job.JobId, AsOfDateExclusive = job.ToDate, Status = "queued" });
            }
            await db.SaveChangesAsync();
            probe.Start(); var jobs = await daily.GetJobsAsync(25);
            Check(probe.Commands.Count == 2 && probe.MaterializedDays == 0 && jobs.Count == 25
                && jobs.All(job => job is { TotalDays: 3, SucceededDays: 1, FailedDays: 1, Days.Count: 0 }),
                "Daily history loads day entities, performs per-job queries, or changes status counts.");
            probe.Start(); await daily.GetOptionsAsync();
            Check(probe.Commands.Count == 3, "Daily options still query the first game separately per season.");
        }
        await transaction.RollbackAsync();
        Console.WriteLine($"Player-card {kind} archive verification passed: {_checks} checks for >50 publications, immutable membership, pending/subset exclusion, metadata-only player pagination, and bounded job/option queries.");
    }

    public static async Task HttpAsync(HttpClient client)
    {
        _checks = 0;
        var options = await client.GetFromJsonAsync<PlayerCardArchiveOptions>("/api/player-cards/archive-options");
        Check(options?.Seasons.Any(item => item.AnnualPublicationCount > 0) == true, "Published archive options endpoint is unavailable.");
        var annual = await client.GetFromJsonAsync<PlayerCardArchivePage<AnnualCardBatchInfo>>("/api/player-cards/annual-publications?seasonEndYear=2026&page=1&pageSize=1");
        Check(annual is { Page: 1, PageSize: 1, Total: 1, Items.Count: 1 }, "Annual HTTP publication page contract is wrong.");
        var publicationId = annual!.Items.Single().PublicationId;
        var second = await client.GetFromJsonAsync<AnnualCardBatchPlayers>($"/api/player-cards/annual-batches/{publicationId}/players?page=2&pageSize=1");
        var cardId = second!.Items.Single().AnnualCardId;
        using (var detail = await client.GetAsync($"/api/player-cards/annual-cards/{cardId}?publicationId={publicationId}"))
            Check(detail.StatusCode == HttpStatusCode.OK, "Scoped HTTP detail rejected a correct off-page annual card.");
        using (var mismatch = await client.GetAsync($"/api/player-cards/annual-cards/{cardId}?publicationId={long.MaxValue}"))
            Check(mismatch.StatusCode == HttpStatusCode.NotFound, "Scoped HTTP detail ignored publication membership.");
        foreach (var detailPath in new[] { $"annual-cards/{cardId}?publicationId=0", "daily-states/1?publicationId=-1" })
        {
            using var invalid = await client.GetAsync("/api/player-cards/" + detailPath);
            Check(invalid.StatusCode == HttpStatusCode.BadRequest, "Nonpositive HTTP detail publication scope was accepted.");
        }
        var daily = await client.GetFromJsonAsync<PlayerCardArchivePage<DailyCardBatchInfo>>("/api/player-cards/daily-publications?targetSeasonEndYear=2027&page=1&pageSize=1");
        Check(daily is { Page: 1, PageSize: 1, Total: 0, Items.Count: 0 }, "Empty daily HTTP publication page contract is wrong.");
        foreach (var path in new[] { "annual-publications?seasonEndYear=2026&page=0", "daily-publications?targetSeasonEndYear=2027&pageSize=101" })
        {
            using var response = await client.GetAsync("/api/player-cards/" + path);
            Check(response.StatusCode == HttpStatusCode.BadRequest, "Invalid archive paging was accepted by HTTP.");
        }
        Console.WriteLine($"Player-card archive HTTP verification passed: {_checks} checks.");
    }

    private static async Task<(long SnapshotId, Dictionary<long, long> Results)> CloneSnapshotResultsAsync(
        NbaDbContext db, CardPublicationRecord publication, CardPublicationItemRecord[] items)
    {
        // Synthetic rollback-only fixtures use all normal snapshot/result/publication lifecycle guards.
        static T Copy<T>(T source) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(source))!;
        var snapshot = Copy(await db.CardInputSnapshots.AsNoTracking().SingleAsync(row => row.SnapshotId == publication.SnapshotId));
        snapshot.SnapshotId = 0; snapshot.Status = "capturing";
        snapshot.InputHash = Convert.ToHexString(SHA256.HashData(Guid.NewGuid().ToByteArray())).ToLowerInvariant();
        db.CardInputSnapshots.Add(snapshot); await db.SaveChangesAsync();
        foreach (var source in await db.CardInputRows.AsNoTracking().Where(row => row.SnapshotId == publication.SnapshotId).ToArrayAsync())
        {
            var row = Copy(source); row.SnapshotId = snapshot.SnapshotId; db.CardInputRows.Add(row);
        }
        await db.SaveChangesAsync(); snapshot.Status = "ready"; await db.SaveChangesAsync();
        var result = new Dictionary<long, long>();
        foreach (var item in items)
        {
            if (publication.Kind == "annual")
            {
                var card = Copy(await db.PlayerSeasonCards.AsNoTracking().SingleAsync(row => row.CardId == item.AnnualCardId));
                card.CardId = 0; card.SnapshotId = snapshot.SnapshotId; card.InputHash = snapshot.InputHash;
                db.PlayerSeasonCards.Add(card); await db.SaveChangesAsync(); result.Add(item.PlayerId, card.CardId);
            }
            else
            {
                var state = Copy(await db.PlayerDailyStates.AsNoTracking().SingleAsync(row => row.StateId == item.DailyStateId));
                state.StateId = 0; state.SnapshotId = snapshot.SnapshotId; state.InputHash = snapshot.InputHash;
                db.PlayerDailyStates.Add(state); await db.SaveChangesAsync(); result.Add(item.PlayerId, state.StateId);
            }
        }
        return (snapshot.SnapshotId, result);
    }

    private static void CheckBoundedPlayers(Probe probe, int total, int count, int expected)
    {
        Check(probe.Commands.Count == 3 && total == expected && count == 1
            && probe.Commands.Where(sql => sql.Contains("card_publication_items")).All(sql => sql.Contains("count(*)") || sql.Contains("LIMIT"))
            && probe.Commands.All(sql => !sql.Contains("expected_player_ids")), "Player pagination loads the complete manifest or loses pinned membership.");
    }
    private static async Task RejectAsync(Func<Task> operation, Type exception)
    {
        try { await operation(); } catch (Exception cause) when (cause.GetType() == exception) { _checks++; return; }
        throw new InvalidOperationException("Invalid archive request was accepted.");
    }
    private static void Check(bool condition, string message) { _checks++; if (!condition) throw new InvalidOperationException(message); }
    private sealed class Probe : DbCommandInterceptor, IMaterializationInterceptor
    {
        public List<string> Commands { get; } = [];
        public int MaterializedDays { get; private set; }
        public void Start() { Commands.Clear(); MaterializedDays = 0; }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        { Commands.Add(command.CommandText); return base.ReaderExecutingAsync(command, eventData, result, cancellationToken); }
        public object InitializedInstance(MaterializationInterceptionData data, object entity)
        { if (entity is DailyCardJobDayRecord) MaterializedDays++; return entity; }
    }
}
