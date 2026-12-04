ALTER TABLE player_state ADD COLUMN hull_id TEXT NOT NULL DEFAULT 'courier'
    CHECK(hull_id IN ('courier','hauler','pathfinder'));
ALTER TABLE command_receipts RENAME TO prior_command_receipts;
CREATE TABLE command_receipts(
    game_id TEXT NOT NULL REFERENCES player_state(game_id), request_id TEXT NOT NULL,
    destination INTEGER NOT NULL, action TEXT NOT NULL CHECK(action IN ('jump','land','launch','trade','shipyard')),
    fingerprint TEXT NOT NULL DEFAULT '', PRIMARY KEY(game_id,request_id));
INSERT INTO command_receipts SELECT * FROM prior_command_receipts;
DROP TABLE prior_command_receipts;
INSERT INTO schema_versions(version,applied_at) VALUES(4,strftime('%Y-%m-%dT%H:%M:%fZ','now'));
