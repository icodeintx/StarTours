CREATE TABLE dealer_bargaining(
    game_id TEXT NOT NULL, player_id TEXT NOT NULL, sector INTEGER NOT NULL, commodity TEXT NOT NULL,
    state TEXT NOT NULL,
    PRIMARY KEY(game_id,player_id,sector,commodity),
    FOREIGN KEY(game_id,player_id) REFERENCES player_state(game_id,player_id),
    FOREIGN KEY(game_id,sector) REFERENCES sectors(game_id,number));
INSERT INTO schema_versions(version,applied_at) VALUES(9,strftime('%Y-%m-%dT%H:%M:%fZ','now'));
