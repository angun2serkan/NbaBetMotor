-- Proposed NBA regular-season warehouse. PostgreSQL.
-- Fresh installation only; existing databases use database/migrations/002_scrape_game_tracking.sql.
-- Install tables first, then views.sql. Source totals and periods are separate scopes.

CREATE SCHEMA IF NOT EXISTS nba;
SET LOCAL search_path = nba, public;

CREATE DOMAIN stat_count AS integer CHECK (VALUE >= 0);
CREATE DOMAIN stat_ratio AS numeric(12, 6) CHECK (VALUE BETWEEN 0 AND 1);
-- Some estimated percentages (e.g. TS%) can exceed 100%; no upper bound here.
CREATE DOMAIN nonnegative_numeric AS numeric(14, 6) CHECK (VALUE >= 0);

CREATE TABLE seasons (
    season_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    start_year smallint NOT NULL,
    end_year smallint NOT NULL UNIQUE,
    label text NOT NULL UNIQUE,
    regular_season_start date,
    regular_season_end date,
    CHECK (end_year = start_year + 1),
    CHECK (regular_season_end >= regular_season_start)
);

-- A stable historical organization, independent of its seasonal city/name/code.
CREATE TABLE franchises (
    franchise_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    name text NOT NULL
);

CREATE TABLE team_seasons (
    team_season_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    season_id bigint NOT NULL REFERENCES seasons,
    franchise_id bigint NOT NULL REFERENCES franchises,
    bref_code text NOT NULL,
    name text NOT NULL,
    city text,
    conference text,
    division text,
    source_url text,
    UNIQUE (season_id, franchise_id),
    UNIQUE (season_id, bref_code),
    UNIQUE (season_id, team_season_id)
);

CREATE TABLE players (
    player_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    bref_player_id text NOT NULL UNIQUE,
    full_name text NOT NULL,
    birth_date date,
    height_cm numeric(6, 2),
    listed_weight_kg numeric(6, 2),
    shoots text CHECK (shoots IN ('right', 'left', 'unknown')),
    source_url text,
    CHECK (height_cm > 0),
    CHECK (listed_weight_kg > 0)
);

CREATE TABLE venues (
    venue_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    name text NOT NULL,
    city text,
    country_code char(2),
    timezone_name text
);

CREATE TABLE games (
    game_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    season_id bigint NOT NULL REFERENCES seasons,
    -- Nullable until a boxscore link exists; never derive internal identity from date.
    bref_game_id text UNIQUE,
    source_url text,
    -- Source schedule date, not a date cast from UTC/Istanbul time.
    game_date date NOT NULL,
    scheduled_start_at timestamptz,
    source_start_time_text text,
    source_start_timezone text,
    status text NOT NULL DEFAULT 'scheduled'
        CHECK (status IN ('scheduled', 'postponed', 'in_progress', 'final', 'cancelled')),
    -- Unknown games stay out of all regular-season analytics until classified.
    game_type text NOT NULL DEFAULT 'unknown'
        CHECK (game_type IN ('regular_season', 'preseason', 'play_in', 'playoffs',
                            'nba_cup_final', 'unknown')),
    counts_toward_regular_season boolean NOT NULL DEFAULT false,
    neutral_site boolean NOT NULL DEFAULT false,
    venue_id bigint REFERENCES venues,
    attendance stat_count,
    -- Schedule LOG is real elapsed game time, distinct from court minutes.
    elapsed_seconds stat_count,
    overtime_count stat_count,
    notes text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    UNIQUE (game_id, season_id),
    CHECK (counts_toward_regular_season = (game_type = 'regular_season')),
    CHECK (bref_game_id IS NULL OR bref_game_id ~ '^[0-9]{9}[A-Z]{3}$')
);

CREATE TABLE game_teams (
    game_id bigint NOT NULL,
    season_id bigint NOT NULL,
    team_season_id bigint NOT NULL,
    side text NOT NULL CHECK (side IN ('home', 'away')),
    reported_score stat_count,
    schedule_snapshot_id bigint,
    PRIMARY KEY (game_id, team_season_id),
    UNIQUE (game_id, side),
    FOREIGN KEY (game_id, season_id) REFERENCES games (game_id, season_id),
    FOREIGN KEY (season_id, team_season_id)
        REFERENCES team_seasons (season_id, team_season_id)
    -- Max two distinct participants is enforced here; exactly two is checked at load.
);

-- Scope 0 is the SOURCE full-game total, a virtual summary rather than a period.
-- 1..4 = Q1..Q4; 5 = OT1; 6 = OT2; arbitrary further overtime scopes supported.
-- H1/H2 are deliberately excluded: derive them from Q1+Q2 and Q3+Q4.
CREATE TABLE game_scopes (
    game_id bigint NOT NULL REFERENCES games,
    scope_no smallint NOT NULL CHECK (scope_no >= 0),
    label text GENERATED ALWAYS AS (
        CASE WHEN scope_no = 0 THEN 'GAME'
             WHEN scope_no <= 4 THEN 'Q' || scope_no::text
             ELSE 'OT' || (scope_no - 4)::text END
    ) STORED,
    duration_seconds stat_count,
    PRIMARY KEY (game_id, scope_no),
    CHECK (duration_seconds IS NULL OR
           (scope_no = 0 AND duration_seconds >= 2880
                         AND (duration_seconds - 2880) % 300 = 0) OR
           (scope_no BETWEEN 1 AND 4 AND duration_seconds = 720) OR
           (scope_no >= 5 AND duration_seconds = 300))
);

CREATE TABLE game_players (
    game_id bigint NOT NULL,
    player_id bigint NOT NULL REFERENCES players,
    team_season_id bigint NOT NULL,
    participation_status text NOT NULL
        CHECK (participation_status IN ('played', 'dnp', 'dnd', 'inactive', 'unknown')),
    status_raw text,
    is_starter boolean,
    PRIMARY KEY (game_id, player_id),
    UNIQUE (game_id, team_season_id, player_id),
    FOREIGN KEY (game_id, team_season_id) REFERENCES game_teams
    -- No fixed player->team FK: a trade changes the team for future games only.
);

CREATE TABLE scrape_runs (
    season_end_year smallint REFERENCES seasons (end_year),
    from_date date,
    to_date date,
    force_refresh boolean NOT NULL DEFAULT false,
    target_game_keys text[],
    parent_run_id bigint REFERENCES scrape_runs,
    history_inferred boolean NOT NULL DEFAULT false,
    run_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    mode text NOT NULL CHECK (mode IN ('historical', 'daily', 'manual')),
    started_at timestamptz NOT NULL DEFAULT now(),
    finished_at timestamptz,
    status text NOT NULL DEFAULT 'running'
        CHECK (status IN ('running', 'succeeded', 'partial', 'failed')),
    parser_version text NOT NULL,
    error_text text,
    CHECK (finished_at >= started_at)
);

-- Immutable evidence for re-parsing, corrections and provenance.
-- Store raw HTML outside the relational facts, at a retained local/object-store path.
CREATE TABLE source_snapshots (
    snapshot_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    run_id bigint NOT NULL REFERENCES scrape_runs,
    url text NOT NULL,
    fetched_at timestamptz NOT NULL DEFAULT now(),
    http_status smallint CHECK (http_status BETWEEN 100 AND 599),
    body_sha256 text CHECK (body_sha256 ~ '^[a-f0-9]{64}$'),
    raw_html_path text,
    parser_version text NOT NULL,
    error_text text
);

