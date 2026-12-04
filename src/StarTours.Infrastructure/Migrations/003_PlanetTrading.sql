ALTER TABLE command_receipts RENAME TO prior_command_receipts;
CREATE TABLE command_receipts(
    game_id TEXT NOT NULL REFERENCES player_state(game_id), request_id TEXT NOT NULL,
    destination INTEGER NOT NULL, action TEXT NOT NULL CHECK(action IN ('jump','land','launch','trade')),
    fingerprint TEXT NOT NULL DEFAULT '', PRIMARY KEY(game_id,request_id));
INSERT INTO command_receipts(game_id,request_id,destination,action)
    SELECT game_id,request_id,destination,action FROM prior_command_receipts;
DROP TABLE prior_command_receipts;
CREATE TABLE cargo(
    game_id TEXT NOT NULL REFERENCES player_state(game_id),
    commodity TEXT NOT NULL CHECK(commodity IN ('ore','provisions','equipment')),
    quantity INTEGER NOT NULL CHECK(quantity > 0), PRIMARY KEY(game_id,commodity));
CREATE TABLE markets(
    game_id TEXT NOT NULL, sector INTEGER NOT NULL,
    commodity TEXT NOT NULL CHECK(commodity IN ('ore','provisions','equipment')),
    sells_to_player INTEGER NOT NULL CHECK(sells_to_player IN (0,1)),
    stock INTEGER NOT NULL CHECK(stock >= 0 AND stock <= capacity),
    capacity INTEGER NOT NULL CHECK(capacity > 0), base_price INTEGER NOT NULL CHECK(base_price > 0),
    revision INTEGER NOT NULL CHECK(revision >= 0), updated_at TEXT NOT NULL,
    PRIMARY KEY(game_id,sector,commodity), FOREIGN KEY(game_id,sector) REFERENCES sectors(game_id,number));
CREATE TABLE trade_ledger(
    sequence INTEGER PRIMARY KEY AUTOINCREMENT, game_id TEXT NOT NULL REFERENCES player_state(game_id),
    request_id TEXT NOT NULL, sector INTEGER NOT NULL, commodity TEXT NOT NULL,
    side TEXT NOT NULL CHECK(side IN ('buy','sell')), quantity INTEGER NOT NULL CHECK(quantity > 0),
    total INTEGER NOT NULL CHECK(total > 0), credits_after INTEGER NOT NULL CHECK(credits_after >= 0),
    happened_at TEXT NOT NULL, UNIQUE(game_id,request_id),
    FOREIGN KEY(game_id,sector) REFERENCES sectors(game_id,number));
CREATE INDEX trade_ledger_game_sequence ON trade_ledger(game_id,sequence);
INSERT INTO schema_versions(version,applied_at) VALUES(3,strftime('%Y-%m-%dT%H:%M:%fZ','now'));
