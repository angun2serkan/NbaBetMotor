using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.DepthCharts;

/// <summary>Immutable user layouts layered over independently refreshed source charts.</summary>
public sealed class DepthChartLayoutService(NbaDbContext db, TimeProvider clock) : IDepthChartLayoutService
{
    private static readonly string[] Positions = ["PG", "SG", "SF", "PF", "C"];
    private const string ConflictMessage = "Depth chart değişti. Güncel düzeni yükleyip yerel değişikliklerinizi kontrol edin.";

    public async Task<DepthChartLayoutResponse> GetAsync(long teamSeasonId, CancellationToken cancellationToken = default)
    {
        var chart = await db.TeamDepthCharts.AsNoTracking().SingleOrDefaultAsync(chart => chart.TeamSeasonId == teamSeasonId, cancellationToken)
            ?? throw new KeyNotFoundException("Depth chart bulunamadı.");
        return await ReadAsync(chart, cancellationToken);
    }

    public async Task<DepthChartLayoutResponse> SaveAsync(long teamSeasonId, SaveDepthChartLayoutRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null) throw new DepthChartLayoutValidationException("Düzen isteği gereklidir.");
        ValidateExpected(request.ExpectedRevisionId, request.ExpectedSourceVersionId);
        ValidatePlacements(request.Placements);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var chart = await LockAsync(teamSeasonId, cancellationToken);
            CompareExpected(chart, request.ExpectedRevisionId, request.ExpectedSourceVersionId);
            var previous = await HeadAsync(chart, cancellationToken);
            if (request.BaseSourceVersionId != chart.CurrentVersionId
                && !(previous?.Kind == DepthChartLayoutKinds.Manual && request.BaseSourceVersionId == previous.BaseSourceVersionId))
                throw new DepthChartLayoutValidationException("Düzen yalnız güncel kaynak veya mevcut manuel düzenin kaynak sürümünü kullanabilir.");
            var baseCards = await SourceCardsAsync(request.BaseSourceVersionId, cancellationToken);
            var sourceCards = request.BaseSourceVersionId == chart.CurrentVersionId ? baseCards
                : await SourceCardsAsync(chart.CurrentVersionId, cancellationToken);
            await ValidatePlayersAsync(teamSeasonId, request.Placements, baseCards, sourceCards, cancellationToken);
            var revision = NewRevision(chart, request.BaseSourceVersionId, DepthChartLayoutKinds.Manual);
            db.TeamDepthChartLayoutRevisions.Add(revision);
            await db.SaveChangesAsync(cancellationToken);
            db.TeamDepthChartLayoutEntries.AddRange(request.Placements.Select(card => new TeamDepthChartLayoutEntry
            {
                RevisionId = revision.RevisionId, CardId = card.CardId, PlayerId = card.PlayerId,
                PositionCode = card.PositionCode, DisplayOrder = card.Order
            }));
            await db.SaveChangesAsync(cancellationToken);
            chart.CurrentLayoutRevisionId = revision.RevisionId;
            await db.SaveChangesAsync(cancellationToken);
            var response = await ReadAsync(chart, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<DepthChartLayoutResponse> ResetAsync(long teamSeasonId, ResetDepthChartLayoutRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null) throw new DepthChartLayoutValidationException("Sıfırlama isteği gereklidir.");
        ValidateExpected(request.ExpectedRevisionId, request.ExpectedSourceVersionId);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var chart = await LockAsync(teamSeasonId, cancellationToken);
            CompareExpected(chart, request.ExpectedRevisionId, request.ExpectedSourceVersionId);
            // The reset revision records its source and parent. Its effective view follows future source versions.
            var revision = NewRevision(chart, chart.CurrentVersionId, DepthChartLayoutKinds.Reset);
            db.TeamDepthChartLayoutRevisions.Add(revision);
            await db.SaveChangesAsync(cancellationToken);
            chart.CurrentLayoutRevisionId = revision.RevisionId;
            await db.SaveChangesAsync(cancellationToken);
            var response = await ReadAsync(chart, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<TeamDepthChart> LockAsync(long teamSeasonId, CancellationToken ct)
    {
        var rows = await db.TeamDepthCharts.FromSqlInterpolated($"SELECT * FROM nba.team_depth_charts WHERE team_season_id = {teamSeasonId} FOR UPDATE")
            .AsTracking().ToArrayAsync(ct);
        var chart = rows.SingleOrDefault() ?? throw new KeyNotFoundException("Depth chart bulunamadı.");
        // A caller may reuse a scoped service; an already tracked entity must not hide a newly committed head.
        await db.Entry(chart).ReloadAsync(ct);
        return chart;
    }

    private Task<TeamDepthChartLayoutRevision?> HeadAsync(TeamDepthChart chart, CancellationToken ct) =>
        chart.CurrentLayoutRevisionId is { } id
            ? db.TeamDepthChartLayoutRevisions.AsNoTracking().SingleOrDefaultAsync(revision => revision.RevisionId == id && revision.TeamSeasonId == chart.TeamSeasonId, ct)
            : Task.FromResult<TeamDepthChartLayoutRevision?>(null);

    private TeamDepthChartLayoutRevision NewRevision(TeamDepthChart chart, long sourceVersionId, string kind) => new()
    {
        TeamSeasonId = chart.TeamSeasonId, BaseSourceVersionId = sourceVersionId,
        ParentRevisionId = chart.CurrentLayoutRevisionId, Kind = kind, CreatedAt = clock.GetUtcNow()
    };

    private async Task<DepthChartLayoutResponse> ReadAsync(TeamDepthChart chart, CancellationToken ct)
    {
        var team = await (from row in db.TeamSeasons.AsNoTracking()
                          join season in db.Seasons on row.SeasonId equals season.SeasonId
                          where row.TeamSeasonId == chart.TeamSeasonId
                          select new DepthChartLayoutTeam(row.TeamSeasonId, season.EndYear, row.Name, row.BrefCode)).SingleAsync(ct);
        var sourceCards = await SourceCardsAsync(chart.CurrentVersionId, ct);
        var source = await db.SourceSnapshots.AsNoTracking().SingleAsync(s => s.SnapshotId == chart.LastSuccessfulSnapshotId, ct);
        var head = await HeadAsync(chart, ct);
        if (head?.Kind != DepthChartLayoutKinds.Manual)
            return new(team, chart.CurrentLayoutRevisionId, chart.CurrentVersionId, chart.CurrentVersionId,
                "source", false, sourceCards, sourceCards, source.Provider, source.Url, source.FetchedAt);
        var baseCards = head.BaseSourceVersionId == chart.CurrentVersionId ? sourceCards : await SourceCardsAsync(head.BaseSourceVersionId, ct);
        var names = baseCards.GroupBy(card => card.PlayerId).ToDictionary(group => group.Key, group => group.First().PlayerName);
        var entries = await db.TeamDepthChartLayoutEntries.AsNoTracking().Where(entry => entry.RevisionId == head.RevisionId).ToArrayAsync(ct);
        var cards = entries.Select(entry => new DepthChartLayoutCard(entry.CardId, entry.PlayerId, names[entry.PlayerId], entry.PositionCode, entry.DisplayOrder))
            .OrderBy(card => Array.IndexOf(Positions, card.PositionCode)).ThenBy(card => card.Order).ToArray();
        return new(team, head.RevisionId, chart.CurrentVersionId, head.BaseSourceVersionId, "manual",
            head.BaseSourceVersionId != chart.CurrentVersionId, cards, sourceCards, source.Provider, source.Url, source.FetchedAt);
    }

    private async Task<IReadOnlyList<DepthChartLayoutCard>> SourceCardsAsync(long versionId, CancellationToken ct)
    {
        var entries = await db.TeamDepthChartEntries.AsNoTracking().Where(entry => entry.VersionId == versionId).ToArrayAsync(ct);
        return entries.OrderBy(entry => Array.IndexOf(Positions, entry.PositionCode)).ThenBy(entry => entry.SourceOrder)
            .Select(entry => new DepthChartLayoutCard(SourceCardId(entry), entry.PlayerId, entry.SourcePlayerName, entry.PositionCode, entry.SourceOrder)).ToArray();
    }

    private static Guid SourceCardId(TeamDepthChartEntry entry)
    {
        var key = FormattableString.Invariant($"nba-depth-source-card:v1:{entry.VersionId}:{entry.PositionCode}:{entry.SourceOrder}:{entry.PlayerId}");
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(key))[..16];
        bytes[6] = (byte)((bytes[6] & 0x0f) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3f) | 0x80);
        return Guid.ParseExact(Convert.ToHexString(bytes), "N");
    }

