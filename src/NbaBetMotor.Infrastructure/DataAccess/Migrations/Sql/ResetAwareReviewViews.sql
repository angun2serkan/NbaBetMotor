SET LOCAL search_path = nba, public;

CREATE OR REPLACE VIEW v_game_summary AS
WITH line_totals AS (
    SELECT l.game_id, l.team_season_id,
           CASE WHEN count(*) = 4 + g.overtime_count
                     AND min(l.scope_no) = 1
                     AND max(l.scope_no) = 4 + g.overtime_count
                THEN sum(l.pts) END AS pts
    FROM line_scores l
    JOIN games g ON g.game_id = l.game_id
    WHERE g.overtime_count IS NOT NULL AND l.scope_no <= 4 + g.overtime_count
    GROUP BY l.game_id, l.team_season_id, g.overtime_count
), scores AS (
    SELECT r.*,
           hb.pts AS home_boxscore_pts, ab.pts AS away_boxscore_pts,
           hl.pts AS home_line_score_pts, al.pts AS away_line_score_pts,
           COALESCE(hl.pts, r.home_reported_score, hb.pts) AS home_score,
           COALESCE(al.pts, r.away_reported_score, ab.pts) AS away_score,
           CASE WHEN hl.pts IS NOT NULL THEN 'complete_line_score'
                WHEN r.home_reported_score IS NOT NULL THEN 'schedule'
                WHEN hb.pts IS NOT NULL THEN 'game_boxscore' END AS home_score_source,
           CASE WHEN al.pts IS NOT NULL THEN 'complete_line_score'
                WHEN r.away_reported_score IS NOT NULL THEN 'schedule'
                WHEN ab.pts IS NOT NULL THEN 'game_boxscore' END AS away_score_source
    FROM v_regular_season_games r
    LEFT JOIN team_box_scores hb ON hb.game_id = r.game_id
        AND hb.team_season_id = r.home_team_season_id AND hb.scope_no = 0 AND NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=r.game_id AND review.is_current AND review.status<>'approved' AND NOT review.keeps_approved_data)
    LEFT JOIN team_box_scores ab ON ab.game_id = r.game_id
        AND ab.team_season_id = r.away_team_season_id AND ab.scope_no = 0 AND NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=r.game_id AND review.is_current AND review.status<>'approved' AND NOT review.keeps_approved_data)
    LEFT JOIN line_totals hl ON hl.game_id = r.game_id
        AND hl.team_season_id = r.home_team_season_id
    LEFT JOIN line_totals al ON al.game_id = r.game_id
        AND al.team_season_id = r.away_team_season_id
)
SELECT scores.*,
       status = 'final' AND home_score IS NOT NULL AND away_score IS NOT NULL
           AND home_score <> away_score AS has_known_final_result,
       CASE WHEN status = 'final' AND home_score > away_score THEN home_team_season_id
            WHEN status = 'final' AND away_score > home_score THEN away_team_season_id
       END AS winner_team_season_id,
       CASE WHEN status = 'final' AND home_score < away_score THEN home_team_season_id
            WHEN status = 'final' AND away_score < home_score THEN away_team_season_id
       END AS loser_team_season_id,
       home_score + away_score AS total_score,
       abs(home_score - away_score) AS score_margin
FROM scores;

