CREATE TABLE ml.h2_tuning_runs (
    id uuid PRIMARY KEY,
    source_ablation_id uuid NOT NULL REFERENCES ml.h2_ablation_reports(id),
    source_allocation_id uuid NOT NULL REFERENCES ml.h2_allocation_reports(id),
    settings jsonb NOT NULL CHECK (jsonb_typeof(settings) = 'object'),
    status text NOT NULL CHECK (status IN ('queued','running','failed','completed')),
    completed_units integer NOT NULL DEFAULT 0 CHECK (completed_units >= 0),
    total_units integer NOT NULL CHECK (total_units > 0 AND completed_units <= total_units),
    unit_label text NOT NULL CHECK (length(trim(unit_label)) > 0),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CHECK (status <> 'completed' OR completed_units = total_units)
);

CREATE TABLE ml.h2_tuning_days (
    run_id uuid NOT NULL REFERENCES ml.h2_tuning_runs(id),
    season integer NOT NULL CHECK (season IN (2023,2024,2025,2026)),
    model text NOT NULL CHECK (model IN ('ridge','random_forest','catboost','ebm')),
    feature_set text NOT NULL CHECK (feature_set IN ('core','selected','wide')),
    preset text NOT NULL CHECK (preset IN ('default','balanced','flexible')),
    day date NOT NULL,
    training_count integer NOT NULL CHECK (training_count >= 0),
    player_count integer NOT NULL CHECK (player_count > 0),
    forecast_payload bytea NOT NULL CHECK (octet_length(forecast_payload) > 0),
    elapsed_ms double precision NOT NULL CHECK (elapsed_ms >= 0 AND elapsed_ms < 'Infinity'::float8),
    PRIMARY KEY (run_id,season,model,feature_set,preset,day)
);

CREATE TABLE ml.h2_tuning_reports (
    id uuid PRIMARY KEY,
    run_id uuid NOT NULL REFERENCES ml.h2_tuning_runs(id),
    kind text NOT NULL CHECK (kind IN ('comparison','candidate','tuned')),
    model text CHECK (model IN ('ridge','random_forest','catboost','ebm')),
    feature_set text CHECK (feature_set IN ('core','selected','wide')),
    preset text CHECK (preset IN ('default','balanced','flexible')),
    title text NOT NULL CHECK (length(trim(title)) > 0),
    created_at timestamptz NOT NULL DEFAULT now(),
    document jsonb NOT NULL CHECK (jsonb_typeof(document) = 'object')
);
CREATE INDEX h2_tuning_report_titles ON ml.h2_tuning_reports(created_at DESC,id DESC);

CREATE TABLE ml.h2_tuning_slices (
    report_id uuid NOT NULL REFERENCES ml.h2_tuning_reports(id),
    season integer NOT NULL CHECK (season IN (0,2023,2024,2025,2026)),
    player_group text NOT NULL CHECK (player_group IN ('all','starter','bench_played','bench_zero','unknown')),
    metrics jsonb NOT NULL CHECK (jsonb_typeof(metrics) = 'object'),
    PRIMARY KEY (report_id,season,player_group)
);

CREATE TABLE ml.h2_tuning_selections (
    run_id uuid NOT NULL REFERENCES ml.h2_tuning_runs(id),
    day date NOT NULL,
    choice_key text NOT NULL CHECK (length(trim(choice_key)) > 0),
    selection jsonb NOT NULL CHECK (jsonb_typeof(selection) = 'object'),
    PRIMARY KEY (run_id,day,choice_key)
);
CREATE INDEX h2_tuning_selection_pages ON ml.h2_tuning_selections(run_id,choice_key,day);

CREATE VIEW ml.h2_published_tuning_reports AS
SELECT p.* FROM ml.h2_tuning_reports p JOIN ml.h2_tuning_runs r ON r.id = p.run_id
WHERE r.status = 'completed';
