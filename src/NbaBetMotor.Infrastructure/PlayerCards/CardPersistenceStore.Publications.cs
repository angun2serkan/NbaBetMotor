using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class CardPersistenceStore
{
    public async Task<CardPublicationInfo> PublishAsync(CardPublicationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.OwningDailyJobId.HasValue != request.OwningDailyRunId.HasValue
            || request.OwningDailyJobId is <= 0 || request.OwningDailyRunId is <= 0
            || request.OwningAnnualJobId.HasValue != request.OwningAnnualRunId.HasValue
            || request.OwningAnnualJobId is <= 0 || request.OwningAnnualRunId is <= 0
            || (request.OwningDailyJobId.HasValue && request.OwningAnnualJobId.HasValue))
            throw new ArgumentException("Owning daily job and run must be supplied together as positive identities.");
        var snapshot = await LoadSnapshotAsync(request.SnapshotId, cancellationToken);
        ArgumentNullException.ThrowIfNull(request.Items);
        var entries = request.Items.OrderBy(i => i.PlayerId).ToArray();
        var players = PlayerSet(entries.Select(i => i.PlayerId).ToArray());
        var capture = snapshot.Capture;
        ValidateFamily(snapshot, capture.Kind, capture.SeasonEndYear, capture.AsOfDateExclusive, request.PublicationScope, players);
        if (Readiness(snapshot) != "ready" || capture.ExpectedGameIds is null
            || !capture.ExpectedGameIds.Order().SequenceEqual(capture.GameIds.Order()))
            throw new InvalidOperationException("Source catalogue, quality and closure evidence must be ready before publication.");
        if (request.PublicationScope == "full" && (capture.ExpectedPlayerIds is null
            || string.IsNullOrWhiteSpace(capture.PlayerUniverseVersion)
            || !capture.PlayerIds.Order().SequenceEqual(capture.ExpectedPlayerIds.Order())))
            throw new InvalidOperationException("Full publication requires an independently declared, versioned player universe matching the captured players.");
        return await WriteAsync(async () =>
        {
            var profile = await ProfileAsync(capture.Kind, cancellationToken);
            await LockAsync($"card-publication:{capture.Kind}:{capture.SeasonEndYear}:{profile.ProfileId}:{request.PublicationScope}", cancellationToken);
            if (request.OwningDailyJobId.HasValue)
            {
                var day = await LockOwningDayAsync(request.OwningDailyJobId.Value, snapshot, request.ReferencePublicationId,
                    request.PublicationScope, cancellationToken);
                await ValidateOwningRunAsync(request.OwningDailyRunId!.Value, request.OwningDailyJobId.Value,
                    snapshot, profile.ProfileId, request, entries, cancellationToken);
                if (day.Status == "succeeded" && day.RunId != request.OwningDailyRunId)
                    throw new InvalidOperationException("A successful day cannot be rebound to a different calculation run.");
            }
            if (request.OwningAnnualJobId.HasValue)
            {
                var owner = await LockOwningAnnualJobAsync(request.OwningAnnualJobId.Value, snapshot,
                    request.ReferencePublicationId, request.PublicationScope, cancellationToken);
                if (owner.RunId != request.OwningAnnualRunId)
                    throw new InvalidOperationException("Annual publication does not match its job's calculation run.");
                await ValidateOwningAnnualRunAsync(request, snapshot, profile.ProfileId, entries, cancellationToken);
            }
            await ValidateReferencePublicationAsync(capture.Kind, capture.SeasonEndYear, request.ReferencePublicationId, cancellationToken);
            foreach (var entry in entries)
                await ValidateEntryAsync(entry, capture.Kind, capture.SeasonEndYear, capture.AsOfDateExclusive,
                    request.SnapshotId, profile.ProfileId, request.ReferencePublicationId, cancellationToken);
            var hash = CardStorageJson.Hash(new { snapshot.InputHash, profile.ProfileHash, request.PublicationScope,
                request.ReferencePublicationId, entries });
            var existing = await db.CardPublications.AsNoTracking().SingleOrDefaultAsync(p => p.ManifestHash == hash, cancellationToken);
            var key = HeadKey(capture.Kind, capture.SeasonEndYear, profile.ProfileId, request.PublicationScope, capture.AsOfDateExclusive, false);
            var head = await db.CardPublicationHeads.AsNoTracking().SingleOrDefaultAsync(h => h.HeadKey == key, cancellationToken);
            if (existing is not null)
            {
                // Retrying an old immutable manifest must never undo a later correction of its exact head.
                if (head?.PublicationId == existing.PublicationId)
                    await AdvanceCurrentAsync(existing, request.AdvanceCurrentHead, cancellationToken);
                var replay = await GetPublicationAsync(existing.PublicationId, cancellationToken);
                await CompleteOwningDayAsync(request, replay, cancellationToken);
                await CompleteOwningAnnualJobAsync(request, replay, cancellationToken);
                return replay;
            }
            if (head is not null && head.PublicationId != request.ExpectedHeadPublicationId)
                throw new NbaBetMotor.Application.PlayerCards.Generation.CardPublicationConflictException(
                    "Exact publication head changed; supply its current ID when publishing a correction.");
            var publication = new CardPublicationRecord { Kind = capture.Kind, SeasonEndYear = capture.SeasonEndYear,
                AsOfDateExclusive = capture.AsOfDateExclusive, ProfileId = profile.ProfileId, SnapshotId = request.SnapshotId,
                ReferencePublicationId = request.ReferencePublicationId, PublicationScope = request.PublicationScope,
                ExpectedPlayerIds = players, ManifestHash = hash, Status = "draft" };
            db.CardPublications.Add(publication);
            await db.SaveChangesAsync(cancellationToken);
            db.CardPublicationItems.AddRange(entries.Select(e => new CardPublicationItemRecord
                { PublicationId = publication.PublicationId, PlayerId = e.PlayerId, AnnualCardId = e.AnnualCardId, DailyStateId = e.DailyStateId }));
            await db.SaveChangesAsync(cancellationToken);
            await db.CardPublications.AsNoTracking().Where(p => p.PublicationId == publication.PublicationId).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Status, "published").SetProperty(p => p.PublishedAt, clock.GetUtcNow()), cancellationToken);
            await SetHeadAsync(key, publication, false, cancellationToken);
            await AdvanceCurrentAsync(publication, request.AdvanceCurrentHead, cancellationToken);
            var published = await GetPublicationAsync(publication.PublicationId, cancellationToken);
            await CompleteOwningDayAsync(request, published, cancellationToken);
            await CompleteOwningAnnualJobAsync(request, published, cancellationToken);
            return published;
        }, cancellationToken);
    }

    public async Task<CardPublicationInfo> GetPublicationAsync(long publicationId, CancellationToken cancellationToken = default)
    {
        var p = await db.CardPublications.AsNoTracking().SingleOrDefaultAsync(p => p.PublicationId == publicationId && p.Status == "published", cancellationToken)
            ?? throw new KeyNotFoundException("Published card manifest was not found.");
        var items = await db.CardPublicationItems.AsNoTracking().Where(i => i.PublicationId == publicationId).OrderBy(i => i.PlayerId)
            .Select(i => new CardPublicationEntry(i.PlayerId, i.AnnualCardId, i.DailyStateId)).ToArrayAsync(cancellationToken);
        return new(p.PublicationId, p.Kind, p.SeasonEndYear, p.AsOfDateExclusive, p.ProfileId, p.SnapshotId,
            p.PublicationScope, p.ManifestHash, p.ReferencePublicationId, Array.AsReadOnly(items));
    }

    public async Task<CardPublicationInfo?> GetHeadAsync(string kind, int seasonEndYear, DateOnly? asOfDateExclusive = null,
        bool current = false, string publicationScope = "full", CancellationToken cancellationToken = default)
    {
        ValidateKind(kind);
        if (publicationScope is not ("full" or "subset") || (current && (kind != "daily" || publicationScope != "full"))
            || (kind == "annual" && asOfDateExclusive.HasValue) || (kind == "daily" && !current && !asOfDateExclusive.HasValue))
            throw new ArgumentException("Select an exact annual/daily head or the full current daily head.");
        // Reads continue to expose the old immutable head until a new-profile
        // publication exists for this exact scope. New writes have separate keys.
        var head = await (from h in db.CardPublicationHeads.AsNoTracking()
                          join profile in db.CardProfiles.AsNoTracking() on h.ProfileId equals profile.ProfileId
                          where h.Kind == kind && h.SeasonEndYear == seasonEndYear && h.PublicationScope == publicationScope
                              && h.IsCurrent == current && (current || h.AsOfDateExclusive == asOfDateExclusive)
                              && (kind == "annual" ? profile.Version == Application.PlayerCards.CardCalculationProfile.SeasonVersion
                                  : profile.Version == Application.PlayerCards.CardCalculationProfile.DailyVersion
                                      || profile.Version == Application.PlayerCards.CardCalculationProfile.LegacyDailyVersion)
                          orderby profile.Version == Application.PlayerCards.CardCalculationProfile.DailyVersion descending
                          select h).FirstOrDefaultAsync(cancellationToken);
        return head is null ? null : await GetPublicationAsync(head.PublicationId, cancellationToken);
    }

    private async Task SetHeadAsync(string key, CardPublicationRecord publication, bool current, CancellationToken token)
    {
        var head = await db.CardPublicationHeads.AsTracking().SingleOrDefaultAsync(h => h.HeadKey == key, token);
        if (head is null)
            db.CardPublicationHeads.Add(new CardPublicationHeadRecord { HeadKey = key, Kind = publication.Kind,
                SeasonEndYear = publication.SeasonEndYear, AsOfDateExclusive = publication.AsOfDateExclusive,
                ProfileId = publication.ProfileId, PublicationScope = publication.PublicationScope,
                IsCurrent = current, PublicationId = publication.PublicationId, Revision = 1 });
        else
        {
            head.PublicationId = publication.PublicationId;
            head.AsOfDateExclusive = publication.AsOfDateExclusive;
            head.Revision++;
        }
        await db.SaveChangesAsync(token);
    }

    private async Task AdvanceCurrentAsync(CardPublicationRecord publication, bool advance, CancellationToken token)
    {
        if (!advance || publication.Kind != "daily" || publication.PublicationScope != "full") return;
        var key = HeadKey("daily", publication.SeasonEndYear, publication.ProfileId, "full", null, true);
        var current = await db.CardPublicationHeads.AsNoTracking().SingleOrDefaultAsync(h => h.HeadKey == key, token);
        if (current?.PublicationId == publication.PublicationId) return;
        if (current is null || current.AsOfDateExclusive <= publication.AsOfDateExclusive)
            await SetHeadAsync(key, publication, true, token);
    }

    private async Task ValidateReferencePublicationAsync(string kind, int year, long? referenceId, CancellationToken token)
    {
        if (!referenceId.HasValue) return;
        var reference = await GetPublicationAsync(referenceId.Value, token);
        if (kind != "daily" || reference.Kind != "annual" || reference.SeasonEndYear != year - 1
            || reference.PublicationScope != "full")
            throw new ArgumentException("Reference manifest must be the full previous-season annual publication.");
    }

    private async Task ValidateEntryAsync(CardPublicationEntry entry, string kind, int year, DateOnly? cutoff,
        long snapshotId, long profileId, long? referenceId, CancellationToken token)
    {
        if (kind == "annual")
        {
            if (!entry.AnnualCardId.HasValue || entry.DailyStateId.HasValue) throw new ArgumentException("Annual item needs exactly one annual card.");
            var card = await db.PlayerSeasonCards.AsNoTracking().SingleAsync(c => c.CardId == entry.AnnualCardId.Value, token);
            if (card.PlayerId != entry.PlayerId || card.SeasonEndYear != year || card.ProfileId != profileId || card.SnapshotId != snapshotId)
                throw new ArgumentException("Annual item does not match its frozen publication/job scope.");
        }
        else
        {
            if (!entry.DailyStateId.HasValue || entry.AnnualCardId.HasValue) throw new ArgumentException("Daily item needs exactly one daily state.");
            var state = await db.PlayerDailyStates.AsNoTracking().SingleAsync(s => s.StateId == entry.DailyStateId.Value, token);
            if (state.PlayerId != entry.PlayerId || state.SeasonEndYear != year || state.AsOfDateExclusive != cutoff
                || state.ProfileId != profileId || state.SnapshotId != snapshotId)
                throw new ArgumentException("Daily item does not match its frozen publication/job scope.");
            long? expectedAnnual = null;
            if (referenceId.HasValue)
                expectedAnnual = await db.CardPublicationItems.AsNoTracking().Where(i => i.PublicationId == referenceId.Value && i.PlayerId == entry.PlayerId)
                    .Select(i => i.AnnualCardId).SingleOrDefaultAsync(token);
            if (state.AnnualCardId != expectedAnnual)
                throw new ArgumentException("Daily state must use the exact card (or missing reference) from the selected annual manifest.");
        }
    }

    private static string HeadKey(string kind, int year, long profile, string scope, DateOnly? cutoff, bool current) =>
        $"{kind}:{year}:{profile}:{scope}:{(current ? "current" : cutoff?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "annual")}";
}
