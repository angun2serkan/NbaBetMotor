using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Models;

internal sealed record SecondHalfMinutesBaselineHistoryData(IReadOnlyDictionary<long, long> FranchiseByTeamId,
    IReadOnlyList<SecondHalfMinutesHistoryGame> Games);

internal sealed record SecondHalfMinutesHistoryGame(long PlayerId, long FranchiseId, long GameId,
    DateOnly GameDate, bool IsCurrentSeason, bool? Starter, int? H2Seconds);

internal sealed class SecondHalfMinutesBaselineHistory(NbaDbContext db)
{
    internal const int HistoryWindow = 10;

    public async Task<SecondHalfMinutesBaselineHistoryData> ReadAsync(SecondHalfMinutesHalftimeInput input, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", token);
        var binding = await SecondHalfMinutesGameBinding.ReadAsync(db, input.GameId, input.DatasetId, input.ManifestHash, token);
        if (binding.Cutoff != input.GameDate || binding.SeasonEndYear != input.SeasonEndYear
            || binding.ReferencePublicationId != input.ReferencePublicationId || binding.ProfileVersion != input.ProfileVersion)
            throw HistoryUnavailable();

        var snapshots = await (from source in db.HistoricalCardSources.AsNoTracking()
            join current in db.CardInputSnapshots.AsNoTracking() on source.SnapshotId equals current.SnapshotId
            from publication in db.CardPublications.AsNoTracking().Where(p => p.PublicationId == binding.ReferencePublicationId)
            join prior in db.CardInputSnapshots.AsNoTracking() on publication.SnapshotId equals prior.SnapshotId
            where source.SourceId == binding.SourceId && source.Status == "ready" && source.SealedAt != null
                && source.SeasonEndYear == binding.SeasonEndYear && current.InputHash == source.SourceHash
                && current.Status == "ready" && current.Kind == "annual" && current.SeasonEndYear == binding.SeasonEndYear
                && publication.Status == "published" && publication.Kind == "annual" && publication.PublicationScope == "full"
                && publication.SeasonEndYear == binding.SeasonEndYear - 1 && prior.SeasonEndYear == publication.SeasonEndYear
                && prior.Status == "ready" && prior.Kind == "annual" && prior.IsSeasonClosed
            select new { Current = current.SnapshotId, Prior = prior.SnapshotId })
            .TagWith("SecondHalfMinutes/baselineSnapshots").SingleOrDefaultAsync(token) ?? throw HistoryUnavailable();

        var franchises = await (from gameTeam in db.GameTeams.AsNoTracking()
            join team in db.TeamSeasons.AsNoTracking() on gameTeam.TeamSeasonId equals team.TeamSeasonId
            where gameTeam.GameId == input.GameId
            select new { gameTeam.TeamSeasonId, team.FranchiseId })
            .ToDictionaryAsync(team => team.TeamSeasonId, team => team.FranchiseId, token);
        if (!franchises.Keys.ToHashSet().SetEquals(input.Teams.Select(team => team.TeamSeasonId)))
            throw HistoryUnavailable();

        // Bound the eligible roster prefix before projecting the period JSON. Rank within a source date
        // only to make equal-date rows repeatable, never to admit a game on the target date.
        var played = ((int)CardParticipation.Played).ToString(CultureInfo.InvariantCulture);
        var dnp = ((int)CardParticipation.DidNotPlay).ToString(CultureInfo.InvariantCulture);
        var games = await db.Database.SqlQuery<SecondHalfMinutesHistoryGame>($"""
            WITH ranked AS (
                SELECT r.*, r.input_json ->> 'participation' AS participation,
                       row_number() OVER (PARTITION BY r.snapshot_id, r.player_id ORDER BY r.game_date DESC, r.game_id DESC) AS rank
                FROM ml.card_input_rows r
                WHERE r.snapshot_id IN ({snapshots.Current}, {snapshots.Prior}) AND r.game_date < {binding.Cutoff}
                  AND r.input_json ->> 'participation' IN ({played}, {dnp})
                  AND r.input_json ->> 'isFinal' = 'true' AND r.input_json ->> 'countsTowardRegularSeason' = 'true'
                  AND r.input_json ->> 'gameType' = 'regular_season'
                  AND (r.snapshot_id = {snapshots.Prior} OR EXISTS (
                      SELECT 1 FROM ml.historical_card_source_games f
                      WHERE f.source_id = {binding.SourceId} AND f.game_id = r.game_id
                        AND f.game_date = r.game_date AND NOT f.is_excluded))
            ), history AS MATERIALIZED (
                SELECT * FROM ranked WHERE rank <= {HistoryWindow}
            )
            SELECT h.player_id AS "PlayerId", h.franchise_id AS "FranchiseId", h.game_id AS "GameId",
                   h.game_date AS "GameDate", h.snapshot_id = {snapshots.Current} AS "IsCurrentSeason",
                   CASE WHEN h.participation = {played} THEN (h.input_json ->> 'isStarter')::boolean END AS "Starter",
                   CASE WHEN h.participation = {played} AND q.complete THEN q.seconds
                        WHEN h.participation = {dnp}
                         AND h.input_json ->> 'isStarter' IS DISTINCT FROM 'true'
                         AND NOT jsonb_path_exists(h.input_json, '$.periods[*].participated ? (@ == true)')
                         AND NOT jsonb_path_exists(h.input_json, '$.periods[*].stats.* ? (@.type() == "number" && @ > 0)')
                         AND 2 = (SELECT count(DISTINCT c ->> 'ScopeNo')
                                  FROM jsonb_array_elements(coalesce(h.provenance_json -> 'coverage', '[]'::jsonb)) c
                                  WHERE c ->> 'GameId' = h.game_id::text AND c ->> 'TeamSeasonId' = h.team_season_id::text
                                    AND c ->> 'ScopeNo' IN ('3', '4') AND c ->> 'Dataset' = 'player_basic'
                                    AND c ->> 'State' = 'available')
                        THEN 0 END AS "H2Seconds"
            FROM history h
            LEFT JOIN LATERAL (
                SELECT count(*) = 2 AND count(DISTINCT p.value ->> 'scopeNo') = 2 AND bool_and(coalesce(
                           p.value ->> 'hasCompleteCoverage' = 'true' AND (
                               p.value ->> 'participated' = 'true' AND p.seconds BETWEEN 0 AND 720
                               OR p.value ->> 'participated' = 'false' AND coalesce(p.seconds, 0) = 0
                               AND NOT jsonb_path_exists(p.value, '$.stats.* ? (@.type() == "number" && @ > 0)')), false)) AS complete,
                       coalesce(sum(p.seconds) FILTER (WHERE p.value ->> 'participated' = 'true'), 0)::integer AS seconds
                FROM (SELECT value, (value -> 'stats' ->> 'secondsPlayed')::integer AS seconds
                      FROM jsonb_array_elements(h.input_json -> 'periods') value
                      WHERE value ->> 'scopeNo' IN ('3', '4')) p
            ) q ON h.participation = {played}
            ORDER BY h.player_id, h.game_date DESC, h.game_id DESC
            """).TagWith("SecondHalfMinutes/baselineHistory").ToArrayAsync(token);

        await transaction.CommitAsync(token);
        return new(new ReadOnlyDictionary<long, long>(franchises), Array.AsReadOnly(games));
    }

    private static HistoricalReadConflictException HistoryUnavailable() =>
        new("historical_baseline_history_mismatch", "Sabit geçmiş kaynakları seçilen maç ve kart yayınıyla eşleşmiyor.");
}
