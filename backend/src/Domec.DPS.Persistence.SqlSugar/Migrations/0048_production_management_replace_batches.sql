ALTER TABLE pallet_stations ADD COLUMN route_domain TEXT NOT NULL DEFAULT 'ManualOrAgv'
    CHECK (route_domain IN ('Upper', 'Lower', 'ManualOrAgv'));
ALTER TABLE pallet_stations ADD COLUMN zone_name TEXT NOT NULL DEFAULT '人工码垛区';
ALTER TABLE pallet_stations ADD COLUMN display_order INTEGER NOT NULL DEFAULT 0;
ALTER TABLE pallet_stations ADD COLUMN plc_index INTEGER NULL;
ALTER TABLE pallet_stations ADD COLUMN is_enabled INTEGER NOT NULL DEFAULT 1 CHECK (is_enabled IN (0, 1));
ALTER TABLE pallet_stations ADD COLUMN is_pallet_present INTEGER NOT NULL DEFAULT 0 CHECK (is_pallet_present IN (0, 1));
ALTER TABLE pallet_stations ADD COLUMN dispatch_mode TEXT NOT NULL DEFAULT 'Auto'
    CHECK (dispatch_mode IN ('Auto', 'Locked'));
ALTER TABLE pallet_stations ADD COLUMN locked_material_code TEXT NULL;

UPDATE pallet_stations
SET route_domain = CASE substr(pallet_station_id, 1, 1) WHEN 'A' THEN 'Upper' ELSE 'Lower' END,
    zone_name = substr(pallet_station_id, 1, 1) || '区',
    plc_index = CAST(substr(pallet_station_id, 2) AS INTEGER) - 100
        + CASE substr(pallet_station_id, 1, 1) WHEN 'A' THEN 0 ELSE 10 END,
    display_order = CAST(substr(pallet_station_id, 2) AS INTEGER) - 100
        + CASE substr(pallet_station_id, 1, 1) WHEN 'A' THEN 0 ELSE 10 END,
    is_pallet_present = CASE WHEN state = 'Empty' THEN 0 ELSE 1 END
WHERE pallet_station_id GLOB '[AB]10[1-9]' OR pallet_station_id IN ('A110', 'B110');

-- Legacy bootstrap inserted P01..P20 without device bindings. Preserve every used station.
WITH RECURSIVE physical_slot(value) AS (
    SELECT 1 UNION ALL SELECT value + 1 FROM physical_slot WHERE value < 20
)
INSERT OR IGNORE INTO pallet_stations (
    pallet_station_id, state, state_version, created_at, updated_at, route_domain, zone_name, display_order, plc_index
)
SELECT CASE WHEN value <= 10 THEN 'A' ELSE 'B' END || (101 + (value - 1) % 10),
       'Empty', 1, strftime('%Y-%m-%dT%H:%M:%fZ', 'now'), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
       CASE WHEN value <= 10 THEN 'Upper' ELSE 'Lower' END,
       CASE WHEN value <= 10 THEN 'A区' ELSE 'B区' END, value, value
FROM physical_slot;

DELETE FROM pallet_stations
WHERE (pallet_station_id GLOB 'P0[1-9]' OR pallet_station_id GLOB 'P1[0-9]' OR pallet_station_id = 'P20')
  AND state = 'Empty' AND state_version = 1 AND current_cycle_id IS NULL
  AND NOT EXISTS (SELECT 1 FROM pallet_cycles c WHERE c.pallet_station_id = pallet_stations.pallet_station_id)
  AND NOT EXISTS (SELECT 1 FROM place_tasks t WHERE t.pallet_station_id = pallet_stations.pallet_station_id);

CREATE UNIQUE INDEX ux_pallet_stations_plc_index ON pallet_stations(plc_index) WHERE plc_index IS NOT NULL;