    private async Task ValidatePlayersAsync(long teamSeasonId, IReadOnlyList<DepthChartLayoutPlacement> placements,
        IReadOnlyList<DepthChartLayoutCard> baseCards, IReadOnlyList<DepthChartLayoutCard> sourceCards, CancellationToken ct)
    {
        var roster = baseCards.Select(card => card.PlayerId).ToHashSet();
        if (placements.Any(card => !roster.Contains(card.PlayerId)))
            throw new DepthChartLayoutValidationException("Kart oyuncusu, seçili kaynak sürümünün takım kadrosunda bulunmalıdır.");
        var knownCards = baseCards.Concat(sourceCards).GroupBy(card => card.CardId).ToDictionary(group => group.Key, group => group.First().PlayerId);
        if (placements.Any(card => knownCards.TryGetValue(card.CardId, out var playerId) && playerId != card.PlayerId))
            throw new DepthChartLayoutValidationException("Mevcut kartın oyuncusu değiştirilemez. Kopya için yeni kart kimliği kullanın.");
        var incoming = placements.Select(card => card.CardId).ToArray();
        var history = await (from entry in db.TeamDepthChartLayoutEntries.AsNoTracking()
                             join revision in db.TeamDepthChartLayoutRevisions on entry.RevisionId equals revision.RevisionId
                             where revision.TeamSeasonId == teamSeasonId && incoming.Contains(entry.CardId)
                             select new { entry.CardId, entry.PlayerId }).Distinct().ToArrayAsync(ct);
        var players = placements.ToDictionary(card => card.CardId, card => card.PlayerId);
        if (history.Any(card => players[card.CardId] != card.PlayerId))
            throw new DepthChartLayoutValidationException("Daha önce kullanılan bir kart kimliği başka bir oyuncuya atanamaz.");
    }

