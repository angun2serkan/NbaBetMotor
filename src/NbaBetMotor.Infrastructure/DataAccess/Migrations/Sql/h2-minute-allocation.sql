-- Forecasts are committed with document and actual both null. Only the later,
-- atomic scoring/publication transaction sets the report document.
CREATE TABLE ml.h2_allocation_reports (
    id uuid PRIMARY KEY,
    source_run_id uuid NOT NULL REFERENCES ml.h2_comparison_runs(id),
    title text NOT NULL CHECK (length(trim(title)) > 0),
    created_at timestamptz NOT NULL DEFAULT now(),
    document jsonb CHECK (jsonb_typeof(document) = 'object')
);
CREATE INDEX h2_allocation_publication_order ON ml.h2_allocation_reports(created_at DESC,id DESC)
    WHERE document IS NOT NULL;

CREATE TABLE ml.h2_allocation_rows (
    report_id uuid NOT NULL REFERENCES ml.h2_allocation_reports(id),
    season int NOT NULL CHECK (season IN (2023,2024,2025,2026)),
    day date NOT NULL, game_id bigint NOT NULL, team_id bigint NOT NULL, team_name text,
    player_id bigint NOT NULL, player_name text,
    player_group text NOT NULL CHECK (player_group IN ('starter','bench_played','bench_zero','unknown')),
    h1 int CHECK (h1 BETWEEN 0 AND 1440), actual int CHECK (actual BETWEEN 0 AND 1440),
    history_games int NOT NULL CHECK (history_games >= 0),
    b0_source text NOT NULL, b1_source text NOT NULL, b2_source text NOT NULL,
    raw jsonb NOT NULL CHECK (jsonb_typeof(raw) = 'object'),
    allocated jsonb NOT NULL CHECK (jsonb_typeof(allocated) = 'object'),
    is_common boolean NOT NULL, reference_team boolean NOT NULL, team_status text NOT NULL,
    PRIMARY KEY (report_id,game_id,team_id,player_id)
);
CREATE INDEX h2_allocation_rows_page ON ml.h2_allocation_rows(report_id,day,game_id,team_id,player_id);

CREATE TABLE ml.h2_allocation_slices (
    report_id uuid NOT NULL REFERENCES ml.h2_allocation_reports(id),
    season int NOT NULL CHECK (season IN (0,2023,2024,2025,2026)),
    player_group text NOT NULL CHECK (player_group IN ('all','starter','bench_played','bench_zero','unknown')),
    metrics jsonb NOT NULL CHECK (jsonb_typeof(metrics) = 'object'),
    PRIMARY KEY (report_id,season,player_group)
);
