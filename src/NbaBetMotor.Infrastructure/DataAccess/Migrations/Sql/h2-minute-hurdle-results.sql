ALTER TABLE ml.h2_hurdle_runs ADD CONSTRAINT h2_hurdle_runs_source_unique UNIQUE(id,source_usage_id);
CREATE TABLE ml.h2_hurdle_methods (
    run_id uuid NOT NULL REFERENCES ml.h2_hurdle_runs(id),
    source_id integer NOT NULL CHECK(source_id>0),
    model text NOT NULL CHECK(model IN ('ridge','random_forest','catboost','ebm')),
    method_id text NOT NULL,
    label text NOT NULL,
    metadata jsonb NOT NULL CHECK(jsonb_typeof(metadata)='object'),
    PRIMARY KEY(run_id,model,method_id),
    UNIQUE(run_id,source_id)
);
CREATE TABLE ml.h2_hurdle_rows (
    run_id uuid NOT NULL,
    source_usage_id uuid NOT NULL,
    model text NOT NULL,
    method_id text NOT NULL,
    row_id integer NOT NULL,
    raw numeric NOT NULL CHECK(raw>=0 AND raw<=1440),
    allocated integer NOT NULL CHECK(allocated BETWEEN 0 AND 1440),
    fallback boolean NOT NULL,
    probability double precision CHECK(probability BETWEEN 0 AND 1),
    conditional_mean double precision CHECK(conditional_mean>0 AND conditional_mean<=1440),
    expected_seconds double precision CHECK(expected_seconds BETWEEN 0 AND 1440),
    median_seconds double precision CHECK(median_seconds BETWEEN 0 AND 1440),
    p10_seconds double precision CHECK(p10_seconds BETWEEN 0 AND 1440),
    p90_seconds double precision CHECK(p90_seconds BETWEEN 0 AND 1440),
    aux_supported boolean NOT NULL,
    scenario_supported boolean NOT NULL,
    scenario_count integer NOT NULL CHECK(scenario_count>=0),
    PRIMARY KEY(run_id,model,method_id,row_id),
    FOREIGN KEY(run_id,source_usage_id) REFERENCES ml.h2_hurdle_runs(id,source_usage_id),
    FOREIGN KEY(source_usage_id,row_id) REFERENCES ml.h2_usage_rows(run_id,row_id),
    FOREIGN KEY(run_id,model,method_id) REFERENCES ml.h2_hurdle_methods(run_id,model,method_id),
    CHECK(p10_seconds<=p90_seconds),
    CHECK(NOT aux_supported OR (probability IS NOT NULL AND conditional_mean IS NOT NULL)),
    CHECK(NOT scenario_supported OR (scenario_count>0 AND probability IS NOT NULL AND
      expected_seconds IS NOT NULL AND median_seconds IS NOT NULL AND p10_seconds IS NOT NULL AND p90_seconds IS NOT NULL))
);
CREATE INDEX ix_h2_hurdle_rows_source ON ml.h2_hurdle_rows(source_usage_id,row_id);
CREATE TABLE ml.h2_hurdle_scenarios (
    run_id uuid NOT NULL,
    model text NOT NULL,
    method_id text NOT NULL,
    game_id bigint NOT NULL,
    team_id bigint NOT NULL,
    player_ids bigint[] NOT NULL CHECK(cardinality(player_ids)>=5),
    scenario_count integer NOT NULL CHECK(scenario_count>0),
    payload bytea NOT NULL CHECK(octet_length(payload)>0),
    metadata jsonb NOT NULL DEFAULT '{}' CHECK(jsonb_typeof(metadata)='object'),
    PRIMARY KEY(run_id,model,method_id,game_id,team_id),
    FOREIGN KEY(run_id,model,method_id) REFERENCES ml.h2_hurdle_methods(run_id,model,method_id)
);
CREATE TABLE ml.h2_hurdle_calibration (
    run_id uuid NOT NULL,
    model text NOT NULL,
    method_id text NOT NULL,
    day date NOT NULL,
    document jsonb NOT NULL CHECK(jsonb_typeof(document)='object'),
    PRIMARY KEY(run_id,model,method_id,day),
    FOREIGN KEY(run_id,model,method_id) REFERENCES ml.h2_hurdle_methods(run_id,model,method_id)
);
CREATE TABLE ml.h2_hurdle_reports (
    id uuid PRIMARY KEY,
    run_id uuid NOT NULL REFERENCES ml.h2_hurdle_runs(id),
    title text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    document jsonb NOT NULL CHECK(jsonb_typeof(document)='object')
);
CREATE VIEW ml.h2_published_hurdle_reports AS
    SELECT p.* FROM ml.h2_hurdle_reports p JOIN ml.h2_hurdle_runs r ON r.id=p.run_id
    WHERE r.status='completed';
