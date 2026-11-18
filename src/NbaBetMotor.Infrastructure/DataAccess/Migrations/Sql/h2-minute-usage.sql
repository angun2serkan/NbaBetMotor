CREATE TABLE ml.h2_usage_runs (
    id uuid PRIMARY KEY,
    settings jsonb NOT NULL CHECK (jsonb_typeof(settings)='object'),
    status text NOT NULL CHECK (status IN ('queued','running','failed','completed')),
    completed_units integer NOT NULL DEFAULT 0 CHECK (completed_units>=0),
    total_units integer NOT NULL CHECK (total_units>0 AND completed_units<=total_units),
    unit_label text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CHECK (status<>'completed' OR completed_units=total_units)
);
CREATE TABLE ml.h2_usage_reports (
    id uuid PRIMARY KEY REFERENCES ml.h2_usage_runs(id),
    title text NOT NULL CHECK (length(trim(title))>0),
    created_at timestamptz NOT NULL DEFAULT now(),
    document jsonb CHECK (jsonb_typeof(document)='object')
);
CREATE TABLE ml.h2_usage_rows (
    run_id uuid NOT NULL REFERENCES ml.h2_usage_runs(id),
    row_id integer NOT NULL CHECK (row_id>=0),
    game_id bigint NOT NULL,
    team_id bigint NOT NULL,
    player_id bigint NOT NULL,
    season integer NOT NULL CHECK (season IN (2023,2024,2025,2026)),
    day date NOT NULL,
    actual integer NOT NULL CHECK (actual BETWEEN 0 AND 1440),
    h1 integer CHECK (h1 BETWEEN 0 AND 1440),
    margin integer,
    depth_first boolean,
    starter boolean,
    ahead_absent boolean,
    player_name text,
    team_name text,
    PRIMARY KEY(run_id,row_id),
    UNIQUE(run_id,game_id,team_id,player_id)
);
CREATE INDEX h2_usage_row_filter ON ml.h2_usage_rows(run_id,season,team_id,day,row_id);
CREATE TABLE ml.h2_usage_windows (
    run_id uuid NOT NULL,
    row_id integer NOT NULL,
    history_window integer NOT NULL CHECK (history_window IN (0,5,10,20)),
    past_count integer NOT NULL CHECK (past_count>=0),
    past_total_seconds bigint NOT NULL CHECK (past_total_seconds>=0),
    past_avg_seconds numeric CHECK (past_avg_seconds BETWEEN 0 AND 2880),
    usage_rank integer CHECK (usage_rank>=1),
    last_observed_day date,
    PRIMARY KEY(run_id,row_id,history_window),
    FOREIGN KEY(run_id,row_id) REFERENCES ml.h2_usage_rows(run_id,row_id),
    CHECK ((past_count=0 AND past_avg_seconds IS NULL AND usage_rank IS NULL) OR
           (past_count>0 AND past_avg_seconds IS NOT NULL AND usage_rank IS NOT NULL))
);
CREATE INDEX h2_usage_window_filter ON ml.h2_usage_windows(run_id,history_window,row_id);
CREATE TABLE ml.h2_usage_sources (
    run_id uuid NOT NULL REFERENCES ml.h2_usage_runs(id),
    source_id integer NOT NULL CHECK (source_id>0),
    key text NOT NULL,
    study text NOT NULL,
    model text NOT NULL,
    variant text NOT NULL,
    label text NOT NULL,
    source_report_id uuid,
    metadata jsonb NOT NULL CHECK (jsonb_typeof(metadata)='object'),
    PRIMARY KEY(run_id,source_id),
    UNIQUE(run_id,key)
);
CREATE TABLE ml.h2_usage_forecasts (
    run_id uuid NOT NULL,
    source_id integer NOT NULL,
    row_id integer NOT NULL,
    raw numeric CHECK (raw BETWEEN 0 AND 1440),
    allocated integer CHECK (allocated BETWEEN 0 AND 1440),
    fallback boolean NOT NULL,
    PRIMARY KEY(run_id,source_id,row_id),
    FOREIGN KEY(run_id,source_id) REFERENCES ml.h2_usage_sources(run_id,source_id),
    FOREIGN KEY(run_id,row_id) REFERENCES ml.h2_usage_rows(run_id,row_id)
);
CREATE VIEW ml.h2_published_usage_reports AS
SELECT p.* FROM ml.h2_usage_reports p JOIN ml.h2_usage_runs r ON r.id=p.id
WHERE r.status='completed' AND p.document IS NOT NULL;
