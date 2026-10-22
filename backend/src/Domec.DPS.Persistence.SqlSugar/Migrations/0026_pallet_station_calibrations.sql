-- Migration 0026: Add pallet station calibrations and pick baseline points
CREATE TABLE IF NOT EXISTS pallet_station_calibrations (
    calibration_id TEXT NOT NULL PRIMARY KEY,
    target_type TEXT NOT NULL CHECK (target_type IN ('Station', 'PickBaseline')),
    target_id TEXT NOT NULL,
    area TEXT NOT NULL CHECK (area IN ('A', 'B')),
    station_id TEXT NULL,
    x REAL NOT NULL,
    y REAL NOT NULL,
    z REAL NOT NULL,
    r REAL NOT NULL,
    version INTEGER NOT NULL CHECK (version >= 1),
    updated_by TEXT NOT NULL,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    remark TEXT NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_pallet_station_calibrations_target_id
ON pallet_station_calibrations(target_id);

CREATE UNIQUE INDEX IF NOT EXISTS ux_pallet_station_calibrations_pick_baseline_area
ON pallet_station_calibrations(area)
WHERE target_type = 'PickBaseline';

CREATE INDEX IF NOT EXISTS ix_pallet_station_calibrations_area
ON pallet_station_calibrations(area);

-- 预置 A/B 双工区 20 个托盘工位标定原点与 2 个进料抓取点基准绝对坐标
WITH RECURSIVE idx(n) AS (
    SELECT 1
    UNION ALL
    SELECT n + 1 FROM idx WHERE n < 10
)
INSERT OR IGNORE INTO pallet_station_calibrations (
    calibration_id, target_type, target_id, area, station_id,
    x, y, z, r, version, updated_by, created_at, updated_at, remark
)
SELECT
    printf('01920000-0000-7000-8000-0000000003%02d', n),
    'Station',
    printf('A1%02d', n),
    'A',
    printf('A1%02d', n),
    0.0, 0.0, 0.0, 0.0,
    1,
    'system:bootstrap',
    strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
    strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
    printf('A区托盘工位A1%02d初始物理世界坐标标定原点', n)
FROM idx
UNION ALL
SELECT
    printf('01920000-0000-7000-8000-0000000004%02d', n),
    'Station',
    printf('B1%02d', n),
    'B',
    printf('B1%02d', n),
    0.0, 0.0, 0.0, 0.0,
    1,
    'system:bootstrap',
    strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
    strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
    printf('B区托盘工位B1%02d初始物理世界坐标标定原点', n)
FROM idx
UNION ALL
SELECT
    '01920000-0000-7000-8000-000000000501',
    'PickBaseline',
    'PICK_A',
    'A',
    NULL,
    0.0, 0.0, 0.0, 0.0,
    1,
    'system:bootstrap',
    strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
    strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
    'A区来料输送线抓取点基准坐标'
UNION ALL
SELECT
    '01920000-0000-7000-8000-000000000502',
    'PickBaseline',
    'PICK_B',
    'B',
    NULL,
    0.0, 0.0, 0.0, 0.0,
    1,
    'system:bootstrap',
    strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
    strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
    'B区来料输送线抓取点基准坐标';