CREATE TABLE pallet_cycles_new (
    pallet_cycle_id TEXT NOT NULL PRIMARY KEY,
    pallet_station_id TEXT NOT NULL,
    recipe_version_id TEXT NOT NULL,
    finished_material_id TEXT NULL,
    finished_material_code TEXT NOT NULL,
    finished_material_name TEXT NULL,
    packaging_material_code TEXT NOT NULL,
    packaging_dimensions TEXT NOT NULL,
    recipe_snapshot_json TEXT NOT NULL,
    status TEXT NOT NULL CHECK (status IN ('Active', 'Clearing', 'Completed', 'ForceEnded', 'Terminated')),
    started_by TEXT NOT NULL,
    clear_reason TEXT NULL,
    cleared_by TEXT NULL,
    clear_device_result TEXT NULL,
    version INTEGER NOT NULL CHECK (version >= 1),
    started_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    ended_at TEXT NULL,
    cleared_at TEXT NULL,
    FOREIGN KEY (pallet_station_id) REFERENCES pallet_stations(pallet_station_id)
);

INSERT INTO pallet_cycles_new (
    pallet_cycle_id, pallet_station_id, recipe_version_id, finished_material_id,
    finished_material_code, finished_material_name, packaging_material_code, packaging_dimensions,
    recipe_snapshot_json, status, started_by, clear_reason, cleared_by, clear_device_result,
    version, started_at, updated_at, ended_at, cleared_at
)
SELECT pc.pallet_cycle_id, pc.pallet_station_id, pc.recipe_version_id, pc.finished_material_id,
       coalesce(json_extract(pc.recipe_snapshot_json, '$.finishedMaterialCode'), m.code, pc.finished_material_id),
       coalesce(json_extract(pc.recipe_snapshot_json, '$.finishedMaterialName'), m.name),
       coalesce(json_extract(pc.recipe_snapshot_json, '$.packagingMaterialCode'), ''),
       json_object('lengthMm', json_extract(pc.recipe_snapshot_json, '$.packagingMaterialLengthMm'),
                   'widthMm', json_extract(pc.recipe_snapshot_json, '$.packagingMaterialWidthMm'),
                   'heightMm', json_extract(pc.recipe_snapshot_json, '$.packagingMaterialHeightMm')),
       pc.recipe_snapshot_json, pc.status, pc.started_by, pc.clear_reason, pc.cleared_by, pc.clear_device_result,
       pc.version, pc.started_at, pc.updated_at, pc.ended_at, pc.cleared_at
FROM pallet_cycles pc LEFT JOIN materials m ON m.material_id = pc.finished_material_id;

-- Preserve the child rows while replacing the parent with foreign key checks enabled.
CREATE TEMP TABLE pallet_placements_0048 AS SELECT * FROM pallet_placements;
DROP TABLE pallet_placements;
DROP TABLE pallet_cycles;
ALTER TABLE pallet_cycles_new RENAME TO pallet_cycles;
CREATE INDEX ix_pallet_cycles_station_started ON pallet_cycles(pallet_station_id, started_at DESC);
CREATE INDEX ix_pallet_cycles_ended ON pallet_cycles(ended_at DESC, pallet_cycle_id DESC);
CREATE TABLE pallet_placements (
    pallet_cycle_id TEXT NOT NULL,
    global_sequence INTEGER NOT NULL CHECK (global_sequence > 0),
    layer_number INTEGER NOT NULL CHECK (layer_number > 0),
    placement_id TEXT NOT NULL,
    committed_at TEXT NOT NULL,
    FOREIGN KEY (pallet_cycle_id) REFERENCES pallet_cycles(pallet_cycle_id)
);
INSERT INTO pallet_placements SELECT * FROM pallet_placements_0048;
DROP TABLE pallet_placements_0048;
CREATE UNIQUE INDEX ux_pallet_placements_cycle_sequence ON pallet_placements(pallet_cycle_id, global_sequence);

-- The obsolete label column has no index or foreign key in schema 0047.
ALTER TABLE barcode_labels DROP COLUMN batch_id;
ALTER TABLE barcode_labels ADD COLUMN reserved_pallet_station_id TEXT NULL
    REFERENCES pallet_stations(pallet_station_id);

DROP TABLE batches;
DELETE FROM outbox_events WHERE event_type = 'BatchChanged';