CREATE OR REPLACE VIEW v_player_game_boxscore AS
SELECT s.season_id, s.label AS season_label, s.game_id, s.game_date,
       s.bref_game_id, s.source_url, s.overtime_count,
       gp.player_id, p.bref_player_id, p.full_name,
       gp.team_season_id, ts.name AS team_name, ts.bref_code AS team_code,
       gt.side, ot.team_season_id AS opponent_team_season_id,
       opponent.name AS opponent_name, s.neutral_site,
       gp.participation_status, gp.status_raw, gp.is_starter,
       0::smallint AS scope_no,
       b.player_id IS NOT NULL AS has_basic_boxscore,
       CASE WHEN NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=gp.game_id AND review.is_current AND review.status<>'approved' AND NOT review.keeps_approved_data) THEN c.state ELSE 'unavailable' END AS basic_coverage_state, b.source_snapshot_id,
       b.seconds_played, b.fgm, b.fga, b.fg3m, b.fg3a, b.ftm, b.fta, b.orb, b.drb, b.trb, b.ast, b.stl, b.blk, b.tov, b.pf, b.pts, b.plus_minus, CASE WHEN EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=b.game_id AND review.is_current AND (review.draft_json<>'[]'::jsonb OR (review.keeps_approved_data AND COALESCE((SELECT approved.draft_json FROM nba.data_review_cases approved WHERE approved.game_id=review.game_id AND approved.status='approved' ORDER BY approved.review_id DESC LIMIT 1), '[]'::jsonb)<>'[]'::jsonb))) THEN NULL ELSE b.game_score END::numeric(10,3) AS game_score,
       b.fgm::numeric / NULLIF(b.fga, 0) AS fg_pct,
       b.fg3m::numeric / NULLIF(b.fg3a, 0) AS fg3_pct,
       b.ftm::numeric / NULLIF(b.fta, 0) AS ft_pct,
       (b.fgm - b.fg3m) AS fg2m,
       (b.fga - b.fg3a) AS fg2a,
       (b.fgm - b.fg3m)::numeric / NULLIF(b.fga - b.fg3a, 0) AS fg2_pct,
       (b.fgm + 0.5 * b.fg3m)::numeric / NULLIF(b.fga, 0) AS efg_pct,
       a.ts_ratio AS source_ts_ratio, a.efg_ratio AS source_efg_ratio, a.three_pa_rate AS source_three_pa_rate, a.ft_rate AS source_ft_rate, a.orb_ratio AS source_orb_ratio, a.drb_ratio AS source_drb_ratio, a.trb_ratio AS source_trb_ratio, a.ast_ratio AS source_ast_ratio, a.stl_ratio AS source_stl_ratio, a.blk_ratio AS source_blk_ratio, a.tov_ratio AS source_tov_ratio, a.usg_ratio AS source_usg_ratio, a.offensive_rating AS source_offensive_rating, a.defensive_rating AS source_defensive_rating, a.bpm AS source_bpm
FROM game_players gp
JOIN v_game_summary s ON s.game_id = gp.game_id AND s.status = 'final'
JOIN players p ON p.player_id = gp.player_id
JOIN team_seasons ts ON ts.team_season_id = gp.team_season_id
JOIN game_teams gt ON gt.game_id = gp.game_id AND gt.team_season_id = gp.team_season_id
JOIN game_teams ot ON ot.game_id = gp.game_id AND ot.team_season_id <> gp.team_season_id
JOIN team_seasons opponent ON opponent.team_season_id = ot.team_season_id
LEFT JOIN player_box_scores b ON b.game_id = gp.game_id AND b.player_id = gp.player_id
    AND b.scope_no = 0 AND NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=gp.game_id AND review.is_current AND review.status<>'approved' AND NOT review.keeps_approved_data)
LEFT JOIN player_box_score_advanced a ON a.game_id = b.game_id
    AND NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=b.game_id AND review.is_current AND (review.draft_json<>'[]'::jsonb OR review.source_snapshot_id<>a.source_snapshot_id OR (review.keeps_approved_data AND COALESCE((SELECT approved.draft_json FROM nba.data_review_cases approved WHERE approved.game_id=review.game_id AND approved.status='approved' ORDER BY approved.review_id DESC LIMIT 1), '[]'::jsonb)<>'[]'::jsonb)))
    AND a.player_id = b.player_id AND a.scope_no = b.scope_no
LEFT JOIN box_score_coverage c ON c.game_id = gp.game_id
    AND c.team_season_id = gp.team_season_id AND c.scope_no = 0 AND c.dataset = 'player_basic';

