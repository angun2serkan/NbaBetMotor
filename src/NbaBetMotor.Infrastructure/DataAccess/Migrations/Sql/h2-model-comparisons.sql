CREATE TABLE ml.h2_comparison_runs (
    id uuid PRIMARY KEY, idempotency_key text NOT NULL UNIQUE, title text NOT NULL,
    status text NOT NULL CHECK(status IN ('queued','running','completed','failed')),
    created_at timestamptz NOT NULL DEFAULT now(), completed_at timestamptz, error text,
    settings jsonb NOT NULL, requested_settings jsonb NOT NULL DEFAULT '{}',
    source_run_id uuid NOT NULL REFERENCES ml.h2_performance_runs(id)
);
CREATE TABLE ml.h2_comparison_days (
    run_id uuid NOT NULL REFERENCES ml.h2_comparison_runs(id), step text NOT NULL, model text NOT NULL,
    season int NOT NULL, day date NOT NULL, training_ms bigint NOT NULL,
    PRIMARY KEY(run_id,step,model,day)
);
CREATE TABLE ml.h2_comparison_rows (
    run_id uuid NOT NULL REFERENCES ml.h2_comparison_runs(id), step text NOT NULL, model text NOT NULL,
    season int NOT NULL, day date NOT NULL, game_id bigint NOT NULL, team_id bigint NOT NULL,
    player_id bigint NOT NULL, player_name text, player_group text NOT NULL, margin int,
    h1 int, actual int, ref04 double precision, ref05 double precision, predictions jsonb NOT NULL,
    PRIMARY KEY(run_id,step,model,game_id,player_id)
);
CREATE TABLE ml.h2_comparison_reports (
    id uuid PRIMARY KEY, run_id uuid NOT NULL REFERENCES ml.h2_comparison_runs(id),
    step text, model text, variant text, title text NOT NULL, created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX h2_comparison_report_order ON ml.h2_comparison_reports(created_at DESC,id DESC);
CREATE INDEX h2_comparison_filtered ON ml.h2_comparison_rows(run_id,step,season,game_id,player_id);
CREATE TABLE ml.h2_comparison_cells (
    run_id uuid NOT NULL REFERENCES ml.h2_comparison_runs(id), step text NOT NULL, variant text NOT NULL,
    season int NOT NULL, player_group text NOT NULL, band text NOT NULL, side text NOT NULL,
    metrics jsonb NOT NULL, PRIMARY KEY(run_id,step,variant,season,player_group,band,side)
);
