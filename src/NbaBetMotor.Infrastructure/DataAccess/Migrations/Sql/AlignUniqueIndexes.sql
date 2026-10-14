-- Preserve uniqueness and index names while aligning PostgreSQL with the EF model.
-- Referenced alternate keys remain UNIQUE constraints. These keys have no referencing FKs.
ALTER TABLE nba.game_teams DROP CONSTRAINT IF EXISTS game_teams_game_id_side_key;
CREATE UNIQUE INDEX IF NOT EXISTS game_teams_game_id_side_key ON nba.game_teams (game_id, side);
ALTER TABLE nba.games DROP CONSTRAINT IF EXISTS games_bref_game_id_key;
CREATE UNIQUE INDEX IF NOT EXISTS games_bref_game_id_key ON nba.games (bref_game_id);
ALTER TABLE nba.players DROP CONSTRAINT IF EXISTS players_bref_player_id_key;
CREATE UNIQUE INDEX IF NOT EXISTS players_bref_player_id_key ON nba.players (bref_player_id);
ALTER TABLE nba.seasons DROP CONSTRAINT IF EXISTS seasons_label_key;
CREATE UNIQUE INDEX IF NOT EXISTS seasons_label_key ON nba.seasons (label);
ALTER TABLE nba.team_seasons DROP CONSTRAINT IF EXISTS team_seasons_season_id_bref_code_key;
CREATE UNIQUE INDEX IF NOT EXISTS team_seasons_season_id_bref_code_key ON nba.team_seasons (season_id, bref_code);
ALTER TABLE nba.team_seasons DROP CONSTRAINT IF EXISTS team_seasons_season_id_franchise_id_key;
CREATE UNIQUE INDEX IF NOT EXISTS team_seasons_season_id_franchise_id_key ON nba.team_seasons (season_id, franchise_id);
