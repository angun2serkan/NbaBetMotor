CREATE TABLE ml.h2_hurdle_runs (
    id uuid PRIMARY KEY,
    source_tuning_id uuid NOT NULL REFERENCES ml.h2_tuning_runs(id),
    source_usage_id uuid NOT NULL REFERENCES ml.h2_usage_runs(id),
    settings jsonb NOT NULL CHECK (jsonb_typeof(settings)='object'),
    status text NOT NULL CHECK (status IN ('queued','running','failed','completed')),
    completed_units integer NOT NULL DEFAULT 0 CHECK (completed_units>=0),
    total_units integer NOT NULL CHECK (total_units>0 AND completed_units<=total_units),
    unit_label text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CHECK (status<>'completed' OR completed_units=total_units)
);
CREATE TABLE ml.h2_hurdle_days (
    run_id uuid NOT NULL REFERENCES ml.h2_hurdle_runs(id),
    season integer NOT NULL CHECK (season IN (2023,2024,2025,2026)),
    model text NOT NULL CHECK (model IN ('ridge','random_forest','catboost','ebm')),
    variant text NOT NULL,
    day date NOT NULL,
    training_count integer NOT NULL CHECK (training_count>=0),
    positive_count integer NOT NULL CHECK (positive_count BETWEEN 0 AND training_count),
    player_count integer NOT NULL CHECK (player_count>0),
    forecast_payload bytea NOT NULL CHECK (octet_length(forecast_payload)>0),
    elapsed_ms double precision NOT NULL CHECK (elapsed_ms>=0 AND elapsed_ms<'Infinity'::float8),
    PRIMARY KEY(run_id,season,model,variant,day)
);
