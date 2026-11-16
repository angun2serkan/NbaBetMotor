CREATE TABLE ml.h2_research_reports (
    id uuid PRIMARY KEY,
    publication_id uuid NOT NULL,
    question_id text NOT NULL CHECK (question_id IN ('H01','H02','H03','H04','H05','H06')),
    step text NOT NULL CHECK (step = 'R0' || (right(question_id,1)::int + 3)::text),
    source_run_id uuid NOT NULL REFERENCES ml.h2_comparison_runs(id),
    title text NOT NULL CHECK (length(trim(title)) > 0),
    created_at timestamptz NOT NULL DEFAULT now(),
    document jsonb NOT NULL CHECK (document ?& ARRAY['summary','candidates']
        AND jsonb_typeof(document->'summary') = 'string'
        AND jsonb_typeof(document->'candidates') = 'array'),
    UNIQUE (publication_id, question_id)
);
CREATE INDEX h2_research_report_order ON ml.h2_research_reports(created_at DESC,id DESC);

CREATE TABLE ml.h2_research_slices (
    report_id uuid NOT NULL REFERENCES ml.h2_research_reports(id),
    model text NOT NULL CHECK (model IN ('ridge','random_forest','catboost','ebm')),
    season int NOT NULL CHECK (season IN (0,2023,2024,2025,2026)),
    player_group text NOT NULL CHECK (player_group IN ('all','starter','bench_played','bench_zero','unknown')),
    metrics jsonb NOT NULL CHECK (jsonb_typeof(metrics) = 'object'),
    PRIMARY KEY (report_id,model,season,player_group)
);

-- The publisher commits all six questions and their measured slices in one transaction.
-- Expose only complete editions in both the research index and the Reports archive.
CREATE VIEW ml.h2_published_research_reports AS
SELECT r.* FROM ml.h2_research_reports r
JOIN (
    SELECT publication_id FROM ml.h2_research_reports GROUP BY publication_id HAVING count(*) = 6
) p USING (publication_id);