ALTER TABLE game_teams ADD CONSTRAINT game_teams_schedule_snapshot_fk
    FOREIGN KEY (schedule_snapshot_id) REFERENCES source_snapshots (snapshot_id);

CREATE TABLE IF NOT EXISTS nba.scrape_run_games (
    run_id bigint NOT NULL REFERENCES nba.scrape_runs,
    game_key text NOT NULL,
    bref_game_id text,
    game_id bigint REFERENCES nba.games,
    game_date date NOT NULL,
    away_team text NOT NULL,
    home_team text NOT NULL,
    away_bref_code text NOT NULL,
    home_bref_code text NOT NULL,
    source_url text,
    away_score integer,
    home_score integer,
    status text NOT NULL DEFAULT 'pending' CHECK (status IN
        ('pending','processing','succeeded','already_saved','failed','interrupted','not_ready','excluded')),
    attempts integer NOT NULL DEFAULT 0 CHECK (attempts >= 0),
    source_snapshot_id bigint REFERENCES nba.source_snapshots,
    error_text text,
    started_at timestamptz,
    finished_at timestamptz,
    PRIMARY KEY (run_id, game_key),
    CHECK (away_score >= 0 AND home_score >= 0),
    CHECK (finished_at >= started_at)
);
CREATE INDEX IF NOT EXISTS scrape_run_games_status_idx ON nba.scrape_run_games (run_id, status, game_date, game_key);

-- Basic facts preserve source counts. NULL means unavailable/unknown, never zero.
-- trb is independent: older data may have total rebounds without ORB/DRB splits.
CREATE TABLE team_box_scores (
    game_id bigint NOT NULL,
    team_season_id bigint NOT NULL,
    scope_no smallint NOT NULL,
    seconds_played stat_count,
    fgm stat_count, fga stat_count,
    fg3m stat_count, fg3a stat_count,
    ftm stat_count, fta stat_count,
    orb stat_count, drb stat_count, trb stat_count,
    ast stat_count, stl stat_count, blk stat_count,
    tov stat_count, pf stat_count, pts stat_count,
    source_snapshot_id bigint NOT NULL REFERENCES source_snapshots,
    PRIMARY KEY (game_id, team_season_id, scope_no),
    FOREIGN KEY (game_id, team_season_id) REFERENCES game_teams,
    FOREIGN KEY (game_id, scope_no) REFERENCES game_scopes,
    CHECK (fgm <= fga), CHECK (fg3m <= fg3a),
    CHECK (fg3m <= fgm), CHECK (fg3a <= fga), CHECK (ftm <= fta),
    CHECK (fgm - fg3m <= fga - fg3a)
);

CREATE TABLE player_box_scores (
    game_id bigint NOT NULL,
    player_id bigint NOT NULL,
    team_season_id bigint NOT NULL,
    scope_no smallint NOT NULL,
    -- For a period: false means explicitly did not appear; NULL means unknown.
    -- Do not infer a game appearance solely from rounded MP=0:00.
    participated_in_scope boolean,
    seconds_played stat_count,
    fgm stat_count, fga stat_count,
    fg3m stat_count, fg3a stat_count,
    ftm stat_count, fta stat_count,
    orb stat_count, drb stat_count, trb stat_count,
    ast stat_count, stl stat_count, blk stat_count,
    tov stat_count, pf stat_count, pts stat_count,
    plus_minus integer,
    game_score numeric(10, 3),
    source_snapshot_id bigint NOT NULL REFERENCES source_snapshots,
    PRIMARY KEY (game_id, player_id, scope_no),
    FOREIGN KEY (game_id, team_season_id, player_id)
        REFERENCES game_players (game_id, team_season_id, player_id),
    FOREIGN KEY (game_id, scope_no) REFERENCES game_scopes,
    CHECK (fgm <= fga), CHECK (fg3m <= fg3a),
    CHECK (fg3m <= fgm), CHECK (fg3a <= fga), CHECK (ftm <= fta),
    CHECK (fgm - fg3m <= fga - fg3a)
);

-- Optional 1:1 extensions. Insert only metrics actually present in the source.
-- Ratios are normalized: source USG%=33.1 is stored as 0.331.
-- Ratings and pace remain in their original units (e.g. ORtg=110.5).
CREATE TABLE player_box_score_advanced (
    game_id bigint NOT NULL,
    player_id bigint NOT NULL,
    scope_no smallint NOT NULL,
    ts_ratio nonnegative_numeric,
    efg_ratio nonnegative_numeric,
    three_pa_rate stat_ratio,
    ft_rate nonnegative_numeric,
    orb_ratio nonnegative_numeric, drb_ratio nonnegative_numeric,
    trb_ratio nonnegative_numeric, ast_ratio nonnegative_numeric,
    stl_ratio nonnegative_numeric, blk_ratio nonnegative_numeric,
    tov_ratio nonnegative_numeric, usg_ratio nonnegative_numeric,
    offensive_rating nonnegative_numeric,
    defensive_rating nonnegative_numeric,
    bpm numeric(12, 6),
    source_snapshot_id bigint NOT NULL REFERENCES source_snapshots,
    PRIMARY KEY (game_id, player_id, scope_no),
    FOREIGN KEY (game_id, player_id, scope_no) REFERENCES player_box_scores
);

CREATE TABLE team_box_score_advanced (
    game_id bigint NOT NULL,
    team_season_id bigint NOT NULL,
    scope_no smallint NOT NULL,
    pace nonnegative_numeric,
    efg_ratio nonnegative_numeric,
    tov_ratio nonnegative_numeric,
    orb_ratio nonnegative_numeric,
    ft_per_fga nonnegative_numeric,
    offensive_rating nonnegative_numeric,
    defensive_rating nonnegative_numeric,
    possessions_estimate nonnegative_numeric,
    source_snapshot_id bigint NOT NULL REFERENCES source_snapshots,
    PRIMARY KEY (game_id, team_season_id, scope_no),
    FOREIGN KEY (game_id, team_season_id, scope_no) REFERENCES team_box_scores
);

-- Separate Line Score evidence: do not fabricate other team period stats from it.
CREATE TABLE line_scores (
    game_id bigint NOT NULL,
    team_season_id bigint NOT NULL,
    scope_no smallint NOT NULL CHECK (scope_no > 0),
    pts stat_count NOT NULL,
    source_snapshot_id bigint NOT NULL REFERENCES source_snapshots,
    PRIMARY KEY (game_id, team_season_id, scope_no),
    FOREIGN KEY (game_id, team_season_id) REFERENCES game_teams,
    FOREIGN KEY (game_id, scope_no) REFERENCES game_scopes
);

-- Coverage is measured per team+scope+dataset. A loaded line score does not mean
-- that player quarter details or advanced quarter metrics were available.
CREATE TABLE box_score_coverage (
    game_id bigint NOT NULL,
    team_season_id bigint NOT NULL,
    scope_no smallint NOT NULL,
    dataset text NOT NULL CHECK (dataset IN ('team_basic', 'player_basic',
                          'team_advanced', 'player_advanced', 'line_score')),
    state text NOT NULL DEFAULT 'pending'
        CHECK (state IN ('pending', 'available', 'unavailable', 'failed')),
    source_snapshot_id bigint REFERENCES source_snapshots,
    checked_at timestamptz,
    error_text text,
    PRIMARY KEY (game_id, team_season_id, scope_no, dataset),
    FOREIGN KEY (game_id, team_season_id) REFERENCES game_teams,
    FOREIGN KEY (game_id, scope_no) REFERENCES game_scopes,
    CHECK (dataset <> 'line_score' OR scope_no > 0),
    CHECK (state <> 'available' OR source_snapshot_id IS NOT NULL)
);