CREATE OR REPLACE VIEW v_team_game_boxscore AS
SELECT s.season_id, s.label AS season_label, s.game_id, s.game_date,
       s.bref_game_id, s.source_url, s.overtime_count,
       gt.team_season_id, ts.name AS team_name, ts.bref_code AS team_code,
       gt.side, ot.team_season_id AS opponent_team_season_id,
       opponent.name AS opponent_name, s.neutral_site,
       0::smallint AS scope_no,
       CASE WHEN gt.side = 'home' THEN s.home_score ELSE s.away_score END AS score,
       CASE WHEN gt.side = 'home' THEN s.away_score ELSE s.home_score END AS opponent_score,
       s.has_known_final_result,
       s.winner_team_season_id = gt.team_season_id AS won,
       b.team_season_id IS NOT NULL AS has_basic_boxscore,
       CASE WHEN NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=gt.game_id AND review.is_current AND review.status<>'approved' AND NOT review.keeps_approved_data) THEN c.state ELSE 'unavailable' END AS basic_coverage_state, b.source_snapshot_id,
       b.seconds_played, b.fgm, b.fga, b.fg3m, b.fg3a, b.ftm, b.fta, b.orb, b.drb, b.trb, b.ast, b.stl, b.blk, b.tov, b.pf, b.pts,
       b.fgm::numeric / NULLIF(b.fga, 0) AS fg_pct,
       b.fg3m::numeric / NULLIF(b.fg3a, 0) AS fg3_pct,
       b.ftm::numeric / NULLIF(b.fta, 0) AS ft_pct,
       (b.fgm - b.fg3m) AS fg2m,
       (b.fga - b.fg3a) AS fg2a,
       (b.fgm - b.fg3m)::numeric / NULLIF(b.fga - b.fg3a, 0) AS fg2_pct,
       (b.fgm + 0.5 * b.fg3m)::numeric / NULLIF(b.fga, 0) AS efg_pct,
       a.pace AS source_pace, a.efg_ratio AS source_efg_ratio, a.tov_ratio AS source_tov_ratio, a.orb_ratio AS source_orb_ratio, a.ft_per_fga AS source_ft_per_fga, a.offensive_rating AS source_offensive_rating, a.defensive_rating AS source_defensive_rating, a.possessions_estimate AS source_possessions_estimate
FROM game_teams gt
JOIN v_game_summary s ON s.game_id = gt.game_id AND s.status = 'final'
JOIN team_seasons ts ON ts.team_season_id = gt.team_season_id
JOIN game_teams ot ON ot.game_id = gt.game_id AND ot.team_season_id <> gt.team_season_id
JOIN team_seasons opponent ON opponent.team_season_id = ot.team_season_id
LEFT JOIN team_box_scores b ON b.game_id = gt.game_id
    AND b.team_season_id = gt.team_season_id AND b.scope_no = 0 AND NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=gt.game_id AND review.is_current AND review.status<>'approved' AND NOT review.keeps_approved_data)
LEFT JOIN team_box_score_advanced a ON a.game_id = b.game_id
    AND NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=b.game_id AND review.is_current AND (review.draft_json<>'[]'::jsonb OR review.source_snapshot_id<>a.source_snapshot_id OR (review.keeps_approved_data AND COALESCE((SELECT approved.draft_json FROM nba.data_review_cases approved WHERE approved.game_id=review.game_id AND approved.status='approved' ORDER BY approved.review_id DESC LIMIT 1), '[]'::jsonb)<>'[]'::jsonb)))
    AND a.team_season_id = b.team_season_id AND a.scope_no = b.scope_no
LEFT JOIN box_score_coverage c ON c.game_id = gt.game_id
    AND c.team_season_id = gt.team_season_id AND c.scope_no = 0 AND c.dataset = 'team_basic';

