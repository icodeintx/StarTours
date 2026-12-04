ALTER TABLE player_state ADD COLUMN tutorial_flags INTEGER NOT NULL DEFAULT 0 CHECK(tutorial_flags BETWEEN 0 AND 63);
ALTER TABLE player_state ADD COLUMN tutorial_dismissed INTEGER NOT NULL DEFAULT 0 CHECK(tutorial_dismissed IN (0,1));
UPDATE player_state SET tutorial_flags=1 WHERE sector=1 AND landed=1;
CREATE TABLE event_history(
    game_id TEXT NOT NULL REFERENCES player_state(game_id), sequence INTEGER NOT NULL,
    happened_at TEXT NOT NULL, message TEXT NOT NULL, PRIMARY KEY(game_id,sequence));
INSERT INTO event_history SELECT game_id,sequence+1,happened_at,message FROM player_events;
CREATE TABLE final_standings(game_id TEXT PRIMARY KEY REFERENCES games(id), snapshot TEXT NOT NULL);
INSERT INTO schema_versions(version,applied_at) VALUES(5,strftime('%Y-%m-%dT%H:%M:%fZ','now'));