CREATE INDEX games_season_date_idx ON games (season_id, game_date);
CREATE INDEX games_refresh_idx ON games (status, game_date);
CREATE INDEX game_teams_season_team_idx ON game_teams (team_season_id, game_id);
CREATE INDEX game_players_player_idx ON game_players (player_id, game_id);
CREATE INDEX player_box_scores_player_scope_idx
    ON player_box_scores (player_id, scope_no, game_id);
CREATE INDEX team_box_scores_team_scope_idx
    ON team_box_scores (team_season_id, scope_no, game_id);
CREATE INDEX source_snapshots_url_time_idx ON source_snapshots (url, fetched_at DESC);
CREATE INDEX coverage_pending_idx ON box_score_coverage (state, game_id)
    WHERE state IN ('pending', 'failed');

-- Loading contract (to be implemented with the scraper, not by this design):
-- * Keep one game_id when a fixture is postponed; update its schedule/source link.
-- * A final game must have exactly two game_teams and the matching expected scopes.
-- * Keep DNP/DND/inactive rows in game_players, not zero-filled game totals.
-- * Load a game's facts + coverage atomically after validation. Do not expose half
--   of an updated page while replacing the other half.
-- * ON CONFLICT on the declared PKs updates facts instead of duplicating them.
-- * A successful complete reparse replaces its dataset and removes obsolete rows;
--   a fetch/parse failure must not erase the last successful facts.
-- * Absence of a player's period row does not prove a zero or non-appearance.
-- * Never add scope 0 to scope 1..n when aggregating a season.
-- * Preserve old source_snapshots even when current facts are corrected.

-- Apply once to an existing nba_bet_motor database; safe to run again.
-- Keeps existing games and facts intact. The API backfills retained legacy schedules without source requests.

ALTER TABLE nba.scrape_runs
    ADD COLUMN IF NOT EXISTS season_end_year smallint REFERENCES nba.seasons (end_year),
    ADD COLUMN IF NOT EXISTS from_date date,
    ADD COLUMN IF NOT EXISTS to_date date,
    ADD COLUMN IF NOT EXISTS force_refresh boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS target_game_keys text[],
    ADD COLUMN IF NOT EXISTS parent_run_id bigint REFERENCES nba.scrape_runs,
    ADD COLUMN IF NOT EXISTS history_inferred boolean NOT NULL DEFAULT false;
CREATE TABLE IF NOT EXISTS nba.scrape_run_games (
    run_id bigint NOT NULL REFERENCES nba.scrape_runs,
    game_key text NOT NULL,
    bref_game_id text,
    game_id bigint REFERENCES nba.games,
    game_date date NOT NULL,
    away_team text NOT NULL,
    home_team text NOT NULL,
    away_bref_code text NOT NULL,
    home_bref_code text NOT NULL,
    source_url text,
    away_score integer,
    home_score integer,
    status text NOT NULL DEFAULT 'pending' CHECK (status IN
        ('pending','processing','succeeded','already_saved','failed','interrupted','not_ready','excluded')),
    attempts integer NOT NULL DEFAULT 0 CHECK (attempts >= 0),
    source_snapshot_id bigint REFERENCES nba.source_snapshots,
    error_text text,
    started_at timestamptz,
    finished_at timestamptz,
    PRIMARY KEY (run_id, game_key),
    CHECK (away_score >= 0 AND home_score >= 0),
    CHECK (finished_at >= started_at)
);
CREATE INDEX IF NOT EXISTS scrape_run_games_status_idx ON nba.scrape_run_games (run_id, status, game_date, game_key);

-- Proposed PostgreSQL analytics views; install tables.sql first.
-- All percentages below are ratios (0.5 means 50%).
-- Schedule views include future games. Statistical views use only FINAL,
-- explicitly classified regular-season games.
-- A NULL count is unknown, not zero. Strict season SUMs return NULL if ANY
-- contributing game lacks the field. See the row counts and v_scrape_gaps.

SET LOCAL search_path = nba, public;

CREATE VIEW v_regular_season_games AS
SELECT g.*, s.start_year, s.end_year, s.label,
       ht.team_season_id AS home_team_season_id,
       ht.reported_score AS home_reported_score,
       h.name AS home_team_name, h.bref_code AS home_team_code,
       at.team_season_id AS away_team_season_id,
       at.reported_score AS away_reported_score,
       a.name AS away_team_name, a.bref_code AS away_team_code,
       v.name AS venue_name, v.city AS venue_city
FROM games g
JOIN seasons s ON s.season_id = g.season_id
LEFT JOIN game_teams ht ON ht.game_id = g.game_id AND ht.side = 'home'
LEFT JOIN team_seasons h ON h.team_season_id = ht.team_season_id
LEFT JOIN game_teams at ON at.game_id = g.game_id AND at.side = 'away'
LEFT JOIN team_seasons a ON a.team_season_id = at.team_season_id
LEFT JOIN venues v ON v.venue_id = g.venue_id
WHERE g.game_type = 'regular_season' AND g.counts_toward_regular_season;

