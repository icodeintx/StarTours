CREATE TABLE IF NOT EXISTS schema_versions(version INTEGER PRIMARY KEY, applied_at TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS games(
    id TEXT PRIMARY KEY, seed INTEGER NOT NULL, generation_version INTEGER NOT NULL,
    started_at TEXT NOT NULL, sector_count INTEGER NOT NULL CHECK(sector_count BETWEEN 10 AND 10000));
CREATE TABLE IF NOT EXISTS sectors(
    game_id TEXT NOT NULL REFERENCES games(id), number INTEGER NOT NULL,
    name TEXT NOT NULL, port TEXT, x REAL NOT NULL, y REAL NOT NULL,
    PRIMARY KEY(game_id, number));
CREATE TABLE IF NOT EXISTS connections(
    game_id TEXT NOT NULL, source INTEGER NOT NULL, destination INTEGER NOT NULL,
    PRIMARY KEY(game_id, source, destination), CHECK(source <> destination),
    FOREIGN KEY(game_id, source) REFERENCES sectors(game_id, number),
    FOREIGN KEY(game_id, destination) REFERENCES sectors(game_id, number));
CREATE TABLE IF NOT EXISTS active_game(
    singleton INTEGER PRIMARY KEY CHECK(singleton = 1), game_id TEXT NOT NULL REFERENCES games(id));
CREATE TABLE IF NOT EXISTS player_state(
    game_id TEXT PRIMARY KEY REFERENCES games(id), sector INTEGER NOT NULL,
    credits INTEGER NOT NULL CHECK(credits >= 0), capacity INTEGER NOT NULL CHECK(capacity > 0),
    energy INTEGER NOT NULL CHECK(energy BETWEEN 0 AND 100), energy_at TEXT NOT NULL,
    FOREIGN KEY(game_id, sector) REFERENCES sectors(game_id, number));
CREATE TABLE IF NOT EXISTS discoveries(
    game_id TEXT NOT NULL REFERENCES player_state(game_id), sector INTEGER NOT NULL,
    PRIMARY KEY(game_id, sector), FOREIGN KEY(game_id, sector) REFERENCES sectors(game_id, number));
CREATE TABLE IF NOT EXISTS player_events(
    game_id TEXT NOT NULL REFERENCES player_state(game_id), sequence INTEGER NOT NULL,
    happened_at TEXT NOT NULL, message TEXT NOT NULL, PRIMARY KEY(game_id, sequence));
CREATE TABLE IF NOT EXISTS jump_receipts(
    game_id TEXT NOT NULL REFERENCES player_state(game_id), request_id TEXT NOT NULL,
    destination INTEGER NOT NULL, PRIMARY KEY(game_id, request_id));
INSERT OR IGNORE INTO schema_versions(version, applied_at) VALUES(1, strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
