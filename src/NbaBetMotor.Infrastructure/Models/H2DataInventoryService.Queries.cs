namespace NbaBetMotor.Infrastructure.Models;

public sealed partial class H2DataInventoryService
{
    // Only the canonical regular-season catalogue defines season membership. All result reads below
    // are audit counts, never inputs to a prediction. Null participation is not a DNP/zero observation.
    private const string RawSql = """
        WITH catalogue AS (
          SELECT g.*,s.end_year AS year,
            EXISTS(SELECT 1 FROM nba.data_review_cases r WHERE r.game_id=g.game_id AND r.is_current AND r.status<>'approved') AS review
          FROM nba.games g JOIN nba.seasons s USING(season_id)
          WHERE s.end_year BETWEEN 2023 AND 2026 AND g.counts_toward_regular_season
        ), scored AS (SELECT * FROM catalogue WHERE status='final' AND game_date>=DATE '2023-01-01' AND NOT review),
        quarters AS(SELECT q.*,g.year,(q.participated_in_scope=false AND
          greatest(coalesce(q.seconds_played,0),coalesce(q.fgm,0),coalesce(q.fga,0),coalesce(q.fg3m,0),coalesce(q.fg3a,0),
            coalesce(q.ftm,0),coalesce(q.fta,0),coalesce(q.orb,0),coalesce(q.drb,0),coalesce(q.trb,0),coalesce(q.ast,0),
            coalesce(q.stl,0),coalesce(q.blk,0),coalesce(q.tov,0),coalesce(q.pf,0),coalesce(q.pts,0))>0) AS contradiction
          FROM nba.player_box_scores q JOIN scored g USING(game_id) WHERE q.scope_no BETWEEN 1 AND 4),
        player_periods AS (
          SELECT g.year,g.game_id,g.game_date,p.player_id,p.team_season_id,p.participation_status,
            count(q.scope_no) FILTER(WHERE q.scope_no IN (1,2)) AS h1_rows,
            count(q.scope_no) FILTER(WHERE q.scope_no IN (3,4)) AS h2_rows,
            count(q.scope_no) FILTER(WHERE q.scope_no IN (1,2) AND
              NOT coalesce(q.contradiction,false) AND (q.seconds_played BETWEEN 0 AND 720 OR q.participated_in_scope=false)) AS h1_times,
            count(q.scope_no) FILTER(WHERE q.scope_no IN (3,4) AND
              NOT coalesce(q.contradiction,false) AND (q.seconds_played BETWEEN 0 AND 720 OR q.participated_in_scope=false)) AS h2_times,
            sum(CASE WHEN q.scope_no IN (1,2) THEN CASE WHEN q.participated_in_scope=false THEN 0 ELSE q.seconds_played END END) AS h1_seconds,
            count(q.scope_no) FILTER(WHERE q.scope_no IN (1,2) AND NOT coalesce(q.contradiction,false) AND (q.participated_in_scope=false OR
              (q.fgm IS NOT NULL AND q.fga IS NOT NULL AND q.fg3m IS NOT NULL AND q.fg3a IS NOT NULL
               AND q.ftm IS NOT NULL AND q.fta IS NOT NULL AND q.orb IS NOT NULL AND q.drb IS NOT NULL AND q.trb IS NOT NULL
               AND q.ast IS NOT NULL AND q.stl IS NOT NULL AND q.blk IS NOT NULL AND q.tov IS NOT NULL AND q.pf IS NOT NULL AND q.pts IS NOT NULL))) AS h1_stats,
            count(q.scope_no) FILTER(WHERE q.scope_no IN(1,2) AND q.pf IS NOT NULL) AS h1_fouls,
            count(q.scope_no) FILTER(WHERE q.scope_no IN(1,2) AND q.participated_in_scope IS NOT NULL) AS h1_participation
          FROM scored g JOIN nba.game_players p USING(game_id)
          LEFT JOIN quarters q ON q.game_id=p.game_id AND q.player_id=p.player_id
            AND q.team_season_id=p.team_season_id AND q.scope_no BETWEEN 1 AND 4
          GROUP BY g.year,g.game_id,g.game_date,p.player_id,p.team_season_id,p.participation_status
        ), game_coverage AS (
          SELECT year,game_id,count(*) AS players,
            bool_and(h1_rows=0 OR h1_times=2) AND bool_or(h1_rows>0) AS h1_complete,
            bool_and(h2_rows=0 OR h2_times=2) AND bool_or(h2_rows>0) AS h2_complete
          FROM player_periods GROUP BY year,game_id
        ), team_scores AS (
          SELECT g.year,g.game_id,count(t.scope_no) FILTER(WHERE t.scope_no IN(1,2) AND t.pts IS NOT NULL) AS h1_scores
          FROM scored g LEFT JOIN nba.team_box_scores t ON t.game_id=g.game_id AND t.scope_no IN(1,2)
          GROUP BY g.year,g.game_id
        ), years AS (SELECT generate_series(2023,2026) AS year)
        SELECT y.year,v.key,v.value::bigint FROM years y CROSS JOIN LATERAL (VALUES
          ('catalogue_games',(SELECT count(*) FROM catalogue g WHERE g.year=y.year)),
          ('final_games',(SELECT count(*) FROM catalogue g WHERE g.year=y.year AND g.status='final')),
          ('warmup_games',(SELECT count(*) FROM catalogue g WHERE g.year=y.year AND g.status='final' AND g.game_date<DATE '2023-01-01' AND NOT g.review)),
          ('review_excluded_games',(SELECT count(*) FROM catalogue g WHERE g.year=y.year AND g.status='final' AND g.game_date>=DATE '2023-01-01' AND g.review)),
          ('scored_games',(SELECT count(*) FROM scored g WHERE g.year=y.year)),
          ('game_days',(SELECT count(DISTINCT game_date) FROM scored g WHERE g.year=y.year)),
          ('roster_player_games',(SELECT count(*) FROM player_periods p WHERE p.year=y.year)),
          ('roster_players',(SELECT count(DISTINCT player_id) FROM player_periods p WHERE p.year=y.year)),
          ('roster_unknown_status',(SELECT count(*) FROM player_periods p WHERE p.year=y.year AND participation_status='unknown')),
          ('h1_listed_player_games',(SELECT count(*) FROM player_periods p WHERE p.year=y.year AND h1_rows>0)),
          ('h1_paired_player_games',(SELECT count(*) FROM player_periods p WHERE p.year=y.year AND h1_rows=2)),
          ('h2_listed_player_games',(SELECT count(*) FROM player_periods p WHERE p.year=y.year AND h2_rows>0)),
          ('h1_unlisted_inactive_dnd',(SELECT count(*) FROM player_periods p WHERE p.year=y.year AND h1_rows=0 AND participation_status IN('inactive','dnd'))),
          ('h1_unlisted_other',(SELECT count(*) FROM player_periods p WHERE p.year=y.year AND h1_rows=0 AND participation_status NOT IN('inactive','dnd'))),
          ('h1_complete_player_games',(SELECT count(*) FROM player_periods p WHERE p.year=y.year AND h1_times=2)),
          ('h2_complete_player_games',(SELECT count(*) FROM player_periods p WHERE p.year=y.year AND h2_times=2)),
          ('h1_zero_player_games',(SELECT count(*) FROM player_periods p WHERE p.year=y.year AND h1_times=2 AND h1_seconds=0)),
          ('h1_complete_stats',(SELECT count(*) FROM player_periods p WHERE p.year=y.year AND h1_stats=2)),
          ('h1_complete_participation',(SELECT count(*) FROM player_periods p WHERE p.year=y.year AND h1_participation=2)),
          ('h1_complete_games',(SELECT count(*) FROM game_coverage c WHERE c.year=y.year AND h1_complete AND players>0)),
          ('h2_complete_games',(SELECT count(*) FROM game_coverage c WHERE c.year=y.year AND h2_complete AND players>0)),
          ('h1_team_score_games',(SELECT count(*) FROM team_scores t WHERE t.year=y.year AND h1_scores=4))
          ,('quarter_nonappearance_conflicts',(SELECT count(*) FROM quarters q WHERE q.year=y.year AND q.contradiction))
          ,('quarter_invalid_seconds',(SELECT count(*) FROM quarters q WHERE q.year=y.year AND q.seconds_played IS NOT NULL
            AND (q.seconds_played<0 OR q.seconds_played>720)))
        ) v(key,value) ORDER BY y.year,v.key
        """;

