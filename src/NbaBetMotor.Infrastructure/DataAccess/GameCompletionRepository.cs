using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Scraping;
using NpgsqlTypes;
namespace NbaBetMotor.Infrastructure.DataAccess;
/// <summary>Requires full-game and every quarter/overtime basic dataset before skipping a source request.</summary>
internal sealed class GameCompletionRepository(PostgresSession session) : PostgresRepository(session), IGameCompletionRepository
{
    public Task<IReadOnlyList<CompletedGame>> GetBySeasonAsync(long seasonId, CancellationToken cancellationToken = default) =>
        QueryAsync("""
            SELECT g.game_id,g.bref_game_id,ats.bref_code,hts.bref_code,at.reported_score,ht.reported_score,
                (SELECT CASE WHEN min(s.run_id)=max(s.run_id) THEN min(s.run_id) END
                 FROM nba.team_box_scores b JOIN nba.source_snapshots s ON s.snapshot_id=b.source_snapshot_id
                 WHERE b.game_id=g.game_id AND b.scope_no=0 AND s.provider='basketball_reference'), false
            FROM nba.games g
            JOIN nba.game_teams at ON at.game_id=g.game_id AND at.side='away'
            JOIN nba.game_teams ht ON ht.game_id=g.game_id AND ht.side='home'
            JOIN nba.team_seasons ats ON ats.team_season_id=at.team_season_id
            JOIN nba.team_seasons hts ON hts.team_season_id=ht.team_season_id
            WHERE NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=g.game_id AND review.is_current)
                AND g.season_id=$1 AND g.status='final' AND g.game_type='regular_season'
                AND g.counts_toward_regular_season AND g.bref_game_id IS NOT NULL
                AND at.reported_score IS NOT NULL AND ht.reported_score IS NOT NULL
                AND (SELECT count(*) FROM nba.game_teams t WHERE t.game_id=g.game_id)=2
                AND (SELECT count(*) FROM nba.game_scopes sc WHERE sc.game_id=g.game_id)=5+g.overtime_count
                AND NOT EXISTS (SELECT 1 FROM generate_series(0,4+g.overtime_count) AS n(scope_no)
                    WHERE NOT EXISTS (SELECT 1 FROM nba.game_scopes sc WHERE sc.game_id=g.game_id AND sc.scope_no=n.scope_no))
                AND NOT EXISTS (
                    SELECT 1 FROM nba.game_teams t CROSS JOIN nba.game_scopes sc
                    WHERE t.game_id=g.game_id AND sc.game_id=g.game_id AND (
                        NOT EXISTS (SELECT 1 FROM nba.team_box_scores b WHERE b.game_id=g.game_id
                            AND b.team_season_id=t.team_season_id AND b.scope_no=sc.scope_no
                            AND EXISTS (SELECT 1 FROM nba.source_snapshots bs WHERE bs.snapshot_id=b.source_snapshot_id AND bs.provider='basketball_reference')
                            AND ((b.pts IS NOT NULL AND (sc.scope_no<>0 OR b.pts=t.reported_score))
                                OR (b.pts IS NULL AND EXISTS (SELECT 1 FROM nba.box_score_warnings w
                                    WHERE w.game_id=b.game_id AND w.team_season_id=b.team_season_id AND w.scope_no=b.scope_no
                                        AND w.dataset='team_basic' AND w.statistic='pts' AND w.source_snapshot_id=b.source_snapshot_id))))
                        OR NOT EXISTS (SELECT 1 FROM nba.player_box_scores b WHERE b.game_id=g.game_id
                            AND b.team_season_id=t.team_season_id AND b.scope_no=sc.scope_no
                            AND EXISTS (SELECT 1 FROM nba.source_snapshots bs WHERE bs.snapshot_id=b.source_snapshot_id AND bs.provider='basketball_reference'))
                        OR (SELECT count(*) FROM nba.box_score_coverage c WHERE c.game_id=g.game_id
                            AND c.team_season_id=t.team_season_id AND c.scope_no=sc.scope_no
                            AND c.dataset IN ('team_basic','player_basic') AND c.state='available'
                            AND EXISTS (SELECT 1 FROM nba.source_snapshots cs WHERE cs.snapshot_id=c.source_snapshot_id AND cs.provider='basketball_reference'))<>2
                        OR (sc.scope_no>0 AND (NOT EXISTS (SELECT 1 FROM nba.line_scores l WHERE l.game_id=g.game_id
                            AND l.team_season_id=t.team_season_id AND l.scope_no=sc.scope_no
                            AND EXISTS (SELECT 1 FROM nba.source_snapshots ls WHERE ls.snapshot_id=l.source_snapshot_id AND ls.provider='basketball_reference'))
                            OR NOT EXISTS (SELECT 1 FROM nba.box_score_coverage c WHERE c.game_id=g.game_id
                                AND c.team_season_id=t.team_season_id AND c.scope_no=sc.scope_no AND c.dataset='line_score' AND c.state='available'
                                AND EXISTS (SELECT 1 FROM nba.source_snapshots cs WHERE cs.snapshot_id=c.source_snapshot_id AND cs.provider='basketball_reference'))))
                    ))
                AND NOT EXISTS (SELECT 1 FROM nba.game_players p CROSS JOIN nba.game_scopes sc
                    WHERE p.game_id=g.game_id AND sc.game_id=g.game_id AND p.participation_status='played'
                        AND NOT EXISTS (SELECT 1 FROM nba.player_box_scores b WHERE b.game_id=g.game_id
                            AND b.player_id=p.player_id AND b.team_season_id=p.team_season_id AND b.scope_no=sc.scope_no
                            AND EXISTS (SELECT 1 FROM nba.source_snapshots bs WHERE bs.snapshot_id=b.source_snapshot_id AND bs.provider='basketball_reference')))
            UNION
            SELECT g.game_id,g.bref_game_id,ats.bref_code,hts.bref_code,at.reported_score,ht.reported_score,s.run_id,(r.status<>'approved' AND NOT r.keeps_approved_data)
            FROM nba.data_review_cases r JOIN nba.games g ON g.game_id=r.game_id
            JOIN nba.source_snapshots s ON s.snapshot_id=r.source_snapshot_id
            JOIN nba.game_teams at ON at.game_id=g.game_id AND at.side='away'
            JOIN nba.game_teams ht ON ht.game_id=g.game_id AND ht.side='home'
            JOIN nba.team_seasons ats ON ats.team_season_id=at.team_season_id
            JOIN nba.team_seasons hts ON hts.team_season_id=ht.team_season_id
            WHERE r.is_current AND s.provider='basketball_reference' AND g.bref_game_id IS NOT NULL AND g.season_id=$1 AND g.status='final' AND g.game_type='regular_season'
                AND g.counts_toward_regular_season AND at.reported_score IS NOT NULL AND ht.reported_score IS NOT NULL
            ORDER BY 2;
            """, r => new CompletedGame(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetInt32(5), ReadNullable<long>(r, 6), r.GetBoolean(7)),
            cancellationToken, Parameter(NpgsqlDbType.Bigint, seasonId));
}
