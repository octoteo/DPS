-- 0050: 抓取位整箱坐标规划与码垛任务坐标持久化
--
-- 背景：
-- 1. pick_tasks / place_tasks 从未持久化坐标与吸盘参数，进程重启后任务坐标被零值重建，
--    机械手 ReplyRequest 的镜像比对必然失配，产生假告警与错误的 PlaceDone(Fail)。
-- 2. 抓取位标定原先只有「示教点」语义（XYZR），无法表达「挡停端面 + 单侧靠边面 + 输送承载面」
--    三面交点与箱内方向，取料坐标只能回退固定值。
--
-- 本迁移只新增列与索引，不改写既有数据含义：历史示教点保持原值并标记为 LegacyTeachPoint。

-- 1. 码垛任务坐标与规划快照
ALTER TABLE pick_tasks ADD COLUMN pick_coord_x REAL NULL;
ALTER TABLE pick_tasks ADD COLUMN pick_coord_y REAL NULL;
ALTER TABLE pick_tasks ADD COLUMN pick_coord_z REAL NULL;
ALTER TABLE pick_tasks ADD COLUMN pick_coord_r REAL NULL;
ALTER TABLE pick_tasks ADD COLUMN suction_cups INTEGER NULL;
ALTER TABLE pick_tasks ADD COLUMN box_length_mm REAL NULL;
ALTER TABLE pick_tasks ADD COLUMN box_width_mm REAL NULL;
ALTER TABLE pick_tasks ADD COLUMN box_height_mm REAL NULL;
ALTER TABLE pick_tasks ADD COLUMN station_id TEXT NULL;

ALTER TABLE place_tasks ADD COLUMN pre_place_coord_x REAL NULL;
ALTER TABLE place_tasks ADD COLUMN pre_place_coord_y REAL NULL;
ALTER TABLE place_tasks ADD COLUMN pre_place_coord_z REAL NULL;
ALTER TABLE place_tasks ADD COLUMN pre_place_coord_r REAL NULL;
ALTER TABLE place_tasks ADD COLUMN target_coord_x REAL NULL;
ALTER TABLE place_tasks ADD COLUMN target_coord_y REAL NULL;
ALTER TABLE place_tasks ADD COLUMN target_coord_z REAL NULL;
ALTER TABLE place_tasks ADD COLUMN target_coord_r REAL NULL;
ALTER TABLE place_tasks ADD COLUMN suction_cups INTEGER NULL;
ALTER TABLE place_tasks ADD COLUMN pallet_code TEXT NULL;
ALTER TABLE place_tasks ADD COLUMN total_layers INTEGER NULL;
ALTER TABLE place_tasks ADD COLUMN total_boxes INTEGER NULL;
ALTER TABLE place_tasks ADD COLUMN pallet_cycle_id TEXT NULL;

CREATE INDEX ix_pick_tasks_station_status ON pick_tasks(station_id, status, updated_at DESC);
CREATE INDEX ix_place_tasks_pallet_cycle ON place_tasks(pallet_cycle_id, updated_at DESC);

-- 2. 抓取位标定升级为「定位面」语义
--    frame_kind: LegacyTeachPoint（历史示教点，仅作记录）/ LocatingFaces（已按三面交点确认）
--    u/v 为从定位面指向箱内的水平单位向量角度（度）；approach_r 为入口抓取姿态基准角（度）
ALTER TABLE pallet_station_calibrations ADD COLUMN frame_kind TEXT NOT NULL DEFAULT 'LegacyTeachPoint';
ALTER TABLE pallet_station_calibrations ADD COLUMN inward_u_deg REAL NULL;
ALTER TABLE pallet_station_calibrations ADD COLUMN inward_v_deg REAL NULL;
ALTER TABLE pallet_station_calibrations ADD COLUMN approach_r_deg REAL NULL;
ALTER TABLE pallet_station_calibrations ADD COLUMN entry_swap_lw INTEGER NOT NULL DEFAULT 0;

-- 3. 抓取位到位周期：DataReady 与 PickRequest 按同工位、同到位周期汇合
CREATE TABLE conveyor_arrival_cycles (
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
    status TEXT NOT NULL CHECK (status IN ('AwaitingData', 'AwaitingPick', 'Planning', 'PickDispatched', 'PickDone', 'Closed', 'Blocked')),
    blocked_reason TEXT NULL,
    block_detail TEXT NULL,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    version INTEGER NOT NULL CHECK (version >= 1)
);

CREATE UNIQUE INDEX ux_conveyor_arrival_cycle
ON conveyor_arrival_cycles(station_point, cycle_id);
CREATE INDEX ix_conveyor_arrival_status
ON conveyor_arrival_cycles(status, updated_at DESC);
CREATE INDEX ix_conveyor_arrival_barcode
ON conveyor_arrival_cycles(barcode, updated_at DESC);

-- 4. 存量活动托盘周期的容量预占以「工位 + 周期」表达，补建在途索引
CREATE INDEX ix_barcode_labels_reserved_station
ON barcode_labels(reserved_pallet_station_id, line_stage)
WHERE reserved_pallet_station_id IS NOT NULL;
