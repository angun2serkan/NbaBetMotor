CREATE TABLE ml.h2_ablation_runs (
    id uuid PRIMARY KEY,
    source_allocation_id uuid NOT NULL REFERENCES ml.h2_allocation_reports(id),
    settings jsonb NOT NULL CHECK (jsonb_typeof(settings) = 'object'),
    status text NOT NULL CHECK (status IN ('queued','running','failed','completed')),
    completed_units integer NOT NULL DEFAULT 0 CHECK (completed_units >= 0),
    total_units integer NOT NULL CHECK (total_units > 0 AND completed_units <= total_units),
    unit_label text NOT NULL CHECK (length(trim(unit_label)) > 0),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CHECK (status <> 'completed' OR completed_units = total_units),
    UNIQUE (id,source_allocation_id)
);

CREATE TABLE ml.h2_ablation_days (
    run_id uuid NOT NULL REFERENCES ml.h2_ablation_runs(id),
    season integer NOT NULL CHECK (season IN (2023,2024,2025,2026)),
    model text NOT NULL CHECK (model IN ('ridge','random_forest','catboost','ebm')),
    variant text NOT NULL CHECK (length(trim(variant)) > 0),
    day date NOT NULL,
    training_count integer NOT NULL CHECK (training_count >= 0),
    player_count integer NOT NULL CHECK (player_count > 0),
    forecast_payload bytea NOT NULL CHECK (octet_length(forecast_payload) > 0),
    PRIMARY KEY (run_id,season,model,variant,day)
);

CREATE TABLE ml.h2_ablation_reports (
    id uuid PRIMARY KEY,
    source_allocation_id uuid NOT NULL,
    title text NOT NULL CHECK (length(trim(title)) > 0),
    created_at timestamptz NOT NULL DEFAULT now(),
    document jsonb NOT NULL CHECK (jsonb_typeof(document) = 'object'),
    FOREIGN KEY (id,source_allocation_id) REFERENCES ml.h2_ablation_runs(id,source_allocation_id)
);

CREATE TABLE ml.h2_ablation_slices (
    report_id uuid NOT NULL REFERENCES ml.h2_ablation_reports(id),
    season integer NOT NULL CHECK (season IN (0,2023,2024,2025,2026)),
    player_group text NOT NULL CHECK (player_group IN ('all','starter','bench_played','bench_zero','unknown')),
    metrics jsonb NOT NULL CHECK (jsonb_typeof(metrics) = 'object'),
    PRIMARY KEY (report_id,season,player_group)
);

CREATE VIEW ml.h2_published_ablation_reports AS
SELECT p.* FROM ml.h2_ablation_reports p JOIN ml.h2_ablation_runs r ON r.id = p.id
WHERE r.status = 'completed';
