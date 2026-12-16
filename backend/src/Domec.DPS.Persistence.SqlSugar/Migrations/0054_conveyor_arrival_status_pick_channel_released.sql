-- 0054: 到位周期状态域补入 PickChannelReleased
--
-- 背景：
-- 0050 建表时 CHECK 仅允许 7 个状态。后续修复引入 PickChannelReleased 表示
-- 「持箱已提交且输送线回写/机械手通道复位均已确认」，但 SQLite 无法就地修改 CHECK 约束，
-- 主流程在续派前写该状态会被数据库拒绝（CHECK constraint failed），导致机械手持箱后放料指令无法派发。
--
-- 本迁移按标准重建流程重建 conveyor_arrival_cycles：保留全部历史数据与索引，只放宽状态域。

CREATE TABLE conveyor_arrival_cycles_new (
    arrival_cycle_id TEXT NOT NULL PRIMARY KEY,
    device_id TEXT NOT NULL,
    station_point TEXT NOT NULL,
    station_id TEXT NOT NULL,
    area TEXT NOT NULL CHECK (area IN ('Upper', 'Lower')),
    cycle_id TEXT NOT NULL,
    barcode TEXT NULL,
    gross_weight_kg REAL NULL,
    net_weight_kg REAL NULL,
    box_length_mm REAL NULL,
    box_width_mm REAL NULL,
    box_height_mm REAL NULL,
    quality_flag INTEGER NULL,
    data_ready_at TEXT NOT NULL,
    data_acked_at TEXT NULL,
    pick_requested_at TEXT NULL,
    pick_acknowledged_at TEXT NULL,
    pick_done_at TEXT NULL,
    status TEXT NOT NULL CHECK (status IN (
        'AwaitingData', 'AwaitingPick', 'Planning', 'PickDispatched',
        'PickDone', 'PickChannelReleased', 'Closed', 'Blocked')),
    blocked_reason TEXT NULL,
    block_detail TEXT NULL,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    version INTEGER NOT NULL CHECK (version >= 1)
);

INSERT INTO conveyor_arrival_cycles_new (
    arrival_cycle_id, device_id, station_point, station_id, area, cycle_id, barcode,
    gross_weight_kg, net_weight_kg, box_length_mm, box_width_mm, box_height_mm, quality_flag,
    data_ready_at, data_acked_at, pick_requested_at, pick_acknowledged_at, pick_done_at,
    status, blocked_reason, block_detail, created_at, updated_at, version)
SELECT
    arrival_cycle_id, device_id, station_point, station_id, area, cycle_id, barcode,
    gross_weight_kg, net_weight_kg, box_length_mm, box_width_mm, box_height_mm, quality_flag,
    data_ready_at, data_acked_at, pick_requested_at, pick_acknowledged_at, pick_done_at,
    status, blocked_reason, block_detail, created_at, updated_at, version
FROM conveyor_arrival_cycles;

DROP TABLE conveyor_arrival_cycles;

ALTER TABLE conveyor_arrival_cycles_new RENAME TO conveyor_arrival_cycles;

CREATE UNIQUE INDEX ux_conveyor_arrival_cycle
ON conveyor_arrival_cycles(station_point, cycle_id);
CREATE INDEX ix_conveyor_arrival_status
ON conveyor_arrival_cycles(status, updated_at DESC);
CREATE INDEX ix_conveyor_arrival_barcode
ON conveyor_arrival_cycles(barcode, updated_at DESC);
