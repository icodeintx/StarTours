-- A ship name is permanent for a pilot within one universe.
ALTER TABLE player_state ADD COLUMN ship_name TEXT NOT NULL DEFAULT '' CHECK(length(ship_name)<=32);
ALTER TABLE player_state ADD COLUMN ship_name_assigned INTEGER NOT NULL DEFAULT 0 CHECK(ship_name_assigned IN (0,1));
-- Navigation preferences follow the pilot across universe resets.
CREATE TABLE pilot_settings(
    player_id TEXT NOT NULL PRIMARY KEY,
    center_map_on_arrival INTEGER NOT NULL DEFAULT 1 CHECK(center_map_on_arrival IN (0,1)));
INSERT INTO schema_versions(version,applied_at) VALUES(10,strftime('%Y-%m-%dT%H:%M:%fZ','now'));