    // The latest published dataset per season is selected explicitly, avoiding duplicate versions in
    // player-day and matching counts. Its stored cutoff and membership are audited, not recalculated.
    private const string CardsSql = """
        WITH years AS(SELECT generate_series(2023,2026) AS year),
        selected AS MATERIALIZED(SELECT DISTINCT ON(season_end_year) * FROM ml.historical_player_datasets
          WHERE status='published' AND season_end_year BETWEEN 2023 AND 2026 ORDER BY season_end_year,published_at DESC,dataset_id DESC),
        days AS MATERIALIZED(SELECT p.player_day_id,p.dataset_id,p.player_id,p.as_of_date_exclusive,p.included_player_games,p.annual_card_id,
          d.season_end_year AS year FROM selected d JOIN ml.historical_player_days p USING(dataset_id)),
        day_counts AS MATERIALIZED(SELECT p.year,count(*) AS player_days,count(DISTINCT as_of_date_exclusive) AS game_days,
          count(*) FILTER(WHERE included_player_games=0) AS zero_history,
          count(*) FILTER(WHERE a.card_id IS NOT NULL AND (a.season_end_year<>p.year-1 OR a.player_id<>p.player_id)) AS annual_violations
          FROM days p LEFT JOIN ml.player_season_cards a ON a.card_id=p.annual_card_id GROUP BY p.year),
        valid_games AS MATERIALIZED(SELECT g.game_id,g.game_date,s.end_year AS year FROM nba.games g JOIN nba.seasons s USING(season_id)
          WHERE s.end_year BETWEEN 2023 AND 2026 AND g.counts_toward_regular_season AND g.status='final'
          AND NOT EXISTS(SELECT 1 FROM nba.data_review_cases r WHERE r.game_id=g.game_id AND r.is_current AND r.status<>'approved')),
        first_observation AS MATERIALIZED(SELECT g.year,p.player_id,min(g.game_date) AS first_date FROM valid_games g
          JOIN nba.game_players p USING(game_id) GROUP BY g.year,p.player_id),
        roster AS MATERIALIZED(SELECT g.year,g.game_date,g.game_id,p.player_id,
          EXISTS(SELECT 1 FROM nba.player_box_scores q WHERE q.game_id=g.game_id AND q.player_id=p.player_id AND q.scope_no IN(1,2)) AS has_h1
          FROM valid_games g JOIN nba.game_players p USING(game_id) WHERE g.game_date>=DATE '2023-01-01'),
        match_counts AS MATERIALIZED(SELECT r.year,count(p.player_day_id) AS all_matches,
          count(p.player_day_id) FILTER(WHERE r.has_h1) AS h1_matches,
          count(*) FILTER(WHERE p.player_day_id IS NULL AND (f.first_date IS NULL OR f.first_date>=r.game_date)) AS no_prior
          FROM roster r LEFT JOIN days p ON p.year=r.year AND p.player_id=r.player_id AND p.as_of_date_exclusive=r.game_date
          LEFT JOIN first_observation f ON f.year=r.year AND f.player_id=r.player_id GROUP BY r.year),
        publication_counts AS MATERIALIZED(SELECT season_end_year AS year,count(*) AS n FROM ml.historical_player_datasets
          WHERE status='published' AND season_end_year BETWEEN 2023 AND 2026 GROUP BY season_end_year),
        ready_counts AS MATERIALIZED(SELECT d.season_end_year AS year,count(*) AS n FROM selected d JOIN ml.historical_dataset_days p USING(dataset_id)
          WHERE p.status='ready' GROUP BY d.season_end_year),
        source_counts AS MATERIALIZED(SELECT d.season_end_year AS year,
          count(sg.game_id) FILTER(WHERE NOT sg.is_excluded AND EXISTS(
            SELECT 1 FROM nba.data_review_cases r WHERE r.game_id=sg.game_id AND r.is_current AND r.status<>'approved')) AS review_games
          FROM selected d LEFT JOIN ml.historical_card_source_games sg USING(source_id) GROUP BY d.season_end_year),
        full_policy AS MATERIALIZED(SELECT d.season_end_year AS year,count(*) AS n FROM selected d JOIN ml.historical_card_sources s USING(source_id)
          WHERE s.exclusion_policy='exclude_review_games_v2' AND d.contract_version='historical-player-day-v2' GROUP BY d.season_end_year),
        annual_counts AS MATERIALIZED(SELECT season_end_year AS year,count(*) AS versions,count(DISTINCT player_id) AS players
          FROM ml.player_season_cards WHERE season_end_year BETWEEN 2023 AND 2026 GROUP BY season_end_year),
        daily_counts AS MATERIALIZED(SELECT season_end_year AS year,count(*) AS n FROM ml.player_season_daily_states
          WHERE season_end_year BETWEEN 2023 AND 2026 GROUP BY season_end_year)
        SELECT y.year,v.key,coalesce(v.value,0)::bigint FROM years y
        LEFT JOIN selected ds ON ds.season_end_year=y.year LEFT JOIN day_counts dc ON dc.year=y.year
        LEFT JOIN match_counts matches ON matches.year=y.year
        LEFT JOIN publication_counts pc ON pc.year=y.year LEFT JOIN ready_counts rc ON rc.year=y.year
        LEFT JOIN source_counts sc ON sc.year=y.year LEFT JOIN full_policy fp ON fp.year=y.year
        LEFT JOIN annual_counts ac ON ac.year=y.year LEFT JOIN daily_counts daily ON daily.year=y.year
        CROSS JOIN LATERAL(VALUES
          ('published_datasets',pc.n),('selected_dataset_id',ds.dataset_id),
          ('card_player_days',dc.player_days),('card_game_days',dc.game_days),('card_ready_days',rc.n),
          ('card_expected_player_days',ds.expected_player_day_count),
          ('card_zero_history_days',dc.zero_history),
          ('card_source_review_games',sc.review_games),('card_full_review_policy_datasets',fp.n),
          ('matched_card_player_games',matches.all_matches),('matched_h1_card_player_games',matches.h1_matches),
          ('unmatched_card_no_prior',matches.no_prior),('annual_card_versions',ac.versions),('annual_card_players',ac.players),
          ('legacy_daily_states',daily.n),('card_invalid_annual_links',dc.annual_violations)
        ) v(key,value) ORDER BY y.year,v.key
        """;

