using System.Collections.ObjectModel;
using System.Globalization;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Application.Seasons;

namespace NbaBetMotor.Application.PlayerCards.Generation;

/// <summary>Explicit, resumable annual batch. It never rereads canonical facts or starts background work.</summary>
public sealed class SeasonCardGenerationService(ICardPersistenceStore store, ISeasonCardGenerationLease lease,
    TimeProvider clock) : ISeasonCardGenerationService
{
    public async Task<SeasonCardGenerationResult> GenerateAsync(SeasonCardGenerationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.SnapshotId <= 0 || string.IsNullOrWhiteSpace(request.IdempotencyKey)
            || request.ParentRunId is <= 0 || request.ExpectedHeadPublicationId is <= 0 || request.OwningAnnualJobId is <= 0
            || (!request.Publish && request.ExpectedHeadPublicationId.HasValue))
            throw new ArgumentException("A positive snapshot, idempotency key and valid optional publication/retry IDs are required.");
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = await store.LoadSnapshotAsync(request.SnapshotId, cancellationToken);
        Validate(snapshot);
        await using var ownership = await lease.TryAcquireAsync(snapshot.Capture.SeasonEndYear, cancellationToken)
            ?? throw new InvalidOperationException("An annual producer already owns this season; retry after it finishes.");
        var profile = await store.EnsureProfileAsync("annual", cancellationToken);
        var logicalKey = "annual:" + snapshot.Capture.SeasonEndYear.ToString(CultureInfo.InvariantCulture)
            + ":" + profile.ProfileId.ToString(CultureInfo.InvariantCulture) + ":full";
        var run = await store.CreateRunAsync(new("annual", snapshot.Capture.SeasonEndYear, null,
            snapshot.SnapshotId, snapshot.Capture.PlayerIds, request.IdempotencyKey, logicalKey,
            ParentRunId: request.ParentRunId, OwningAnnualJobId: request.OwningAnnualJobId), cancellationToken);
        var calculated = 0;
        var reused = 0;
        var cards = new List<StoredSeasonCard>(run.Items.Count);
        var active = run.Status is "queued" or "capturing" or "running";
        foreach (var item in run.Items.OrderBy(item => item.PlayerId))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.Status == "succeeded")
            {
                cards.Add(await store.GetSeasonAsync(item.AnnualCardId!.Value, cancellationToken));
                reused++;
                continue;
            }
            if (!active) continue;
            await store.SaveRunItemAsync(run.RunId, item.PlayerId, "running", cancellationToken: cancellationToken);
            StoredSeasonCard card;
            try
            {
                card = await store.CalculateSeasonAsync(snapshot.SnapshotId, item.PlayerId, cancellationToken);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or ArithmeticException)
            {
                await store.SaveRunItemAsync(run.RunId, item.PlayerId, "failed", errorCode: "annual_calculation_failed",
                    cancellationToken: cancellationToken);
                continue;
            }
            await store.SaveRunItemAsync(run.RunId, item.PlayerId, "succeeded", annualCardId: card.CardId,
                cancellationToken: cancellationToken);
            calculated++;
            cards.Add(card);
        }
        if (active) run = await store.CompleteRunAsync(run.RunId, cancellationToken);
        var quality = new SeasonCardQualitySummary(cards.Count(card => card.Value.Status == "ready"),
            cards.Count(card => card.Value.Status == "no_history"), cards.Count(card => card.Value.Status == "no_played_games"),
            cards.Count(card => card.Value.Issues.Count > 0),
            new ReadOnlyDictionary<string, int>(cards.SelectMany(card => card.Value.Issues)
                .GroupBy(issue => issue.Code).OrderBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal)),
            cards.Count(card => card.Value.Status == "no_usable_history"),
            cards.Count(card => card.Value.Coverage is { ExcludedPlayerGames: > 0 }),
            snapshot.Capture.ExcludedGames?.Count ?? 0);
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
                        AnnualCardId: item.AnnualCardId)).ToArray()),
                    ExpectedHeadPublicationId: request.ExpectedHeadPublicationId,
                    OwningAnnualJobId: request.OwningAnnualJobId,
                    OwningAnnualRunId: request.OwningAnnualJobId.HasValue ? run.RunId : null), cancellationToken);
                publicationId = publication.PublicationId;
                publicationStatus = "published";
            }
            catch (CardPublicationConflictException)
            {
                publicationStatus = "conflict";
                publicationError = "annual_publication_head_conflict";
            }
            catch (Exception exception) when (exception is not OperationCanceledException
                and not OutOfMemoryException and not AccessViolationException)
            {
                // Run completion has already committed; a publication retry reuses those exact successful items.
                publicationStatus = "failed";
                publicationError = "annual_publication_failed";
            }
        }
        return new(run, snapshot.Capture.SeasonEndYear, calculated, reused, quality,
            publicationStatus, publicationId, publicationError);
    }

    private void Validate(StoredCardSnapshot snapshot)
    {
        var capture = snapshot.Capture;
        if (capture.Kind != "annual" || capture.AsOfDateExclusive.HasValue || !capture.IsSeasonClosed
            || capture.SeasonEndYear >= NbaSeasonCalendar.SeasonEndYear(clock.GetUtcNow())
            || capture.SourceCoverage != "complete" || capture.GameIds.Count == 0
            || capture.ExpectedGameIds is null || !capture.ExpectedGameIds.Order().SequenceEqual(capture.GameIds.Order())
            || capture.PlayerIds.Count == 0 || capture.ExpectedPlayerIds is null
            || string.IsNullOrWhiteSpace(capture.PlayerUniverseVersion)
            || !capture.PlayerIds.Order().SequenceEqual(capture.ExpectedPlayerIds.Order()))
            throw new ArgumentException("Annual generation requires a closed, past season with a complete frozen game catalogue and full versioned player universe.");
    }
}
