-- Preserve existing directions, including markets already saved by older builds.
CREATE TABLE planet_products(
    game_id TEXT NOT NULL, sector INTEGER NOT NULL,
    commodity TEXT NOT NULL CHECK(commodity IN ('ore','provisions','equipment')),
    sells_to_player INTEGER NOT NULL CHECK(sells_to_player IN (0,1)),
    PRIMARY KEY(game_id,sector,commodity),
    FOREIGN KEY(game_id,sector) REFERENCES sectors(game_id,number));
INSERT INTO planet_products(game_id,sector,commodity,sells_to_player)
SELECT s.game_id,s.number,c.commodity,
    CASE WHEN (s.economy='Mining' AND c.commodity='ore')
           OR (s.economy='Agricultural' AND c.commodity='provisions')
           OR (s.economy='Industrial' AND c.commodity='equipment') THEN 1 ELSE 0 END
FROM sectors s CROSS JOIN
    (SELECT 'ore' AS commodity UNION ALL SELECT 'provisions' UNION ALL SELECT 'equipment') c
WHERE s.planet_name IS NOT NULL;
UPDATE planet_products SET sells_to_player=(
    SELECT m.sells_to_player FROM markets m WHERE m.game_id=planet_products.game_id
        AND m.sector=planet_products.sector AND m.commodity=planet_products.commodity)
WHERE EXISTS (SELECT 1 FROM markets m WHERE m.game_id=planet_products.game_id
    AND m.sector=planet_products.sector AND m.commodity=planet_products.commodity);
ALTER TABLE sectors DROP COLUMN economy;
INSERT INTO schema_versions(version,applied_at) VALUES(7,strftime('%Y-%m-%dT%H:%M:%fZ','now'));
