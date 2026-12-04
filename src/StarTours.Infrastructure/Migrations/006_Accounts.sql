CREATE TABLE accounts(
 id TEXT PRIMARY KEY, username TEXT NOT NULL, normalized_name TEXT NOT NULL UNIQUE,
 password_hash TEXT NOT NULL, security_stamp TEXT NOT NULL, is_admin INTEGER NOT NULL CHECK(is_admin IN (0,1)),
 suspended INTEGER NOT NULL DEFAULT 0 CHECK(suspended IN (0,1)), must_change_password INTEGER NOT NULL DEFAULT 0 CHECK(must_change_password IN (0,1)),
 failed_attempts INTEGER NOT NULL DEFAULT 0, locked_until TEXT, created_at TEXT NOT NULL);
CREATE TABLE invitations(id TEXT PRIMARY KEY, token_hash TEXT NOT NULL UNIQUE, expires_at TEXT NOT NULL,
 used_by TEXT REFERENCES accounts(id), revoked INTEGER NOT NULL DEFAULT 0 CHECK(revoked IN (0,1)), created_at TEXT NOT NULL);
CREATE TABLE pilot_state(
 game_id TEXT NOT NULL REFERENCES games(id), player_id TEXT NOT NULL, sector INTEGER NOT NULL,
 credits INTEGER NOT NULL CHECK(credits>=0), capacity INTEGER NOT NULL CHECK(capacity>0),
 energy INTEGER NOT NULL CHECK(energy BETWEEN 0 AND 100), energy_at TEXT NOT NULL,
 landed INTEGER NOT NULL CHECK(landed IN (0,1)), hull_id TEXT NOT NULL CHECK(hull_id IN ('courier','hauler','pathfinder')),
 tutorial_flags INTEGER NOT NULL CHECK(tutorial_flags BETWEEN 0 AND 63), tutorial_dismissed INTEGER NOT NULL CHECK(tutorial_dismissed IN (0,1)),
 PRIMARY KEY(game_id,player_id), FOREIGN KEY(game_id,sector) REFERENCES sectors(game_id,number));
INSERT INTO pilot_state SELECT game_id,'local',sector,credits,capacity,energy,energy_at,landed,hull_id,tutorial_flags,tutorial_dismissed FROM player_state;
CREATE TABLE pilot_discoveries(game_id TEXT NOT NULL,player_id TEXT NOT NULL,sector INTEGER NOT NULL,PRIMARY KEY(game_id,player_id,sector),FOREIGN KEY(game_id,player_id) REFERENCES pilot_state(game_id,player_id), FOREIGN KEY(game_id,sector) REFERENCES sectors(game_id,number));
INSERT INTO pilot_discoveries SELECT game_id,'local',sector FROM discoveries;
CREATE TABLE pilot_player_events(game_id TEXT NOT NULL,player_id TEXT NOT NULL,sequence INTEGER NOT NULL,happened_at TEXT NOT NULL,message TEXT NOT NULL,PRIMARY KEY(game_id,player_id,sequence),FOREIGN KEY(game_id,player_id) REFERENCES pilot_state(game_id,player_id));
INSERT INTO pilot_player_events SELECT game_id,'local',sequence,happened_at,message FROM player_events;
CREATE TABLE pilot_command_receipts(game_id TEXT NOT NULL,player_id TEXT NOT NULL,request_id TEXT NOT NULL,destination INTEGER NOT NULL,action TEXT NOT NULL CHECK(action IN ('jump','land','launch','trade','shipyard')),fingerprint TEXT NOT NULL DEFAULT '',PRIMARY KEY(game_id,player_id,request_id),FOREIGN KEY(game_id,player_id) REFERENCES pilot_state(game_id,player_id));
INSERT INTO pilot_command_receipts SELECT game_id,'local',request_id,destination,action,fingerprint FROM command_receipts;
CREATE TABLE pilot_cargo(game_id TEXT NOT NULL,player_id TEXT NOT NULL,commodity TEXT NOT NULL CHECK(commodity IN ('ore','provisions','equipment')),quantity INTEGER NOT NULL CHECK(quantity>0),PRIMARY KEY(game_id,player_id,commodity),FOREIGN KEY(game_id,player_id) REFERENCES pilot_state(game_id,player_id));
INSERT INTO pilot_cargo SELECT game_id,'local',commodity,quantity FROM cargo;
CREATE TABLE pilot_event_history(game_id TEXT NOT NULL,player_id TEXT NOT NULL,sequence INTEGER NOT NULL,happened_at TEXT NOT NULL,message TEXT NOT NULL,PRIMARY KEY(game_id,player_id,sequence),FOREIGN KEY(game_id,player_id) REFERENCES pilot_state(game_id,player_id));
INSERT INTO pilot_event_history SELECT game_id,'local',sequence,happened_at,message FROM event_history;
CREATE TABLE pilot_trade_ledger(sequence INTEGER PRIMARY KEY AUTOINCREMENT,game_id TEXT NOT NULL,player_id TEXT NOT NULL,
 request_id TEXT NOT NULL,sector INTEGER NOT NULL,commodity TEXT NOT NULL,side TEXT NOT NULL CHECK(side IN ('buy','sell')),
 quantity INTEGER NOT NULL CHECK(quantity>0),total INTEGER NOT NULL CHECK(total>0),credits_after INTEGER NOT NULL CHECK(credits_after>=0),happened_at TEXT NOT NULL,
 UNIQUE(game_id,player_id,request_id),FOREIGN KEY(game_id,player_id) REFERENCES pilot_state(game_id,player_id),FOREIGN KEY(game_id,sector) REFERENCES sectors(game_id,number));
INSERT INTO pilot_trade_ledger SELECT sequence,game_id,'local',request_id,sector,commodity,side,quantity,total,credits_after,happened_at FROM trade_ledger;
DROP TABLE trade_ledger;
DROP TABLE discoveries;
DROP TABLE player_events;
DROP TABLE command_receipts;
DROP TABLE cargo;
DROP TABLE event_history;
DROP TABLE player_state;
ALTER TABLE pilot_state RENAME TO player_state;
ALTER TABLE pilot_discoveries RENAME TO discoveries;
ALTER TABLE pilot_player_events RENAME TO player_events;
ALTER TABLE pilot_command_receipts RENAME TO command_receipts;
ALTER TABLE pilot_cargo RENAME TO cargo;
ALTER TABLE pilot_event_history RENAME TO event_history;
ALTER TABLE pilot_trade_ledger RENAME TO trade_ledger;
CREATE INDEX trade_ledger_game_player_sequence ON trade_ledger(game_id,player_id,sequence);
INSERT INTO schema_versions(version,applied_at) VALUES(6,strftime('%Y-%m-%dT%H:%M:%fZ','now'));
