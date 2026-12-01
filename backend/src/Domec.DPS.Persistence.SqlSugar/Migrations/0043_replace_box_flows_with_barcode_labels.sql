-- Migration 0043: 彻底移除 box_flows，建立独立的 barcode_labels 条码标签主档表，并同步更新外键与 recovery_cases CHECK 约束

CREATE TABLE IF NOT EXISTS barcode_labels (
    barcode TEXT NOT NULL PRIMARY KEY,
    work_order_code TEXT NULL,
    finished_material_code TEXT NULL,
    finished_material_name TEXT NULL,
    produced_at TEXT NULL,
    gross_weight_kg NUMERIC NULL,
    net_weight_kg NUMERIC NULL,
    weight_kg NUMERIC NULL,
    remark TEXT NULL,
    source TEXT NOT NULL DEFAULT 'LineScan' CHECK (source IN ('MesSync', 'ExcelImport', 'LineScan', 'Manual')),
    material_binding_status TEXT NOT NULL DEFAULT 'Pending' CHECK (material_binding_status IN ('Pending', 'Bound')),
    label_status TEXT NOT NULL DEFAULT 'Created' CHECK (label_status IN ('Created', 'InProgress', 'Completed', 'Ng', 'Voided')),
    line_stage TEXT NOT NULL DEFAULT 'Idle' CHECK (line_stage IN (
        'Idle', 'Identified', 'Weighing', 'Judged', 'Weighed', 'RejectedNg',
        'Routing', 'RouteCommitted', 'Routed', 'Picking', 'HeldByRobot', 'Placing', 'Placed', 'Blocked'
    )),
    mes_synced_at TEXT NULL,
    raw_text TEXT NULL,
    raw_metadata_json TEXT NULL,
    batch_id TEXT NULL,
    recipe_version_id TEXT NULL,
    recipe_snapshot_json TEXT NULL,
    weight_unit TEXT NULL,
    weight_quality TEXT NOT NULL DEFAULT 'Unknown',
    weight_freshness TEXT NOT NULL DEFAULT 'Unknown',
    weight_stable INTEGER NOT NULL DEFAULT 0,
    weight_observed_at TEXT NULL,
    policy_version TEXT NULL,
    deviation_kg NUMERIC NULL,
    deviation_percent NUMERIC NULL,
    verdict TEXT NULL,
    judgment_reason TEXT NULL,
    route TEXT NULL CHECK (route IN ('Upper', 'Lower', 'Manual')),
    routing_policy_version TEXT NULL,
    routed_at TEXT NULL,
    blocked_reason TEXT NULL,
    block_detail TEXT NULL,
    created_by TEXT NULL,
    created_at TEXT NOT NULL,
    identified_at TEXT NULL,
    updated_at TEXT NOT NULL,
    ended_at TEXT NULL,
    version INTEGER NOT NULL DEFAULT 1 CHECK (version >= 1)
);

-- 迁移旧 box_flows 存量数据至 barcode_labels
INSERT INTO barcode_labels (
    barcode, work_order_code, finished_material_code, finished_material_name, produced_at,
    gross_weight_kg, net_weight_kg, weight_kg, remark,
    source, material_binding_status, label_status, line_stage,
    mes_synced_at, raw_text, raw_metadata_json,
    batch_id, recipe_version_id, recipe_snapshot_json,
    weight_unit, weight_quality, weight_freshness, weight_stable, weight_observed_at,
    policy_version, deviation_kg, deviation_percent, verdict, judgment_reason,
    route, routing_policy_version, routed_at,
    blocked_reason, block_detail,
    created_by, created_at, identified_at, updated_at, ended_at, version
)
SELECT
    barcode,
    NULL,
    CASE WHEN recipe_snapshot_json IS NOT NULL AND recipe_snapshot_json <> ''
         THEN json_extract(recipe_snapshot_json, '$.finishedMaterialCode')
         ELSE NULL END,
    CASE WHEN recipe_snapshot_json IS NOT NULL AND recipe_snapshot_json <> ''
         THEN json_extract(recipe_snapshot_json, '$.recipeName')
         ELSE NULL END,
    produced_at,
    gross_weight_kg,
    net_weight_kg,
    weight_kg,
    judgment_reason,
    'LineScan',
    CASE WHEN material_binding_status IN ('Pending', 'Bound') THEN material_binding_status ELSE 'Bound' END,
    CASE
        WHEN stage = 'Placed' THEN 'Completed'
        WHEN stage = 'RejectedNg' THEN 'Ng'
        ELSE 'InProgress'
    END,
    stage,
    NULL,
    raw_text,
    raw_metadata_json,
    batch_id,
    NULLIF(recipe_version_id, ''),
    NULLIF(recipe_snapshot_json, ''),
    weight_unit,
    weight_quality,
    weight_freshness,
    weight_stable,
    weight_observed_at,
    policy_version,
    deviation_kg,
    deviation_percent,
    verdict,
    judgment_reason,
    route,
    routing_policy_version,
    routed_at,
    blocked_reason,
    block_detail,
    NULL,
    identified_at,
    identified_at,
    updated_at,
    ended_at,
    version
FROM box_flows;