    private static void ValidateExpected(long? revisionId, long sourceVersionId)
    {
        if (revisionId is <= 0 || sourceVersionId <= 0)
            throw new DepthChartLayoutValidationException("Geçerli kaynak ve düzen sürümü gereklidir.");
    }

    private static void CompareExpected(TeamDepthChart chart, long? revisionId, long sourceVersionId)
    {
        if (chart.CurrentLayoutRevisionId != revisionId || chart.CurrentVersionId != sourceVersionId)
            throw new DepthChartLayoutConflictException(ConflictMessage);
    }

    private static void ValidatePlacements(IReadOnlyList<DepthChartLayoutPlacement>? cards)
    {
        if (cards is null || cards.Count > 500 || cards.Any(card => card is null || card.CardId == Guid.Empty
            || card.PlayerId <= 0 || !Positions.Contains(card.PositionCode) || card.Order is < 1 or > 500))
            throw new DepthChartLayoutValidationException("En fazla 500 kart; geçerli kart, oyuncu, pozisyon ve sıra değerleri gönderin.");
        if (cards.Select(card => card.CardId).Distinct().Count() != cards.Count)
            throw new DepthChartLayoutValidationException("Her kartın kimliği düzen içinde benzersiz olmalıdır.");
        if (cards.GroupBy(card => card.PositionCode).Any(group => !group.Select(card => card.Order).Order().SequenceEqual(Enumerable.Range(1, group.Count()))))
            throw new DepthChartLayoutValidationException("Pozisyon sıraları 1'den başlamalı; tekrar veya boşluk içermemelidir.");
    }
}