CREATE OR REPLACE VIEW v_player_period_boxscore AS
SELECT s.season_id, s.label AS season_label, s.game_id, s.game_date,
       s.bref_game_id, s.source_url, s.overtime_count,
       gp.player_id, p.bref_player_id, p.full_name,
       gp.team_season_id, ts.name AS team_name, ts.bref_code AS team_code,
       gt.side, ot.team_season_id AS opponent_team_season_id,
       gp.participation_status, gp.is_starter,
       sc.scope_no, sc.label AS scope_label, sc.duration_seconds,
       b.player_id IS NOT NULL AS has_basic_boxscore,
       b.participated_in_scope, CASE WHEN NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=gp.game_id AND review.is_current AND review.status<>'approved' AND NOT review.keeps_approved_data) THEN c.state ELSE 'unavailable' END AS basic_coverage_state, b.source_snapshot_id,
       b.seconds_played, b.fgm, b.fga, b.fg3m, b.fg3a, b.ftm, b.fta, b.orb, b.drb, b.trb, b.ast, b.stl, b.blk, b.tov, b.pf, b.pts, b.plus_minus, CASE WHEN EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=b.game_id AND review.is_current AND (review.draft_json<>'[]'::jsonb OR (review.keeps_approved_data AND COALESCE((SELECT approved.draft_json FROM nba.data_review_cases approved WHERE approved.game_id=review.game_id AND approved.status='approved' ORDER BY approved.review_id DESC LIMIT 1), '[]'::jsonb)<>'[]'::jsonb))) THEN NULL ELSE b.game_score END::numeric(10,3) AS game_score,
       b.fgm::numeric / NULLIF(b.fga, 0) AS fg_pct,
       b.fg3m::numeric / NULLIF(b.fg3a, 0) AS fg3_pct,
       b.ftm::numeric / NULLIF(b.fta, 0) AS ft_pct,
       (b.fgm - b.fg3m) AS fg2m,
       (b.fga - b.fg3a) AS fg2a,
       (b.fgm - b.fg3m)::numeric / NULLIF(b.fga - b.fg3a, 0) AS fg2_pct,
       (b.fgm + 0.5 * b.fg3m)::numeric / NULLIF(b.fga, 0) AS efg_pct,
       a.ts_ratio AS source_ts_ratio, a.efg_ratio AS source_efg_ratio, a.three_pa_rate AS source_three_pa_rate, a.ft_rate AS source_ft_rate, a.orb_ratio AS source_orb_ratio, a.drb_ratio AS source_drb_ratio, a.trb_ratio AS source_trb_ratio, a.ast_ratio AS source_ast_ratio, a.stl_ratio AS source_stl_ratio, a.blk_ratio AS source_blk_ratio, a.tov_ratio AS source_tov_ratio, a.usg_ratio AS source_usg_ratio, a.offensive_rating AS source_offensive_rating, a.defensive_rating AS source_defensive_rating, a.bpm AS source_bpm
FROM game_players gp
JOIN v_regular_season_games s ON s.game_id = gp.game_id AND s.status = 'final'
JOIN game_scopes sc ON sc.game_id = gp.game_id AND sc.scope_no > 0 AND sc.scope_no <= 4 + s.overtime_count
JOIN players p ON p.player_id = gp.player_id
JOIN team_seasons ts ON ts.team_season_id = gp.team_season_id
JOIN game_teams gt ON gt.game_id = gp.game_id AND gt.team_season_id = gp.team_season_id
JOIN game_teams ot ON ot.game_id = gp.game_id AND ot.team_season_id <> gp.team_season_id
LEFT JOIN player_box_scores b ON b.game_id = gp.game_id AND b.player_id = gp.player_id
    AND b.scope_no = sc.scope_no AND NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=gp.game_id AND review.is_current AND review.status<>'approved' AND NOT review.keeps_approved_data)
LEFT JOIN player_box_score_advanced a ON a.game_id = b.game_id
    AND NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=b.game_id AND review.is_current AND (review.draft_json<>'[]'::jsonb OR review.source_snapshot_id<>a.source_snapshot_id OR (review.keeps_approved_data AND COALESCE((SELECT approved.draft_json FROM nba.data_review_cases approved WHERE approved.game_id=review.game_id AND approved.status='approved' ORDER BY approved.review_id DESC LIMIT 1), '[]'::jsonb)<>'[]'::jsonb)))
    AND a.player_id = b.player_id AND a.scope_no = b.scope_no
LEFT JOIN box_score_coverage c ON c.game_id = gp.game_id
    AND c.team_season_id = gp.team_season_id AND c.scope_no = sc.scope_no
    AND c.dataset = 'player_basic';