-- 重建 pick_tasks 以更新外键指向 barcode_labels
CREATE TABLE pick_tasks_new (
    task_id TEXT NOT NULL PRIMARY KEY,
    barcode TEXT NOT NULL,
    area TEXT NOT NULL CHECK (area IN ('Upper', 'Lower')),
    robot_id TEXT NOT NULL,
    pick_req_seq INTEGER NOT NULL CHECK (pick_req_seq >= 0),
    task_seq INTEGER NULL,
    status TEXT NOT NULL CHECK (status IN ('Planned', 'Submitted', 'Executing', 'Done', 'Failed', 'Unknown')),
    version INTEGER NOT NULL CHECK (version >= 1),
    failure_detail TEXT NULL,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    finished_at TEXT NULL,
    FOREIGN KEY (barcode) REFERENCES barcode_labels(barcode)
);
INSERT INTO pick_tasks_new SELECT * FROM pick_tasks;
DROP TABLE pick_tasks;
ALTER TABLE pick_tasks_new RENAME TO pick_tasks;
CREATE INDEX IF NOT EXISTS ix_pick_tasks_robot_status ON pick_tasks(robot_id, status, updated_at DESC);
CREATE INDEX IF NOT EXISTS ix_pick_tasks_barcode ON pick_tasks(barcode, updated_at DESC);

-- 重建 place_tasks 以更新外键指向 barcode_labels
CREATE TABLE place_tasks_new (
    task_id TEXT NOT NULL PRIMARY KEY,
    barcode TEXT NOT NULL,
    area TEXT NOT NULL CHECK (area IN ('Upper', 'Lower')),
    robot_id TEXT NOT NULL,
    pallet_station_id TEXT NOT NULL,
    global_sequence INTEGER NOT NULL CHECK (global_sequence > 0),
    layer_number INTEGER NOT NULL CHECK (layer_number > 0),
    placement_id TEXT NOT NULL,
    task_seq INTEGER NULL,
    status TEXT NOT NULL CHECK (status IN ('Planned', 'Submitted', 'Executing', 'Done', 'Failed', 'Unknown')),
    version INTEGER NOT NULL CHECK (version >= 1),
    failure_detail TEXT NULL,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    finished_at TEXT NULL,
    FOREIGN KEY (barcode) REFERENCES barcode_labels(barcode),
    FOREIGN KEY (pallet_station_id) REFERENCES pallet_stations(pallet_station_id)
);
INSERT INTO place_tasks_new SELECT * FROM place_tasks;
DROP TABLE place_tasks;
ALTER TABLE place_tasks_new RENAME TO place_tasks;
CREATE INDEX IF NOT EXISTS ix_place_tasks_robot_status ON place_tasks(robot_id, status, updated_at DESC);
CREATE INDEX IF NOT EXISTS ix_place_tasks_barcode ON place_tasks(barcode, updated_at DESC);

-- 重建 recovery_cases 以将 BoxFlow/BoxFlowBlocked 约束更新为 BarcodeLabel/BarcodeLabelBlocked
CREATE TABLE recovery_cases_new (
    case_id TEXT NOT NULL PRIMARY KEY,
    target_kind TEXT NOT NULL CHECK (target_kind IN ('PickTask', 'PlaceTask', 'BarcodeLabel')),
    target_id TEXT NOT NULL,
    barcode TEXT NULL,
    reason TEXT NOT NULL CHECK (reason IN ('RobotTaskUnknown', 'HeldByRobotStalled', 'BarcodeLabelBlocked')),
    reason_detail TEXT NOT NULL,
    status TEXT NOT NULL CHECK (status IN ('Open', 'Resolved', 'Cancelled')),
    verdict TEXT NULL CHECK (verdict IN ('ConfirmedStillAtPickStation', 'ConfirmedHeldByRobot', 'ConfirmedPlaced')),
    resolved_by TEXT NULL,
    resolution_reason TEXT NULL,
    version INTEGER NOT NULL CHECK (version >= 1),
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    resolved_at TEXT NULL
);
INSERT INTO recovery_cases_new (
    case_id, target_kind, target_id, barcode, reason, reason_detail,
    status, verdict, resolved_by, resolution_reason, version, created_at, updated_at, resolved_at
)
SELECT
    case_id,
    CASE WHEN target_kind = 'BoxFlow' THEN 'BarcodeLabel' ELSE target_kind END,
    target_id,
    barcode,
    CASE WHEN reason = 'BoxFlowBlocked' THEN 'BarcodeLabelBlocked' ELSE reason END,
    reason_detail,
    status, verdict, resolved_by, resolution_reason, version, created_at, updated_at, resolved_at
FROM recovery_cases;
DROP TABLE recovery_cases;
ALTER TABLE recovery_cases_new RENAME TO recovery_cases;
CREATE INDEX IF NOT EXISTS ix_recovery_cases_target ON recovery_cases(target_kind, target_id, status);
CREATE INDEX IF NOT EXISTS ix_recovery_cases_status_updated ON recovery_cases(status, updated_at DESC);

-- 彻底删除 box_flows 表
DROP TABLE IF EXISTS box_flows;

-- 建立 barcode_labels 核心业务索引
CREATE INDEX IF NOT EXISTS ix_barcode_labels_status_updated
ON barcode_labels(label_status, updated_at DESC, barcode DESC);

CREATE INDEX IF NOT EXISTS ix_barcode_labels_binding_source
ON barcode_labels(material_binding_status, source);

CREATE INDEX IF NOT EXISTS ix_barcode_labels_work_order
ON barcode_labels(work_order_code, updated_at DESC);