-- Line Score can establish the result without a complete basic boxscore.
-- Only accept its SUM when every expected period is present and no extras exist.
CREATE VIEW v_game_summary AS
WITH line_totals AS (
    SELECT l.game_id, l.team_season_id,
           CASE WHEN count(*) = 4 + g.overtime_count
                     AND min(l.scope_no) = 1
                     AND max(l.scope_no) = 4 + g.overtime_count
                THEN sum(l.pts) END AS pts
    FROM line_scores l
    JOIN games g ON g.game_id = l.game_id
    WHERE g.overtime_count IS NOT NULL
    GROUP BY l.game_id, l.team_season_id, g.overtime_count
), scores AS (
    SELECT r.*,
           hb.pts AS home_boxscore_pts, ab.pts AS away_boxscore_pts,
           hl.pts AS home_line_score_pts, al.pts AS away_line_score_pts,
           COALESCE(hb.pts, r.home_reported_score, hl.pts) AS home_score,
           COALESCE(ab.pts, r.away_reported_score, al.pts) AS away_score,
           CASE WHEN hb.pts IS NOT NULL THEN 'game_boxscore'
                WHEN r.home_reported_score IS NOT NULL THEN 'schedule'
                WHEN hl.pts IS NOT NULL THEN 'complete_line_score' END AS home_score_source,
           CASE WHEN ab.pts IS NOT NULL THEN 'game_boxscore'
                WHEN r.away_reported_score IS NOT NULL THEN 'schedule'
                WHEN al.pts IS NOT NULL THEN 'complete_line_score' END AS away_score_source
    FROM v_regular_season_games r
    LEFT JOIN team_box_scores hb ON hb.game_id = r.game_id
        AND hb.team_season_id = r.home_team_season_id AND hb.scope_no = 0
    LEFT JOIN team_box_scores ab ON ab.game_id = r.game_id
        AND ab.team_season_id = r.away_team_season_id AND ab.scope_no = 0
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

-- Includes DNP/DND/inactive rows for inspection; season player views filter played.
CREATE VIEW v_player_game_boxscore AS
SELECT s.season_id, s.label AS season_label, s.game_id, s.game_date,
       s.bref_game_id, s.source_url, s.overtime_count,
       gp.player_id, p.bref_player_id, p.full_name,
       gp.team_season_id, ts.name AS team_name, ts.bref_code AS team_code,
       gt.side, ot.team_season_id AS opponent_team_season_id,
       opponent.name AS opponent_name, s.neutral_site,
       gp.participation_status, gp.status_raw, gp.is_starter,
       0::smallint AS scope_no,
       b.player_id IS NOT NULL AS has_basic_boxscore,
       c.state AS basic_coverage_state, b.source_snapshot_id,
       b.seconds_played, b.fgm, b.fga, b.fg3m, b.fg3a, b.ftm, b.fta, b.orb, b.drb, b.trb, b.ast, b.stl, b.blk, b.tov, b.pf, b.pts, b.plus_minus, b.game_score,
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
    AND b.scope_no = 0
LEFT JOIN player_box_score_advanced a ON a.game_id = b.game_id
    AND a.player_id = b.player_id AND a.scope_no = b.scope_no
LEFT JOIN box_score_coverage c ON c.game_id = gp.game_id
    AND c.team_season_id = gp.team_season_id AND c.scope_no = 0 AND c.dataset = 'player_basic';

CREATE VIEW v_team_game_boxscore AS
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
       c.state AS basic_coverage_state, b.source_snapshot_id,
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
    AND b.team_season_id = gt.team_season_id AND b.scope_no = 0
LEFT JOIN team_box_score_advanced a ON a.game_id = b.game_id
    AND a.team_season_id = b.team_season_id AND a.scope_no = b.scope_no
LEFT JOIN box_score_coverage c ON c.game_id = gt.game_id
    AND c.team_season_id = gt.team_season_id AND c.scope_no = 0 AND c.dataset = 'team_basic';

-- Expected player-period rows are visible even when source details are absent.
-- participated_in_scope is the observed flag; an absent row stays NULL.
CREATE VIEW v_player_period_boxscore AS
SELECT s.season_id, s.label AS season_label, s.game_id, s.game_date,
       s.bref_game_id, s.source_url, s.overtime_count,
       gp.player_id, p.bref_player_id, p.full_name,
       gp.team_season_id, ts.name AS team_name, ts.bref_code AS team_code,
       gt.side, ot.team_season_id AS opponent_team_season_id,
       gp.participation_status, gp.is_starter,
       sc.scope_no, sc.label AS scope_label, sc.duration_seconds,
       b.player_id IS NOT NULL AS has_basic_boxscore,
       b.participated_in_scope, c.state AS basic_coverage_state, b.source_snapshot_id,
       b.seconds_played, b.fgm, b.fga, b.fg3m, b.fg3a, b.ftm, b.fta, b.orb, b.drb, b.trb, b.ast, b.stl, b.blk, b.tov, b.pf, b.pts, b.plus_minus, b.game_score,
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
JOIN game_scopes sc ON sc.game_id = gp.game_id AND sc.scope_no > 0
JOIN players p ON p.player_id = gp.player_id
JOIN team_seasons ts ON ts.team_season_id = gp.team_season_id
JOIN game_teams gt ON gt.game_id = gp.game_id AND gt.team_season_id = gp.team_season_id
JOIN game_teams ot ON ot.game_id = gp.game_id AND ot.team_season_id <> gp.team_season_id
LEFT JOIN player_box_scores b ON b.game_id = gp.game_id AND b.player_id = gp.player_id
    AND b.scope_no = sc.scope_no
LEFT JOIN player_box_score_advanced a ON a.game_id = b.game_id
    AND a.player_id = b.player_id AND a.scope_no = b.scope_no
LEFT JOIN box_score_coverage c ON c.game_id = gp.game_id
    AND c.team_season_id = gp.team_season_id AND c.scope_no = sc.scope_no
    AND c.dataset = 'player_basic';

-- All expected team periods remain visible. Line Score alone supplies score only.
CREATE VIEW v_team_period_boxscore AS
SELECT s.season_id, s.label AS season_label, s.game_id, s.game_date,
       s.bref_game_id, s.source_url, s.overtime_count,
       gt.team_season_id, ts.name AS team_name, ts.bref_code AS team_code,
       gt.side, ot.team_season_id AS opponent_team_season_id,
       sc.scope_no, sc.label AS scope_label, sc.duration_seconds,
       b.team_season_id IS NOT NULL AS has_basic_boxscore,
       ls.team_season_id IS NOT NULL AS has_line_score,
       c.state AS basic_coverage_state, lc.state AS line_score_coverage_state,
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
JOIN game_scopes sc ON sc.game_id = gt.game_id AND sc.scope_no > 0
JOIN team_seasons ts ON ts.team_season_id = gt.team_season_id
JOIN game_teams ot ON ot.game_id = gt.game_id AND ot.team_season_id <> gt.team_season_id
LEFT JOIN team_box_scores b ON b.game_id = gt.game_id
    AND b.team_season_id = gt.team_season_id AND b.scope_no = sc.scope_no
LEFT JOIN line_scores ls ON ls.game_id = gt.game_id
    AND ls.team_season_id = gt.team_season_id AND ls.scope_no = sc.scope_no
LEFT JOIN team_box_score_advanced a ON a.game_id = b.game_id
    AND a.team_season_id = b.team_season_id AND a.scope_no = b.scope_no
LEFT JOIN box_score_coverage c ON c.game_id = gt.game_id
    AND c.team_season_id = gt.team_season_id AND c.scope_no = sc.scope_no
    AND c.dataset = 'team_basic'
LEFT JOIN box_score_coverage lc ON lc.game_id = gt.game_id
    AND lc.team_season_id = gt.team_season_id AND lc.scope_no = sc.scope_no
    AND lc.dataset = 'line_score';

-- Counts are based on game_players.played, including a rounded 0:00 appearance.
CREATE VIEW v_player_season_totals AS
WITH totals AS (
    SELECT b.season_id, b.season_label, b.player_id, b.bref_player_id, b.full_name,
           count(*) AS games_played,
           count(*) FILTER (WHERE b.has_basic_boxscore) AS games_with_basic_boxscore,
           count(*) FILTER (WHERE NOT b.has_basic_boxscore) AS games_missing_basic_boxscore,
           bool_and(b.has_basic_boxscore) AS all_basic_rows_present,
           CASE WHEN count(b.is_starter) = count(*)
                THEN count(*) FILTER (WHERE b.is_starter) END AS games_started,
           CASE WHEN count(b.seconds_played) = count(*) THEN sum(b.seconds_played) END AS seconds_played,
        CASE WHEN count(b.fgm) = count(*) THEN sum(b.fgm) END AS fgm,
        CASE WHEN count(b.fga) = count(*) THEN sum(b.fga) END AS fga,
        CASE WHEN count(b.fg3m) = count(*) THEN sum(b.fg3m) END AS fg3m,
        CASE WHEN count(b.fg3a) = count(*) THEN sum(b.fg3a) END AS fg3a,
        CASE WHEN count(b.ftm) = count(*) THEN sum(b.ftm) END AS ftm,
        CASE WHEN count(b.fta) = count(*) THEN sum(b.fta) END AS fta,
        CASE WHEN count(b.orb) = count(*) THEN sum(b.orb) END AS orb,
        CASE WHEN count(b.drb) = count(*) THEN sum(b.drb) END AS drb,
        CASE WHEN count(b.trb) = count(*) THEN sum(b.trb) END AS trb,
        CASE WHEN count(b.ast) = count(*) THEN sum(b.ast) END AS ast,
        CASE WHEN count(b.stl) = count(*) THEN sum(b.stl) END AS stl,
        CASE WHEN count(b.blk) = count(*) THEN sum(b.blk) END AS blk,
        CASE WHEN count(b.tov) = count(*) THEN sum(b.tov) END AS tov,
        CASE WHEN count(b.pf) = count(*) THEN sum(b.pf) END AS pf,
        CASE WHEN count(b.pts) = count(*) THEN sum(b.pts) END AS pts,
           CASE WHEN count(b.plus_minus) = count(*) THEN sum(b.plus_minus) END AS plus_minus
    FROM v_player_game_boxscore b
    WHERE b.participation_status = 'played'
    GROUP BY b.season_id, b.season_label, b.player_id, b.bref_player_id, b.full_name
)
SELECT t.*, t.fgm::numeric / NULLIF(t.fga, 0) AS fg_pct,
       t.fg3m::numeric / NULLIF(t.fg3a, 0) AS fg3_pct,
       t.ftm::numeric / NULLIF(t.fta, 0) AS ft_pct,
       (t.fgm - t.fg3m) AS fg2m,
       (t.fga - t.fg3a) AS fg2a,
       (t.fgm - t.fg3m)::numeric / NULLIF(t.fga - t.fg3a, 0) AS fg2_pct,
       (t.fgm + 0.5 * t.fg3m)::numeric / NULLIF(t.fga, 0) AS efg_pct FROM totals t;

CREATE VIEW v_player_team_season_totals AS
WITH totals AS (
    SELECT b.season_id, b.season_label, b.player_id, b.bref_player_id, b.full_name,
           b.team_season_id, b.team_name, b.team_code,
           count(*) AS games_played,
           count(*) FILTER (WHERE b.has_basic_boxscore) AS games_with_basic_boxscore,
           count(*) FILTER (WHERE NOT b.has_basic_boxscore) AS games_missing_basic_boxscore,
           bool_and(b.has_basic_boxscore) AS all_basic_rows_present,
           CASE WHEN count(b.is_starter) = count(*)
                THEN count(*) FILTER (WHERE b.is_starter) END AS games_started,
           CASE WHEN count(b.seconds_played) = count(*) THEN sum(b.seconds_played) END AS seconds_played,
        CASE WHEN count(b.fgm) = count(*) THEN sum(b.fgm) END AS fgm,
        CASE WHEN count(b.fga) = count(*) THEN sum(b.fga) END AS fga,
        CASE WHEN count(b.fg3m) = count(*) THEN sum(b.fg3m) END AS fg3m,
        CASE WHEN count(b.fg3a) = count(*) THEN sum(b.fg3a) END AS fg3a,
        CASE WHEN count(b.ftm) = count(*) THEN sum(b.ftm) END AS ftm,
        CASE WHEN count(b.fta) = count(*) THEN sum(b.fta) END AS fta,
        CASE WHEN count(b.orb) = count(*) THEN sum(b.orb) END AS orb,
        CASE WHEN count(b.drb) = count(*) THEN sum(b.drb) END AS drb,
        CASE WHEN count(b.trb) = count(*) THEN sum(b.trb) END AS trb,
        CASE WHEN count(b.ast) = count(*) THEN sum(b.ast) END AS ast,
        CASE WHEN count(b.stl) = count(*) THEN sum(b.stl) END AS stl,
        CASE WHEN count(b.blk) = count(*) THEN sum(b.blk) END AS blk,
        CASE WHEN count(b.tov) = count(*) THEN sum(b.tov) END AS tov,
        CASE WHEN count(b.pf) = count(*) THEN sum(b.pf) END AS pf,
        CASE WHEN count(b.pts) = count(*) THEN sum(b.pts) END AS pts,
           CASE WHEN count(b.plus_minus) = count(*) THEN sum(b.plus_minus) END AS plus_minus
    FROM v_player_game_boxscore b
    WHERE b.participation_status = 'played'
    GROUP BY b.season_id, b.season_label, b.player_id, b.bref_player_id, b.full_name,
             b.team_season_id, b.team_name, b.team_code
)
SELECT t.*, t.fgm::numeric / NULLIF(t.fga, 0) AS fg_pct,
       t.fg3m::numeric / NULLIF(t.fg3a, 0) AS fg3_pct,
       t.ftm::numeric / NULLIF(t.fta, 0) AS ft_pct,
       (t.fgm - t.fg3m) AS fg2m,
       (t.fga - t.fg3a) AS fg2a,
       (t.fgm - t.fg3m)::numeric / NULLIF(t.fga - t.fg3a, 0) AS fg2_pct,
       (t.fgm + 0.5 * t.fg3m)::numeric / NULLIF(t.fga, 0) AS efg_pct FROM totals t;

CREATE VIEW v_player_season_per_game AS
SELECT t.*,
       t.seconds_played::numeric / NULLIF(t.games_played, 0) / 60 AS minutes_per_game,
       t.fgm::numeric / NULLIF(t.games_played, 0) AS fgm_per_game,
       t.fga::numeric / NULLIF(t.games_played, 0) AS fga_per_game,
       t.fg3m::numeric / NULLIF(t.games_played, 0) AS fg3m_per_game,
       t.fg3a::numeric / NULLIF(t.games_played, 0) AS fg3a_per_game,
       t.ftm::numeric / NULLIF(t.games_played, 0) AS ftm_per_game,
       t.fta::numeric / NULLIF(t.games_played, 0) AS fta_per_game,
       t.orb::numeric / NULLIF(t.games_played, 0) AS orb_per_game,
       t.drb::numeric / NULLIF(t.games_played, 0) AS drb_per_game,
       t.trb::numeric / NULLIF(t.games_played, 0) AS trb_per_game,
       t.ast::numeric / NULLIF(t.games_played, 0) AS ast_per_game,
       t.stl::numeric / NULLIF(t.games_played, 0) AS stl_per_game,
       t.blk::numeric / NULLIF(t.games_played, 0) AS blk_per_game,
       t.tov::numeric / NULLIF(t.games_played, 0) AS tov_per_game,
       t.pf::numeric / NULLIF(t.games_played, 0) AS pf_per_game,
       t.pts::numeric / NULLIF(t.games_played, 0) AS pts_per_game
FROM v_player_season_totals t;

CREATE VIEW v_team_season_stats AS
WITH totals AS (
    SELECT b.season_id, b.season_label, b.team_season_id, b.team_name, b.team_code,
           count(*) AS games_played,
           count(*) FILTER (WHERE b.has_known_final_result) AS games_with_known_result,
           count(*) FILTER (WHERE b.won IS TRUE) AS wins,
           count(*) FILTER (WHERE b.has_known_final_result AND b.won IS FALSE) AS losses,
           count(*) FILTER (WHERE b.has_basic_boxscore) AS games_with_basic_boxscore,
           count(*) FILTER (WHERE NOT b.has_basic_boxscore) AS games_missing_basic_boxscore,
           bool_and(b.has_basic_boxscore) AS all_basic_rows_present,
           CASE WHEN count(b.score) = count(*) THEN sum(b.score) END AS points_for,
           CASE WHEN count(b.opponent_score) = count(*) THEN sum(b.opponent_score) END AS points_against,
           CASE WHEN count(b.seconds_played) = count(*) THEN sum(b.seconds_played) END AS seconds_played,
        CASE WHEN count(b.fgm) = count(*) THEN sum(b.fgm) END AS fgm,
        CASE WHEN count(b.fga) = count(*) THEN sum(b.fga) END AS fga,
        CASE WHEN count(b.fg3m) = count(*) THEN sum(b.fg3m) END AS fg3m,
        CASE WHEN count(b.fg3a) = count(*) THEN sum(b.fg3a) END AS fg3a,
        CASE WHEN count(b.ftm) = count(*) THEN sum(b.ftm) END AS ftm,
        CASE WHEN count(b.fta) = count(*) THEN sum(b.fta) END AS fta,
        CASE WHEN count(b.orb) = count(*) THEN sum(b.orb) END AS orb,
        CASE WHEN count(b.drb) = count(*) THEN sum(b.drb) END AS drb,
        CASE WHEN count(b.trb) = count(*) THEN sum(b.trb) END AS trb,
        CASE WHEN count(b.ast) = count(*) THEN sum(b.ast) END AS ast,
        CASE WHEN count(b.stl) = count(*) THEN sum(b.stl) END AS stl,
        CASE WHEN count(b.blk) = count(*) THEN sum(b.blk) END AS blk,
        CASE WHEN count(b.tov) = count(*) THEN sum(b.tov) END AS tov,
        CASE WHEN count(b.pf) = count(*) THEN sum(b.pf) END AS pf,
        CASE WHEN count(b.pts) = count(*) THEN sum(b.pts) END AS pts
    FROM v_team_game_boxscore b
    GROUP BY b.season_id, b.season_label, b.team_season_id, b.team_name, b.team_code
)
SELECT t.*,
       t.wins::numeric / NULLIF(t.games_with_known_result, 0) AS win_pct_known_results,
       t.points_for::numeric / NULLIF(t.games_played, 0) AS points_for_per_game,
       t.points_against::numeric / NULLIF(t.games_played, 0) AS points_against_per_game,
       t.fgm::numeric / NULLIF(t.games_played, 0) AS fgm_per_game,
       t.fga::numeric / NULLIF(t.games_played, 0) AS fga_per_game,
       t.fg3m::numeric / NULLIF(t.games_played, 0) AS fg3m_per_game,
       t.fg3a::numeric / NULLIF(t.games_played, 0) AS fg3a_per_game,
       t.ftm::numeric / NULLIF(t.games_played, 0) AS ftm_per_game,
       t.fta::numeric / NULLIF(t.games_played, 0) AS fta_per_game,
       t.orb::numeric / NULLIF(t.games_played, 0) AS orb_per_game,
       t.drb::numeric / NULLIF(t.games_played, 0) AS drb_per_game,
       t.trb::numeric / NULLIF(t.games_played, 0) AS trb_per_game,
       t.ast::numeric / NULLIF(t.games_played, 0) AS ast_per_game,
       t.stl::numeric / NULLIF(t.games_played, 0) AS stl_per_game,
       t.blk::numeric / NULLIF(t.games_played, 0) AS blk_per_game,
       t.tov::numeric / NULLIF(t.games_played, 0) AS tov_per_game,
       t.pf::numeric / NULLIF(t.games_played, 0) AS pf_per_game,
       t.pts::numeric / NULLIF(t.games_played, 0) AS pts_per_game,
       t.fgm::numeric / NULLIF(t.fga, 0) AS fg_pct,
       t.fg3m::numeric / NULLIF(t.fg3a, 0) AS fg3_pct,
       t.ftm::numeric / NULLIF(t.fta, 0) AS ft_pct,
       (t.fgm - t.fg3m) AS fg2m,
       (t.fga - t.fg3a) AS fg2a,
       (t.fgm - t.fg3m)::numeric / NULLIF(t.fga - t.fg3a, 0) AS fg2_pct,
       (t.fgm + 0.5 * t.fg3m)::numeric / NULLIF(t.fga, 0) AS efg_pct
FROM totals t;

-- scope_no 5 aggregates OT1, scope_no 6 aggregates OT2. Each denominator is
-- conditional on that period existing; OT averages are not averages over all games.
-- Missing player rows remain unknown. Available-row averages are explicitly
-- conditional observations, while total columns require every expected row.
CREATE VIEW v_player_season_period_stats AS
WITH totals AS (
    SELECT b.season_id, b.season_label, b.player_id, b.bref_player_id, b.full_name,
           b.scope_no, b.scope_label,
           count(*) AS game_appearances_with_this_period,
           count(*) FILTER (WHERE b.has_basic_boxscore) AS boxscore_rows_available,
           count(*) FILTER (WHERE NOT b.has_basic_boxscore) AS boxscore_rows_missing,
           count(*) FILTER (WHERE b.participated_in_scope IS TRUE) AS observed_period_appearances,
           count(*) FILTER (WHERE b.participated_in_scope IS FALSE) AS observed_period_nonappearances,
           count(*) FILTER (WHERE b.participated_in_scope IS NULL) AS period_participation_unknown,
           CASE WHEN count(b.seconds_played) = count(*) THEN sum(b.seconds_played) END AS seconds_played,
        CASE WHEN count(b.fgm) = count(*) THEN sum(b.fgm) END AS fgm,
        CASE WHEN count(b.fga) = count(*) THEN sum(b.fga) END AS fga,
        CASE WHEN count(b.fg3m) = count(*) THEN sum(b.fg3m) END AS fg3m,
        CASE WHEN count(b.fg3a) = count(*) THEN sum(b.fg3a) END AS fg3a,
        CASE WHEN count(b.ftm) = count(*) THEN sum(b.ftm) END AS ftm,
        CASE WHEN count(b.fta) = count(*) THEN sum(b.fta) END AS fta,
        CASE WHEN count(b.orb) = count(*) THEN sum(b.orb) END AS orb,
        CASE WHEN count(b.drb) = count(*) THEN sum(b.drb) END AS drb,
        CASE WHEN count(b.trb) = count(*) THEN sum(b.trb) END AS trb,
        CASE WHEN count(b.ast) = count(*) THEN sum(b.ast) END AS ast,
        CASE WHEN count(b.stl) = count(*) THEN sum(b.stl) END AS stl,
        CASE WHEN count(b.blk) = count(*) THEN sum(b.blk) END AS blk,
        CASE WHEN count(b.tov) = count(*) THEN sum(b.tov) END AS tov,
        CASE WHEN count(b.pf) = count(*) THEN sum(b.pf) END AS pf,
        CASE WHEN count(b.pts) = count(*) THEN sum(b.pts) END AS pts,
           CASE WHEN count(b.pts) FILTER (WHERE b.has_basic_boxscore)
                       = count(*) FILTER (WHERE b.has_basic_boxscore)
                THEN sum(b.pts) FILTER (WHERE b.has_basic_boxscore) END AS pts_available_rows,
           CASE WHEN count(b.pts) FILTER (WHERE b.participated_in_scope IS TRUE)
                       = count(*) FILTER (WHERE b.participated_in_scope IS TRUE)
                THEN sum(b.pts) FILTER (WHERE b.participated_in_scope IS TRUE) END AS pts_observed_appearances
    FROM v_player_period_boxscore b
    WHERE b.participation_status = 'played'
    GROUP BY b.season_id, b.season_label, b.player_id, b.bref_player_id, b.full_name,
             b.scope_no, b.scope_label
)
SELECT t.*,
       t.pts::numeric / NULLIF(t.game_appearances_with_this_period, 0)
           AS pts_per_game_appearance_with_period,
       t.pts_available_rows::numeric / NULLIF(t.boxscore_rows_available, 0)
           AS pts_per_available_boxscore,
       t.pts_observed_appearances::numeric / NULLIF(t.observed_period_appearances, 0)
           AS pts_per_observed_period_appearance,
       t.fgm::numeric / NULLIF(t.fga, 0) AS fg_pct,
       t.fg3m::numeric / NULLIF(t.fg3a, 0) AS fg3_pct,
       t.ftm::numeric / NULLIF(t.fta, 0) AS ft_pct,
       (t.fgm - t.fg3m) AS fg2m,
       (t.fga - t.fg3a) AS fg2a,
       (t.fgm - t.fg3m)::numeric / NULLIF(t.fga - t.fg3a, 0) AS fg2_pct,
       (t.fgm + 0.5 * t.fg3m)::numeric / NULLIF(t.fga, 0) AS efg_pct
FROM totals t;

CREATE VIEW v_team_season_period_stats AS
WITH totals AS (
    SELECT b.season_id, b.season_label, b.team_season_id, b.team_name, b.team_code,
           b.scope_no, b.scope_label,
           count(*) AS games_with_this_period,
           count(*) FILTER (WHERE b.has_basic_boxscore) AS basic_rows_available,
           count(*) FILTER (WHERE b.has_line_score) AS line_score_rows_available,
           count(b.score) AS periods_with_known_score,
           CASE WHEN count(b.score) = count(*) THEN sum(b.score) END AS total_score,
           CASE WHEN count(b.seconds_played) = count(*) THEN sum(b.seconds_played) END AS seconds_played,
        CASE WHEN count(b.fgm) = count(*) THEN sum(b.fgm) END AS fgm,
        CASE WHEN count(b.fga) = count(*) THEN sum(b.fga) END AS fga,
        CASE WHEN count(b.fg3m) = count(*) THEN sum(b.fg3m) END AS fg3m,
        CASE WHEN count(b.fg3a) = count(*) THEN sum(b.fg3a) END AS fg3a,
        CASE WHEN count(b.ftm) = count(*) THEN sum(b.ftm) END AS ftm,
        CASE WHEN count(b.fta) = count(*) THEN sum(b.fta) END AS fta,
        CASE WHEN count(b.orb) = count(*) THEN sum(b.orb) END AS orb,
        CASE WHEN count(b.drb) = count(*) THEN sum(b.drb) END AS drb,
        CASE WHEN count(b.trb) = count(*) THEN sum(b.trb) END AS trb,
        CASE WHEN count(b.ast) = count(*) THEN sum(b.ast) END AS ast,
        CASE WHEN count(b.stl) = count(*) THEN sum(b.stl) END AS stl,
        CASE WHEN count(b.blk) = count(*) THEN sum(b.blk) END AS blk,
        CASE WHEN count(b.tov) = count(*) THEN sum(b.tov) END AS tov,
        CASE WHEN count(b.pf) = count(*) THEN sum(b.pf) END AS pf,
        CASE WHEN count(b.pts) = count(*) THEN sum(b.pts) END AS pts
    FROM v_team_period_boxscore b
    GROUP BY b.season_id, b.season_label, b.team_season_id, b.team_name, b.team_code,
             b.scope_no, b.scope_label
)
SELECT t.*,
       t.total_score::numeric / NULLIF(t.games_with_this_period, 0) AS score_per_period,
       t.pts::numeric / NULLIF(t.games_with_this_period, 0) AS boxscore_pts_per_period,
       t.fgm::numeric / NULLIF(t.fga, 0) AS fg_pct,
       t.fg3m::numeric / NULLIF(t.fg3a, 0) AS fg3_pct,
       t.ftm::numeric / NULLIF(t.fta, 0) AS ft_pct,
       (t.fgm - t.fg3m) AS fg2m,
       (t.fga - t.fg3a) AS fg2a,
       (t.fgm - t.fg3m)::numeric / NULLIF(t.fga - t.fg3a, 0) AS fg2_pct,
       (t.fgm + 0.5 * t.fg3m)::numeric / NULLIF(t.fga, 0) AS efg_pct
FROM totals t;

-- 'unavailable' documents a source limitation; retry_needed=false for that state.
-- Missing coverage is shown as 'not_checked', not silently treated as complete.
CREATE VIEW v_scrape_gaps AS
SELECT s.season_id, s.label AS season_label, s.game_id, s.game_date, s.source_url,
       gt.team_season_id, ts.name AS team_name, sc.scope_no, sc.label AS scope_label,
       d.dataset, COALESCE(c.state, 'not_checked') AS coverage_state,
       c.state IS NULL OR c.state IN ('pending', 'failed') AS retry_needed,
       c.checked_at, c.source_snapshot_id, c.error_text
FROM v_regular_season_games s
JOIN game_teams gt ON gt.game_id = s.game_id
JOIN team_seasons ts ON ts.team_season_id = gt.team_season_id
JOIN game_scopes sc ON sc.game_id = s.game_id
CROSS JOIN (VALUES ('team_basic'), ('player_basic'), ('team_advanced'),
                   ('player_advanced'), ('line_score')) AS d(dataset)
LEFT JOIN box_score_coverage c ON c.game_id = s.game_id
    AND c.team_season_id = gt.team_season_id AND c.scope_no = sc.scope_no
    AND c.dataset = d.dataset
WHERE s.status = 'final'
  AND (d.dataset <> 'line_score' OR sc.scope_no > 0)
  AND (c.state IS NULL OR c.state <> 'available');

-- Diagnostics, not universal equality constraints. Source totals are retained.
-- Raw snapshots allow investigating any discrepancy before correcting facts.
CREATE VIEW v_boxscore_validation AS
WITH period_totals AS (
    SELECT b.game_id, b.team_season_id,
           CASE WHEN count(*) = 4 + g.overtime_count
                     AND min(b.scope_no) = 1
                     AND max(b.scope_no) = 4 + g.overtime_count
                     AND count(b.pts) = count(*)
                THEN sum(b.pts) END AS pts
    FROM team_box_scores b
    JOIN games g ON g.game_id = b.game_id
    WHERE b.scope_no > 0 AND g.overtime_count IS NOT NULL
    GROUP BY b.game_id, b.team_season_id, g.overtime_count
), player_totals AS (
    SELECT b.game_id, b.team_season_id, b.scope_no,
           CASE WHEN count(b.pts) = count(*) THEN sum(b.pts) END AS pts
    FROM player_box_scores b
    JOIN game_players gp ON gp.game_id = b.game_id AND gp.player_id = b.player_id
    WHERE gp.participation_status = 'played'
    GROUP BY b.game_id, b.team_season_id, b.scope_no
), player_period_totals AS (
    SELECT b.game_id, b.player_id, b.team_season_id,
           CASE WHEN count(*) = 4 + g.overtime_count
                     AND min(b.scope_no) = 1
                     AND max(b.scope_no) = 4 + g.overtime_count
                     AND count(b.pts) = count(*)
                THEN sum(b.pts) END AS pts
    FROM player_box_scores b
    JOIN games g ON g.game_id = b.game_id
    WHERE b.scope_no > 0 AND g.overtime_count IS NOT NULL
    GROUP BY b.game_id, b.player_id, b.team_season_id, g.overtime_count
), issues AS (
    SELECT s.game_id, NULL::bigint AS team_season_id, NULL::bigint AS player_id,
           NULL::smallint AS scope_no, 'game_participant_count'::text AS issue_code,
           2::numeric AS expected_value, count(gt.team_season_id)::numeric AS observed_value,
           'A final game must have exactly two distinct participants.'::text AS details
    FROM v_regular_season_games s
    LEFT JOIN game_teams gt ON gt.game_id = s.game_id
    WHERE s.status = 'final'
    GROUP BY s.game_id HAVING count(gt.team_season_id) <> 2

    UNION ALL
    SELECT s.game_id, NULL::bigint, NULL::bigint, NULL::smallint,
           'period_scope_count', (4 + s.overtime_count)::numeric,
           count(sc.scope_no)::numeric,
           'Expected Q1-Q4 plus the known number of overtime periods.'
    FROM v_regular_season_games s
    LEFT JOIN game_scopes sc ON sc.game_id = s.game_id AND sc.scope_no > 0
    WHERE s.status = 'final' AND s.overtime_count IS NOT NULL
    GROUP BY s.game_id, s.overtime_count
    HAVING count(sc.scope_no) <> 4 + s.overtime_count
        OR min(sc.scope_no) <> 1 OR max(sc.scope_no) <> 4 + s.overtime_count

    UNION ALL
    SELECT s.game_id, NULL::bigint, NULL::bigint, 0::smallint,
           'game_scope_missing', 1::numeric, 0::numeric,
           'A final game requires source total scope 0.'
    FROM v_regular_season_games s
    WHERE s.status = 'final'
      AND NOT EXISTS (SELECT 1 FROM game_scopes sc WHERE sc.game_id = s.game_id AND sc.scope_no = 0)

    UNION ALL
    SELECT s.game_id, NULL::bigint, NULL::bigint, 0::smallint,
           'final_tied_score', NULL::numeric, s.home_score::numeric,
           'A final NBA game cannot have equal scores.'
    FROM v_game_summary s
    WHERE s.status = 'final' AND s.home_score = s.away_score

    UNION ALL
    SELECT s.game_id, NULL::bigint, NULL::bigint, NULL::smallint,
           'final_overtime_count_unknown', NULL::numeric, NULL::numeric,
           'Overtime count is needed to establish expected period coverage.'
    FROM v_regular_season_games s
    WHERE s.status = 'final' AND s.overtime_count IS NULL

    UNION ALL
    SELECT s.game_id, NULL::bigint, NULL::bigint, 0::smallint,
           'final_result_unknown', NULL::numeric, NULL::numeric,
           'At least one final score is still unknown.'
    FROM v_game_summary s
    WHERE s.status = 'final' AND (s.home_score IS NULL OR s.away_score IS NULL)

    UNION ALL
    SELECT gp.game_id, gp.team_season_id, gp.player_id, 0::smallint,
           'played_game_total_missing', 1::numeric, 0::numeric,
           'Known game appearance lacks its source full-game basic row.'
    FROM game_players gp
    WHERE gp.participation_status = 'played'
      AND NOT EXISTS (SELECT 1 FROM player_box_scores b
          WHERE b.game_id = gp.game_id AND b.player_id = gp.player_id AND b.scope_no = 0)

    UNION ALL
    SELECT b.game_id, b.team_season_id, b.player_id, 0::smallint,
           'player_period_points_vs_game_total', b.pts::numeric, p.pts::numeric,
           'Complete known player period points differ from source Game total.'
    FROM player_box_scores b
    JOIN player_period_totals p USING (game_id, player_id, team_season_id)
    WHERE b.scope_no = 0 AND b.pts <> p.pts

    UNION ALL
    SELECT b.game_id, b.team_season_id, NULL::bigint, b.scope_no,
           'line_score_vs_period_boxscore', l.pts::numeric, b.pts::numeric,
           'Source Line Score points differ from the source period boxscore.'
    FROM team_box_scores b
    JOIN line_scores l USING (game_id, team_season_id, scope_no)
    WHERE l.pts <> b.pts

    UNION ALL
    SELECT b.game_id, b.team_season_id, NULL::bigint, 0::smallint,
           'period_points_vs_game_total', b.pts::numeric, p.pts::numeric,
           'Complete source team period points differ from source Game total.'
    FROM team_box_scores b
    JOIN period_totals p USING (game_id, team_season_id)
    WHERE b.scope_no = 0 AND b.pts <> p.pts

    UNION ALL
    SELECT s.game_id, s.home_team_season_id, NULL::bigint, 0::smallint,
           'home_line_total_vs_game_total', s.home_boxscore_pts::numeric, s.home_line_score_pts::numeric,
           'Complete Line Score differs from source Game total.'
    FROM v_game_summary s
    WHERE s.status = 'final' AND s.home_boxscore_pts <> s.home_line_score_pts

    UNION ALL
    SELECT s.game_id, s.away_team_season_id, NULL::bigint, 0::smallint,
           'away_line_total_vs_game_total', s.away_boxscore_pts::numeric, s.away_line_score_pts::numeric,
           'Complete Line Score differs from source Game total.'
    FROM v_game_summary s
    WHERE s.status = 'final' AND s.away_boxscore_pts <> s.away_line_score_pts

    UNION ALL
    SELECT s.game_id, s.home_team_season_id, NULL::bigint, 0::smallint,
           'home_schedule_score_vs_game_total', s.home_boxscore_pts::numeric, s.home_reported_score::numeric,
           'Schedule PTS differs from source Game total.'
    FROM v_game_summary s
    WHERE s.status = 'final' AND s.home_boxscore_pts <> s.home_reported_score

    UNION ALL
    SELECT s.game_id, s.away_team_season_id, NULL::bigint, 0::smallint,
           'away_schedule_score_vs_game_total', s.away_boxscore_pts::numeric, s.away_reported_score::numeric,
           'Schedule PTS differs from source Game total.'
    FROM v_game_summary s
    WHERE s.status = 'final' AND s.away_boxscore_pts <> s.away_reported_score

    UNION ALL
    SELECT b.game_id, b.team_season_id, NULL::bigint, b.scope_no,
           'player_points_vs_team_points', b.pts::numeric, p.pts::numeric,
           'Player points differ from team points where player dataset is marked available.'
    FROM team_box_scores b
    JOIN player_totals p USING (game_id, team_season_id, scope_no)
    JOIN box_score_coverage c USING (game_id, team_season_id, scope_no)
    WHERE c.dataset = 'player_basic' AND c.state = 'available' AND b.pts <> p.pts

    UNION ALL
    SELECT b.game_id, b.team_season_id, NULL::bigint, b.scope_no,
           'team_points_arithmetic', (2 * b.fgm + b.fg3m + b.ftm)::numeric, b.pts::numeric,
           'Expected points = 2*FG + 3P + FT when all source fields are known.'
    FROM team_box_scores b WHERE b.pts <> 2 * b.fgm + b.fg3m + b.ftm

    UNION ALL
    SELECT b.game_id, b.team_season_id, b.player_id, b.scope_no,
           'player_points_arithmetic', (2 * b.fgm + b.fg3m + b.ftm)::numeric, b.pts::numeric,
           'Expected points = 2*FG + 3P + FT when all source fields are known.'
    FROM player_box_scores b WHERE b.pts <> 2 * b.fgm + b.fg3m + b.ftm

    UNION ALL
    SELECT b.game_id, b.team_season_id, NULL::bigint, b.scope_no,
           'team_court_time', (5 * sc.duration_seconds)::numeric, b.seconds_played::numeric,
           'Team MP represents five players across the scope clock duration.'
    FROM team_box_scores b JOIN game_scopes sc USING (game_id, scope_no)
    WHERE b.seconds_played <> 5 * sc.duration_seconds

    UNION ALL
    SELECT c.game_id, c.team_season_id, NULL::bigint, c.scope_no,
           'available_team_basic_without_row', 1::numeric, 0::numeric,
           'Coverage says available but its team basic fact row is absent.'
    FROM box_score_coverage c
    WHERE c.dataset = 'team_basic' AND c.state = 'available'
      AND NOT EXISTS (SELECT 1 FROM team_box_scores b WHERE b.game_id = c.game_id
          AND b.team_season_id = c.team_season_id AND b.scope_no = c.scope_no)
)
SELECT i.*
FROM issues i
JOIN v_regular_season_games s ON s.game_id = i.game_id AND s.status = 'final';