CREATE OR REPLACE VIEW v_team_period_boxscore AS
SELECT s.season_id, s.label AS season_label, s.game_id, s.game_date,
       s.bref_game_id, s.source_url, s.overtime_count,
       gt.team_season_id, ts.name AS team_name, ts.bref_code AS team_code,
       gt.side, ot.team_season_id AS opponent_team_season_id,
       sc.scope_no, sc.label AS scope_label, sc.duration_seconds,
       b.team_season_id IS NOT NULL AS has_basic_boxscore,
       ls.team_season_id IS NOT NULL AS has_line_score,
       CASE WHEN NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=gt.game_id AND review.is_current AND review.status<>'approved' AND NOT review.keeps_approved_data) THEN c.state ELSE 'unavailable' END AS basic_coverage_state, lc.state AS line_score_coverage_state,
       b.source_snapshot_id, ls.source_snapshot_id AS line_score_snapshot_id,
       ls.pts AS line_score_pts, COALESCE(ls.pts, b.pts) AS score,
       b.seconds_played, b.fgm, b.fga, b.fg3m, b.fg3a, b.ftm, b.fta, b.orb, b.drb, b.trb, b.ast, b.stl, b.blk, b.tov, b.pf, b.pts,
       b.fgm::numeric / NULLIF(b.fga, 0) AS fg_pct,
       b.fg3m::numeric / NULLIF(b.fg3a, 0) AS fg3_pct,
       b.ftm::numeric / NULLIF(b.fta, 0) AS ft_pct,
       (b.fgm - b.fg3m) AS fg2m,
       (b.fga - b.fg3a) AS fg2a,
       (b.fgm - b.fg3m)::numeric / NULLIF(b.fga - b.fg3a, 0) AS fg2_pct,
       (b.fgm + 0.5 * b.fg3m)::numeric / NULLIF(b.fga, 0) AS efg_pct,
       a.pace AS source_pace, a.efg_ratio AS source_efg_ratio, a.tov_ratio AS source_tov_ratio, a.orb_ratio AS source_orb_ratio, a.ft_per_fga AS source_ft_per_fga, a.offensive_rating AS source_offensive_rating, a.defensive_rating AS source_defensive_rating, a.possessions_estimate AS source_possessions_estimate
FROM game_teams gt
JOIN v_regular_season_games s ON s.game_id = gt.game_id AND s.status = 'final'
JOIN game_scopes sc ON sc.game_id = gt.game_id AND sc.scope_no > 0 AND sc.scope_no <= 4 + s.overtime_count
JOIN team_seasons ts ON ts.team_season_id = gt.team_season_id
JOIN game_teams ot ON ot.game_id = gt.game_id AND ot.team_season_id <> gt.team_season_id
LEFT JOIN team_box_scores b ON b.game_id = gt.game_id
    AND b.team_season_id = gt.team_season_id AND b.scope_no = sc.scope_no AND NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=gt.game_id AND review.is_current AND review.status<>'approved' AND NOT review.keeps_approved_data)
LEFT JOIN line_scores ls ON ls.game_id = gt.game_id
    AND ls.team_season_id = gt.team_season_id AND ls.scope_no = sc.scope_no
LEFT JOIN team_box_score_advanced a ON a.game_id = b.game_id
    AND NOT EXISTS (SELECT 1 FROM nba.data_review_cases review WHERE review.game_id=b.game_id AND review.is_current AND (review.draft_json<>'[]'::jsonb OR review.source_snapshot_id<>a.source_snapshot_id OR (review.keeps_approved_data AND COALESCE((SELECT approved.draft_json FROM nba.data_review_cases approved WHERE approved.game_id=review.game_id AND approved.status='approved' ORDER BY approved.review_id DESC LIMIT 1), '[]'::jsonb)<>'[]'::jsonb)))
    AND a.team_season_id = b.team_season_id AND a.scope_no = b.scope_no
LEFT JOIN box_score_coverage c ON c.game_id = gt.game_id
    AND c.team_season_id = gt.team_season_id AND c.scope_no = sc.scope_no
    AND c.dataset = 'team_basic'
LEFT JOIN box_score_coverage lc ON lc.game_id = gt.game_id
    AND lc.team_season_id = gt.team_season_id AND lc.scope_no = sc.scope_no
    AND lc.dataset = 'line_score';
