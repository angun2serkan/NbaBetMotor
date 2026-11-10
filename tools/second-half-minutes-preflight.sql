-- Defaults to the pilot when run directly with psql -X --csv -v ON_ERROR_STOP=1 -f tools/second-half-minutes-preflight.sql.
-- Use a read-only connection. The application replaces the marked fixed scope with pinned parameters.
-- Final roster and realized seconds below are diagnostic evidence, not prediction inputs.
WITH scope AS MATERIALIZED (
    /* fixed_scope_begin */
    SELECT 2024 AS end_year, 1::bigint AS dataset_id, 1::bigint AS publication_id,
           DATE '2023-10-24' AS from_date, DATE '2024-04-14' AS to_date,
           '89ffa6eb083fa2fed7b31edc5d9fdd76777aa0f2e7653e7ebdc96807c58fbd26'::text AS manifest_hash
    /* fixed_scope_end */
), pilot_games AS MATERIALIZED (
    SELECT g.game_id, g.game_date, g.bref_game_id, g.scheduled_start_at, g.overtime_count
    FROM nba.games g
    JOIN nba.seasons s USING (season_id)
    CROSS JOIN scope p
    WHERE s.end_year = p.end_year
      AND g.game_date BETWEEN p.from_date AND p.to_date
      AND g.status = 'final' AND g.game_type = 'regular_season' AND g.counts_toward_regular_season
), pilot_cards AS (
    SELECT d.dataset_id, d.source_id, d.published_at
    FROM ml.historical_player_datasets d
    JOIN ml.historical_card_sources s ON s.source_id = d.source_id
    CROSS JOIN scope p
    WHERE d.dataset_id = p.dataset_id AND d.reference_publication_id = p.publication_id AND d.season_end_year = p.end_year
      AND d.status = 'published' AND s.exclusion_policy = 'exclude_review_games_v2'
      AND d.manifest_hash = p.manifest_hash
), game_reviews AS (
    SELECT g.game_id, r.review_id, r.status AS review_status,
           coalesce(r.status <> 'approved', false) AS review_excluded,
           f.is_excluded AS frozen_review_excluded
    FROM pilot_games g
    LEFT JOIN nba.data_review_cases r ON r.game_id = g.game_id AND r.is_current
    LEFT JOIN pilot_cards pc ON true
    LEFT JOIN ml.historical_card_source_games f ON f.source_id = pc.source_id AND f.game_id = g.game_id
), slots AS MATERIALIZED (
    SELECT g.game_id, side.value AS side, q.value AS quarter, gt.team_season_id, t.bref_code AS team,
           sc.duration_seconds AS scope_duration_seconds,
           coalesce(c.state, 'missing') AS coverage_state, c.source_snapshot_id AS coverage_snapshot_id,
           ss.provider AS coverage_provider, ss.parser_version AS coverage_parser_version
    FROM pilot_games g
    CROSS JOIN (VALUES ('away'), ('home')) side(value)
    CROSS JOIN (VALUES (1), (2), (3), (4)) q(value)
    LEFT JOIN nba.game_teams gt ON gt.game_id = g.game_id AND gt.side = side.value
    LEFT JOIN nba.team_seasons t ON t.team_season_id = gt.team_season_id
    LEFT JOIN nba.game_scopes sc ON sc.game_id = g.game_id AND sc.scope_no = q.value
    LEFT JOIN nba.box_score_coverage c ON c.game_id = g.game_id AND c.team_season_id = gt.team_season_id
        AND c.scope_no = q.value AND c.dataset = 'player_basic'
    LEFT JOIN nba.source_snapshots ss ON ss.snapshot_id = c.source_snapshot_id
), player_period_audit AS (
    SELECT s.game_id, s.side, s.quarter,
           count(p.player_id) AS raw_rows,
           count(*) FILTER (WHERE p.participated_in_scope IS TRUE) AS played_rows,
           count(*) FILTER (WHERE gp.participation_status = 'played' AND p.player_id IS NULL) AS missing_played_roster_rows,
           count(*) FILTER (WHERE p.player_id IS NOT NULL AND p.participated_in_scope IS NULL) AS unknown_participation_rows,
           count(*) FILTER (WHERE p.participated_in_scope IS TRUE
               AND (p.seconds_played IS NULL OR p.seconds_played NOT BETWEEN 0 AND 720)) AS invalid_playing_seconds_rows,
           count(*) FILTER (WHERE p.participated_in_scope IS FALSE AND p.seconds_played > 0) AS nonappearance_with_seconds_rows,
           count(*) FILTER (WHERE p.participated_in_scope IS TRUE AND p.seconds_played = 0) AS appeared_zero_seconds_rows,
           sum(p.seconds_played) FILTER (WHERE p.participated_in_scope IS TRUE) AS played_seconds,
           array_agg(DISTINCT ss.provider ORDER BY ss.provider) FILTER (WHERE ss.provider IS NOT NULL) AS raw_providers,
           array_agg(DISTINCT ss.parser_version ORDER BY ss.parser_version) FILTER (WHERE ss.parser_version IS NOT NULL) AS raw_parser_versions
    FROM slots s
    JOIN game_reviews r ON r.game_id = s.game_id AND NOT r.review_excluded AND r.frozen_review_excluded IS DISTINCT FROM true
    LEFT JOIN nba.game_players gp ON gp.game_id = s.game_id AND gp.team_season_id = s.team_season_id
    LEFT JOIN nba.player_box_scores p ON p.game_id = s.game_id AND p.team_season_id = s.team_season_id
        AND p.scope_no = s.quarter AND p.player_id = gp.player_id
    LEFT JOIN nba.source_snapshots ss ON ss.snapshot_id = p.source_snapshot_id
    GROUP BY s.game_id, s.side, s.quarter
), period_quality AS (
    SELECT s.*, p.raw_rows, p.played_rows, p.missing_played_roster_rows, p.unknown_participation_rows,
           p.invalid_playing_seconds_rows, p.nonappearance_with_seconds_rows, p.appeared_zero_seconds_rows,
           p.raw_providers, p.raw_parser_versions,
           CASE WHEN s.coverage_state = 'available' AND s.scope_duration_seconds = 720
                     AND p.played_rows >= 5 AND p.missing_played_roster_rows = 0 AND p.unknown_participation_rows = 0
                     AND p.invalid_playing_seconds_rows = 0 AND p.nonappearance_with_seconds_rows = 0
                THEN p.played_seconds END AS valid_played_seconds
    FROM slots s
    LEFT JOIN player_period_audit p USING (game_id, side, quarter)
), periods AS (
    SELECT p.*,
           CASE WHEN quarter >= 3 AND valid_played_seconds IS NOT NULL
                     AND coverage_provider = 'basketball_reference' AND raw_providers = ARRAY['basketball_reference']
                THEN 10 END AS h2_tolerance_seconds,
           CASE WHEN quarter >= 3 THEN valid_played_seconds - 3600 END AS h2_delta_seconds
    FROM period_quality p
), period_summary AS (
    SELECT game_id,
           max(team) FILTER (WHERE side = 'away') AS away_team,
           max(team) FILTER (WHERE side = 'home') AS home_team,
           count(*) FILTER (WHERE coverage_state = 'available') AS coverage_available_slots,
           count(*) FILTER (WHERE valid_played_seconds IS NOT NULL) AS valid_raw_slots,
           bool_or(coverage_state = 'available' AND raw_rows IS NOT NULL AND valid_played_seconds IS NULL) AS invalid_raw_period,
           bool_or(h2_delta_seconds IS NOT NULL AND h2_tolerance_seconds IS NULL) AS unknown_h2_tolerance,
           bool_or(coalesce(abs(h2_delta_seconds) > h2_tolerance_seconds, false)) AS severe_h2_deviation,
           max(h2_delta_seconds) FILTER (WHERE side = 'away' AND quarter = 3) AS away_q3_delta_seconds,
           max(h2_delta_seconds) FILTER (WHERE side = 'away' AND quarter = 4) AS away_q4_delta_seconds,
           max(h2_delta_seconds) FILTER (WHERE side = 'home' AND quarter = 3) AS home_q3_delta_seconds,
           max(h2_delta_seconds) FILTER (WHERE side = 'home' AND quarter = 4) AS home_q4_delta_seconds,
           jsonb_agg(to_jsonb(p) - 'game_id' ORDER BY side, quarter) AS periods
    FROM periods p
    GROUP BY game_id
), depth_summary AS (
    SELECT gt.game_id,
           count(DISTINCT gt.team_season_id) FILTER (WHERE v.chart_kind = 'season_summary') AS depth_season_summary_teams,
           count(DISTINCT gt.team_season_id) FILTER (WHERE v.chart_kind = 'current_snapshot'
               AND ss.fetched_at <= g.scheduled_start_at AND v.created_at <= g.scheduled_start_at) AS depth_pregame_snapshot_teams
    FROM pilot_games g
    JOIN nba.game_teams gt USING (game_id)
    LEFT JOIN nba.team_depth_chart_versions v USING (team_season_id)
    LEFT JOIN nba.source_snapshots ss ON ss.snapshot_id = v.source_snapshot_id
    GROUP BY gt.game_id
), game_evidence AS (
    SELECT g.*, p.away_team, p.home_team,
           r.review_id, r.review_status, r.review_excluded, r.frozen_review_excluded,
           p.coverage_available_slots, p.valid_raw_slots, p.invalid_raw_period, p.unknown_h2_tolerance,
           p.severe_h2_deviation, p.away_q3_delta_seconds, p.away_q4_delta_seconds,
           p.home_q3_delta_seconds, p.home_q4_delta_seconds, p.periods,
           coalesce(d.status = 'ready', false) AS card_day_ready,
           pc.published_at AS card_published_at_utc,
           o.observed_at_utc AS native_h1_observed_at_utc,
           coalesce(depth.depth_season_summary_teams, 0) AS depth_season_summary_teams,
           coalesce(depth.depth_pregame_snapshot_teams, 0) AS depth_pregame_snapshot_teams
    FROM pilot_games g
    JOIN period_summary p USING (game_id)
    JOIN game_reviews r USING (game_id)
    LEFT JOIN pilot_cards pc ON true
    LEFT JOIN ml.historical_dataset_days d ON d.dataset_id = pc.dataset_id AND d.as_of_date_exclusive = g.game_date
    LEFT JOIN nba.halftime_games h ON h.game_id = g.game_id
    LEFT JOIN nba.halftime_observations o ON o.nba_game_id = h.nba_game_id AND o.statistics_json IS NOT NULL
    LEFT JOIN depth_summary depth ON depth.game_id = g.game_id
)
SELECT game_id, game_date, bref_game_id, away_team, home_team, overtime_count,
       review_id, review_status, review_excluded, frozen_review_excluded,
       coverage_available_slots, valid_raw_slots, away_q3_delta_seconds, away_q4_delta_seconds,
       home_q3_delta_seconds, home_q4_delta_seconds,
       card_day_ready, card_published_at_utc, native_h1_observed_at_utc,
       'unverified' AS pregame_roster_evidence,
       CASE WHEN depth_pregame_snapshot_teams > 0 THEN 'snapshot_requires_effective_time_check'
            WHEN depth_season_summary_teams > 0 THEN 'season_summary_only' ELSE 'unavailable' END AS pregame_depth_evidence,
       depth_season_summary_teams, depth_pregame_snapshot_teams,
       NOT review_excluded AND frozen_review_excluded IS FALSE AND card_day_ready
           AND coverage_available_slots = 8 AND valid_raw_slots = 8
           AND NOT unknown_h2_tolerance AND NOT severe_h2_deviation AS reconstruction_preflight_ready,
       -- The pilot has no authoritative dated roster adapter. A native H1 snapshot alone cannot certify that roster.
       false AS verified_replay_ready,
       to_jsonb(array_remove(ARRAY[
           CASE WHEN review_excluded THEN 'open_review' END,
           CASE WHEN frozen_review_excluded THEN 'frozen_review_exclusion' END,
           CASE WHEN frozen_review_excluded IS NULL THEN 'missing_frozen_game' END,
           CASE WHEN coverage_available_slots <> 8 THEN 'missing_player_basic_coverage' END,
           CASE WHEN invalid_raw_period THEN 'invalid_raw_player_period' END,
           CASE WHEN unknown_h2_tolerance THEN 'unknown_h2_source_tolerance' END,
           CASE WHEN severe_h2_deviation THEN 'h2_team_quarter_time_deviation' END,
           CASE WHEN NOT card_day_ready THEN 'missing_card_day' END,
           CASE WHEN card_published_at_utc > scheduled_start_at THEN 'card_publication_after_game_start' END,
           'card_inputs_historical_availability_unverified',
           CASE WHEN native_h1_observed_at_utc IS NULL THEN 'missing_native_halftime_evidence' END,
           'missing_pregame_roster_evidence',
           CASE WHEN depth_pregame_snapshot_teams <> 2 THEN 'missing_pregame_depth_chart_evidence' END
       ], NULL)) AS reason_codes,
       periods
FROM game_evidence
ORDER BY game_date, game_id;
