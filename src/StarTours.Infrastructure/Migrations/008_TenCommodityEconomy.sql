ALTER TABLE cargo RENAME TO old_economy_cargo;
CREATE TABLE cargo(
    game_id TEXT NOT NULL, player_id TEXT NOT NULL,
    commodity TEXT NOT NULL CHECK(commodity IN ('ore','provisions','equipment','water','metals','fuel','chemicals','electronics','medicine','luxuries')),
    quantity INTEGER NOT NULL CHECK(quantity>0), PRIMARY KEY(game_id,player_id,commodity),
    FOREIGN KEY(game_id,player_id) REFERENCES player_state(game_id,player_id));
INSERT INTO cargo SELECT * FROM old_economy_cargo;
DROP TABLE old_economy_cargo;
ALTER TABLE markets RENAME TO old_economy_markets;
CREATE TABLE markets(
    game_id TEXT NOT NULL, sector INTEGER NOT NULL,
    commodity TEXT NOT NULL CHECK(commodity IN ('ore','provisions','equipment','water','metals','fuel','chemicals','electronics','medicine','luxuries')),
    sells_to_player INTEGER NOT NULL CHECK(sells_to_player IN (0,1)),
    stock INTEGER NOT NULL CHECK(stock>=0 AND stock<=capacity), capacity INTEGER NOT NULL CHECK(capacity>0),
    base_price INTEGER NOT NULL CHECK(base_price>0), revision INTEGER NOT NULL CHECK(revision>=0), updated_at TEXT NOT NULL,
    PRIMARY KEY(game_id,sector,commodity), FOREIGN KEY(game_id,sector) REFERENCES sectors(game_id,number));
INSERT INTO markets SELECT * FROM old_economy_markets;
DROP TABLE old_economy_markets;
ALTER TABLE planet_products RENAME TO old_economy_products;
CREATE TABLE planet_products(
    game_id TEXT NOT NULL, sector INTEGER NOT NULL,
    commodity TEXT NOT NULL CHECK(commodity IN ('ore','provisions','equipment','water','metals','fuel','chemicals','electronics','medicine','luxuries')),
    sells_to_player INTEGER NOT NULL CHECK(sells_to_player IN (0,1)),
    rate INTEGER NOT NULL CHECK(rate BETWEEN 1 AND 10),
    PRIMARY KEY(game_id,sector,commodity), FOREIGN KEY(game_id,sector) REFERENCES sectors(game_id,number));
INSERT INTO planet_products SELECT game_id,sector,commodity,sells_to_player,1 FROM old_economy_products;
DROP TABLE old_economy_products;
CREATE TABLE market_notes(
    game_id TEXT NOT NULL, player_id TEXT NOT NULL, commodity TEXT NOT NULL, sector INTEGER NOT NULL,
    side TEXT NOT NULL CHECK(side IN ('buy','sell')), unit_price INTEGER NOT NULL CHECK(unit_price>0),
    stock INTEGER NOT NULL CHECK(stock>=0), capacity INTEGER NOT NULL CHECK(capacity>0), recorded_at TEXT NOT NULL,
    PRIMARY KEY(game_id,player_id,commodity,sector),
    FOREIGN KEY(game_id,player_id) REFERENCES player_state(game_id,player_id),
    FOREIGN KEY(game_id,sector) REFERENCES sectors(game_id,number));
INSERT INTO schema_versions(version,applied_at) VALUES(8,strftime('%Y-%m-%dT%H:%M:%fZ','now'));