    private const string DepthSql = """
        WITH years AS(SELECT generate_series(2023,2026) AS year), teams AS(
          SELECT t.team_season_id,s.end_year AS year FROM nba.team_seasons t JOIN nba.seasons s USING(season_id)
          WHERE s.end_year BETWEEN 2023 AND 2026), charts AS(
          SELECT c.*,t.year,v.chart_kind FROM teams t JOIN nba.team_depth_charts c USING(team_season_id)
          JOIN nba.team_depth_chart_versions v ON v.version_id=c.current_version_id),
        entries AS(SELECT c.year,c.team_season_id,e.* FROM charts c JOIN nba.team_depth_chart_entries e ON e.version_id=c.current_version_id)
        SELECT y.year,v.key,v.value::bigint FROM years y CROSS JOIN LATERAL(VALUES
          ('team_seasons',(SELECT count(*) FROM teams t WHERE t.year=y.year)),
          ('depth_teams',(SELECT count(*) FROM charts c WHERE c.year=y.year)),
          ('depth_versions',(SELECT count(*) FROM teams t JOIN nba.team_depth_chart_versions v USING(team_season_id) WHERE t.year=y.year)),
          ('depth_season_summary_teams',(SELECT count(*) FROM charts c WHERE c.year=y.year AND chart_kind='season_summary')),
          ('depth_current_snapshot_teams',(SELECT count(*) FROM charts c WHERE c.year=y.year AND chart_kind='current_snapshot')),
          ('depth_position_entries',(SELECT count(*) FROM entries e WHERE e.year=y.year)),
          ('depth_distinct_team_players',(SELECT count(*) FROM (SELECT DISTINCT team_season_id,player_id FROM entries e WHERE e.year=y.year) p)),
          ('depth_layout_entries',(SELECT count(*) FROM charts c JOIN nba.team_depth_chart_layout_entries e
            ON e.revision_id=c.current_layout_revision_id WHERE c.year=y.year))
        ) v(key,value) ORDER BY y.year,v.key
        """;
}
