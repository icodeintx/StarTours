-- Upgrade existing saves in place, preserving all sector connections and player progress.
ALTER TABLE sectors RENAME COLUMN port TO economy;
ALTER TABLE sectors ADD COLUMN planet_name TEXT;
UPDATE sectors SET planet_name = CASE WHEN number = 1 THEN 'Terra'
    ELSE substr(name, 1, instr(name, ' ') - 1) || ' ' || number END,
    economy = replace(economy, ' Exchange', '') WHERE economy IS NOT NULL;
ALTER TABLE player_state ADD COLUMN landed INTEGER NOT NULL DEFAULT 0 CHECK(landed IN (0, 1));
ALTER TABLE jump_receipts RENAME TO command_receipts;
ALTER TABLE command_receipts ADD COLUMN action TEXT NOT NULL DEFAULT 'jump' CHECK(action IN ('jump', 'land', 'launch'));
INSERT INTO schema_versions(version, applied_at) VALUES(2, strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
