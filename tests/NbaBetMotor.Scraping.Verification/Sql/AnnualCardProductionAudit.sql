-- Read-only audit of the active full annual v3 publications.
-- Rebuilds H1/H2 points/seconds totals and valid/missing per-game denominators from frozen inputs.
WITH cards AS (
  SELECT c.card_id,c.snapshot_id,c.player_id,c.payload_json
  FROM ml.card_publication_heads h JOIN ml.card_publications pub ON pub.publication_id=h.publication_id
  JOIN ml.card_publication_items item ON item.publication_id=pub.publication_id
  JOIN ml.player_season_cards c ON c.card_id=item.annual_card_id
  JOIN ml.card_calculation_profiles p ON p.profile_id=c.profile_id
  WHERE h.kind='annual' AND h.publication_scope='full' AND NOT h.is_current
    AND p.version='season-card-v3'
), period_values AS (
  SELECT c.card_id,r.game_id,CASE WHEN (period->>'scopeNo')::integer<=2 THEN 'H1' ELSE 'H2' END half,
    metric.key,
    CASE WHEN period->>'hasCompleteCoverage'<>'true' THEN NULL
      WHEN period->>'participated'='false' THEN CASE WHEN EXISTS (
        SELECT 1 FROM jsonb_each(period->'stats') v WHERE v.key NOT IN ('fg2m','fg2a')
          AND jsonb_typeof(v.value)='number' AND (v.value#>>'{}')::numeric>0
      ) THEN NULL ELSE 0 END
      WHEN metric.key='secondsPlayed' AND (period->'stats'->>metric.key)::numeric NOT BETWEEN 0 AND 720 THEN NULL
      ELSE (period->'stats'->>metric.key)::numeric END value
  FROM cards c JOIN ml.card_input_rows r ON r.snapshot_id=c.snapshot_id AND r.player_id=c.player_id
  CROSS JOIN LATERAL jsonb_array_elements(r.input_json->'periods') period
  CROSS JOIN (VALUES ('pts'),('secondsPlayed')) metric(key)
  WHERE r.input_json->>'participation'='0'
), game_halves AS (
  SELECT card_id,game_id,half,key,CASE WHEN count(value)=2 THEN sum(value) END value
  FROM period_values GROUP BY card_id,game_id,half,key
), expected AS (
  SELECT card_id,half,key,sum(value) total,count(value) valid_games,count(*)-count(value) missing_games
  FROM game_halves GROUP BY card_id,half,key
), checks AS (
  SELECT c.card_id,half.name,metric.key,e.total,coalesce(e.valid_games,0) valid_games,
    coalesce(e.missing_games,0) missing_games,
    c.payload_json#>ARRAY['summary','halves',half.name,'metrics',metric.key] actual
  FROM cards c CROSS JOIN (VALUES('H1'),('H2')) half(name)
  CROSS JOIN (VALUES('pts'),('secondsPlayed')) metric(key)
  LEFT JOIN expected e ON e.card_id=c.card_id AND e.half=half.name AND e.key=metric.key
)
SELECT jsonb_build_object('published_cards',(SELECT count(*) FROM cards),'half_metric_checks',count(*),
  'mismatches',count(*) FILTER(WHERE (actual->>'total')::numeric IS DISTINCT FROM total
    OR (actual->>'validGames')::bigint IS DISTINCT FROM valid_games
    OR (actual->>'missingGames')::bigint IS DISTINCT FROM missing_games
    OR (valid_games=0 AND actual->>'perGame' IS NOT NULL)
    OR (valid_games>0 AND (actual->>'perGame' IS NULL
      OR abs((actual->>'perGame')::numeric*valid_games-total)>0.00000000000000000001))))
FROM checks;
