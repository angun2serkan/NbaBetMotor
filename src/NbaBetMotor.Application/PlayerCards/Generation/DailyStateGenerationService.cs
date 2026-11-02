using System.Collections.ObjectModel;
using System.Globalization;
using NbaBetMotor.Application.PlayerCards.Persistence;

namespace NbaBetMotor.Application.PlayerCards.Generation;

/// <summary>One explicit daily batch. Hosting owns job claims/cancellation; this service owns exact frozen calculation/publication.</summary>
public sealed class DailyStateGenerationService(ICardPersistenceStore store) : IDailyStateGenerationService
{
    public async Task<DailyStateGenerationResult> GenerateAsync(DailyStateGenerationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.SnapshotId <= 0 || request.ReferencePublicationId <= 0
            || string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.ParentRunId is <= 0
            || request.ExpectedHeadPublicationId is <= 0 || request.OwningDailyJobId is <= 0
            || (!request.Publish && request.ExpectedHeadPublicationId.HasValue))
            throw new ArgumentException("An exact snapshot, previous annual publication and idempotency key are required.");
        var snapshot = await store.LoadSnapshotAsync(request.SnapshotId, cancellationToken);
        var capture = snapshot.Capture;
        if (capture.Kind != "daily" || !capture.AsOfDateExclusive.HasValue
            || capture.SeasonEndYear is < 2 or > 9998
            || capture.AsOfDateExclusive.Value < new DateOnly(capture.SeasonEndYear - 1, 10, 1)
            || capture.AsOfDateExclusive.Value > new DateOnly(capture.SeasonEndYear, 10, 1)
            || capture.Rows.Any(row => row.Game.GameDate >= capture.AsOfDateExclusive.Value
                || row.Game.SeasonEndYear != capture.SeasonEndYear)
            || capture.SourceCoverage != "complete" || capture.ExpectedGameIds is null
            || !capture.GameIds.Order().SequenceEqual(capture.ExpectedGameIds.Order())
            || capture.PlayerIds.Count == 0 || capture.ExpectedPlayerIds is null
            || string.IsNullOrWhiteSpace(capture.PlayerUniverseVersion)
            || !capture.PlayerIds.Order().SequenceEqual(capture.ExpectedPlayerIds.Order()))
            throw new ArgumentException("Daily generation requires a complete frozen prefix and full versioned player universe.");
        var reference = await store.GetPublicationAsync(request.ReferencePublicationId, cancellationToken);
        if (reference.Kind != "annual" || reference.SeasonEndYear != capture.SeasonEndYear - 1
            || reference.PublicationScope != "full")
            throw new ArgumentException("Reference must be the full published previous-season annual manifest.");
        var annualCards = reference.Items.ToDictionary(item => item.PlayerId, item => item.AnnualCardId);
        var profile = await store.EnsureProfileAsync("daily", cancellationToken);
        var logicalKey = string.Create(CultureInfo.InvariantCulture,
            $"daily:{capture.SeasonEndYear}:{capture.AsOfDateExclusive:yyyy-MM-dd}:{profile.ProfileId}:full");
        var run = await store.CreateRunAsync(new("daily", capture.SeasonEndYear, capture.AsOfDateExclusive,
            snapshot.SnapshotId, capture.PlayerIds, request.IdempotencyKey, logicalKey,
            ReferencePublicationId: request.ReferencePublicationId, ParentRunId: request.ParentRunId,
            OwningDailyJobId: request.OwningDailyJobId), cancellationToken);
        var calculated = 0;
        var reused = 0;
        var states = new List<StoredDailyState>(run.Items.Count);
        string? calculationErrorMessage = null;
        var active = run.Status is "queued" or "capturing" or "running";
        foreach (var item in run.Items.OrderBy(item => item.PlayerId))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.Status == "succeeded")
            {
                states.Add(await store.GetDailyAsync(item.DailyStateId!.Value, cancellationToken));
                reused++;
                continue;
            }
            if (!active) continue;
            await store.SaveRunItemAsync(run.RunId, item.PlayerId, "running", cancellationToken: cancellationToken);
            annualCards.TryGetValue(item.PlayerId, out var annualCardId);
            StoredDailyState state;
            try
            {
                state = await store.CalculateDailyAsync(snapshot.SnapshotId, item.PlayerId,
                    annualCardId, cancellationToken);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or ArithmeticException)
            {
                var code = exception is SameDateRosterAmbiguousException ? "daily_same_date_roster_ambiguous" : "daily_calculation_failed";
                if (exception is SameDateRosterAmbiguousException ambiguity)
                    calculationErrorMessage ??= FormattableString.Invariant(
                        $"Oyuncu {ambiguity.PlayerId}, {ambiguity.GameDate:yyyy-MM-dd} tarihinde birden fazla kadro kaydına sahip (maçlar: {string.Join(", ", ambiguity.GameIds)}). Bu kayıtlar güvenle sıralanamadığı için günlük yayın yapılmadı.");
                await store.SaveRunItemAsync(run.RunId, item.PlayerId, "failed", errorCode: code,
                    cancellationToken: cancellationToken);
                continue;
            }
            await store.SaveRunItemAsync(run.RunId, item.PlayerId, "succeeded", dailyStateId: state.StateId,
                cancellationToken: cancellationToken);
            states.Add(state);
            calculated++;
        }
        if (active) run = await store.CompleteRunAsync(run.RunId, cancellationToken);
        var quality = new DailyStateQualitySummary(states.Count(state => state.Value.Status == "ready"),
            states.Count(state => state.Value.Status == "empty_current_season"),
            states.Count(state => state.Value.Status == "no_played_games"),
            states.Count(state => state.Value.ReferenceStatus == "annual_reference_missing"),
            states.Count(state => state.Value.Issues.Count > 0),
            new ReadOnlyDictionary<string, int>(states.SelectMany(state => state.Value.Issues)
                .GroupBy(issue => issue.Code).OrderBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal)),
            states.Count(state => state.Value.Status == "no_usable_history"),
            states.Count(state => state.Value.Coverage is { ExcludedPlayerGames: > 0 }),
            capture.ExcludedGames?.Count ?? 0);
        var publicationStatus = !request.Publish ? "not_requested"
            : run.Status != "succeeded" ? "incomplete"
            : run.ReadinessStatus != "ready" ? run.ReadinessStatus : "pending";
        long? publicationId = null;
        string? publicationError = null;
        if (publicationStatus == "pending")
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var publication = await store.PublishAsync(new(snapshot.SnapshotId,
                    Array.AsReadOnly(run.Items.Select(item => new CardPublicationEntry(item.PlayerId,
                        DailyStateId: item.DailyStateId)).ToArray()),
                    ReferencePublicationId: request.ReferencePublicationId,
                    ExpectedHeadPublicationId: request.ExpectedHeadPublicationId,
                    OwningDailyJobId: request.OwningDailyJobId,
                    OwningDailyRunId: request.OwningDailyJobId.HasValue ? run.RunId : null), cancellationToken);
                publicationId = publication.PublicationId;
                publicationStatus = "published";
            }
            catch (CardPublicationConflictException)
            {
                publicationStatus = "conflict";
                publicationError = "daily_publication_head_conflict";
            }
            catch (Exception exception) when (exception is not OperationCanceledException
                and not OutOfMemoryException and not AccessViolationException)
            {
                publicationStatus = "failed";
                publicationError = "daily_publication_failed";
            }
        }
        return new(run, capture.SeasonEndYear, capture.AsOfDateExclusive.Value, calculated, reused,
            quality, publicationStatus, publicationId, publicationError, calculationErrorMessage);
    }
}
