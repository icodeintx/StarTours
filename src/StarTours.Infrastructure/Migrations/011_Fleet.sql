-- Rebuild the two constrained tables while retaining their public names and child keys.
CREATE TABLE fleet_player_state(
 game_id TEXT NOT NULL REFERENCES games(id), player_id TEXT NOT NULL, sector INTEGER NOT NULL,
 credits INTEGER NOT NULL CHECK(credits>=0), capacity INTEGER NOT NULL CHECK(capacity>0),
 energy INTEGER NOT NULL CHECK(energy BETWEEN 0 AND 100), energy_at TEXT NOT NULL,
 landed INTEGER NOT NULL CHECK(landed IN (0,1)), hull_id TEXT NOT NULL CHECK(hull_id IN ('courier','pathfinder','hauler','voyager','merchant','argosy','leviathan','atlas')),
 tutorial_flags INTEGER NOT NULL CHECK(tutorial_flags BETWEEN 0 AND 63), tutorial_dismissed INTEGER NOT NULL CHECK(tutorial_dismissed IN (0,1)),
 ship_name TEXT NOT NULL DEFAULT '' CHECK(length(ship_name)<=32), ship_name_assigned INTEGER NOT NULL DEFAULT 0 CHECK(ship_name_assigned IN (0,1)),
 PRIMARY KEY(game_id,player_id), FOREIGN KEY(game_id,sector) REFERENCES sectors(game_id,number));
INSERT INTO fleet_player_state SELECT * FROM player_state;
DROP TABLE player_state;
ALTER TABLE fleet_player_state RENAME TO player_state;
CREATE TABLE fleet_command_receipts(
 game_id TEXT NOT NULL,player_id TEXT NOT NULL,request_id TEXT NOT NULL,destination INTEGER NOT NULL,
 action TEXT NOT NULL CHECK(action IN ('jump','land','launch','trade','shipyard','fleet')),fingerprint TEXT NOT NULL DEFAULT '',
 PRIMARY KEY(game_id,player_id,request_id),FOREIGN KEY(game_id,player_id) REFERENCES player_state(game_id,player_id));
INSERT INTO fleet_command_receipts SELECT * FROM command_receipts;
DROP TABLE command_receipts;
ALTER TABLE fleet_command_receipts RENAME TO command_receipts;
CREATE TABLE vessel_state(
    game_id TEXT NOT NULL,
    player_id TEXT NOT NULL,
    state TEXT NOT NULL,
    PRIMARY KEY(game_id,player_id),
    FOREIGN KEY(game_id,player_id) REFERENCES player_state(game_id,player_id));
CREATE TABLE npc_vessels(
    game_id TEXT NOT NULL REFERENCES games(id),
    npc_id TEXT NOT NULL,
    state TEXT NOT NULL,
    PRIMARY KEY(game_id,npc_id));
INSERT INTO schema_versions(version,applied_at) VALUES(11,strftime('%Y-%m-%dT%H:%M:%fZ','now'));
