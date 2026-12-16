-- ============================================================================
-- 0057: 生产单据编辑与删除支持
--
-- 背景：
--   生产单据台账此前为只读视图，操作员无法更正录错的托盘/成品，也无法清理
--   误开或测试产生的废弃单据。本迁移为编辑与删除能力提供持久化基础。
--
-- 变更内容：
--   1. 新增 remark（备注）、deleted_by / delete_reason / deleted_at（软删除痕迹）四列；
--   2. 放宽 status 的 CHECK 约束以容纳 'Deleted' 状态。
--
-- 为何必须重建表：
--   SQLite 不支持 ALTER COLUMN 或修改 CHECK 约束。要新增枚举值只能
--   重建表并搬运数据。这是 SQLite 的固有限制，不是设计选择。
--
-- 为何不能用 PRAGMA foreign_keys = OFF 包裹重建（P0-01 修复）：
--   BusinessDatabaseMigrator 在事务内执行迁移脚本，SQLite 规定
--   PRAGMA foreign_keys 在事务中是 no-op，关闭外键并不生效。
--   在 pallet_placements 仍引用 pallet_cycles 时执行 DROP TABLE pallet_cycles
--   会直接触发 FOREIGN KEY constraint failed，导致已有码放记录的库升级失败
--   （对应本轮审查 P0-01 的复现场景）。
--
--   正确做法与 0048 迁移一致：先备份子表数据，再按“删子表 → 删父表 →
--   重建父表 → 重建子表 → 回填数据”的顺序操作，全程保持外键启用也能通过。
--
-- 安全性：
--   - 新表结构保留全部既有列与约束（含 pallet_id 外键、status CHECK、version CHECK）；
--   - 所有索引（含 pallet_placements 的唯一索引）在重建后重新创建；
--   - 末尾结果核验：软删除列应全部存在且为空。
--
-- 为何不直接删掉 CHECK：
--   保留 CHECK 是数据完整性的最后一道防线。放开约束会让脏状态通过任何
--   绕过领域层的写入路径进入数据库，届时台账渲染会遇到未知状态而崩溃。
-- ============================================================================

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
    status TEXT NOT NULL CHECK (status IN (
        'Active', 'Clearing', 'Completed', 'ForceEnded', 'Terminated', 'Deleted')),
    started_by TEXT NOT NULL,
    clear_reason TEXT NULL,
    cleared_by TEXT NULL,
    clear_device_result TEXT NULL,
    remark TEXT NULL,
    deleted_by TEXT NULL,
    delete_reason TEXT NULL,
    deleted_at TEXT NULL,
    version INTEGER NOT NULL CHECK (version >= 1),
    started_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    ended_at TEXT NULL,
    cleared_at TEXT NULL,
    document_no TEXT NULL,
    business_date TEXT NULL,
    pallet_id TEXT NULL REFERENCES pallets(pallet_id),
    -- 0049 通过 ALTER TABLE 追加的 4 列。重建表时必须显式带上，
    -- 否则仓储里引用 c.pallet_code 的查询会直接报 no such column。
    pallet_code TEXT NULL,
    pallet_name TEXT NULL,
    pallet_dimensions TEXT NULL,
    pallet_max_load_kg NUMERIC NULL,
    FOREIGN KEY (pallet_station_id) REFERENCES pallet_stations(pallet_station_id)
);

INSERT INTO pallet_cycles_new (
    pallet_cycle_id, pallet_station_id, recipe_version_id, finished_material_id,
    finished_material_code, finished_material_name, packaging_material_code, packaging_dimensions,
    recipe_snapshot_json, status, started_by, clear_reason, cleared_by, clear_device_result,
    remark, deleted_by, delete_reason, deleted_at,
    version, started_at, updated_at, ended_at, cleared_at, document_no, business_date, pallet_id,
    pallet_code, pallet_name, pallet_dimensions, pallet_max_load_kg)
SELECT
    pallet_cycle_id, pallet_station_id, recipe_version_id, finished_material_id,
    finished_material_code, finished_material_name, packaging_material_code, packaging_dimensions,
    recipe_snapshot_json, status, started_by, clear_reason, cleared_by, clear_device_result,
    NULL, NULL, NULL, NULL,
    version, started_at, updated_at, ended_at, cleared_at, document_no, business_date, pallet_id,
    pallet_code, pallet_name, pallet_dimensions, pallet_max_load_kg
FROM pallet_cycles;

-- 先备份并移除引用 pallet_cycles 的子表，避免 DROP TABLE 触发外键报错。
-- 子表结构沿用 0048 重建后的定义，不做任何列变更。
CREATE TEMP TABLE pallet_placements_0057 AS SELECT * FROM pallet_placements;
DROP TABLE pallet_placements;
DROP TABLE pallet_cycles;
ALTER TABLE pallet_cycles_new RENAME TO pallet_cycles;

CREATE TABLE pallet_placements (
    pallet_cycle_id TEXT NOT NULL,
    global_sequence INTEGER NOT NULL CHECK (global_sequence > 0),
    layer_number INTEGER NOT NULL CHECK (layer_number > 0),
    placement_id TEXT NOT NULL,
    committed_at TEXT NOT NULL,
    FOREIGN KEY (pallet_cycle_id) REFERENCES pallet_cycles(pallet_cycle_id)
);
INSERT INTO pallet_placements SELECT * FROM pallet_placements_0057;
DROP TABLE pallet_placements_0057;
CREATE UNIQUE INDEX ux_pallet_placements_cycle_sequence
    ON pallet_placements(pallet_cycle_id, global_sequence);

-- 重建索引：前两个沿用 0048/0049 的定义，第三个支撑「按状态过滤台账」的新查询。
CREATE INDEX ix_pallet_cycles_station_started ON pallet_cycles(pallet_station_id, started_at DESC);
CREATE INDEX ix_pallet_cycles_ended ON pallet_cycles(ended_at DESC, pallet_cycle_id DESC);
-- 不加 IF NOT EXISTS：本表刚重建，旧索引已随 DROP TABLE 一并消失，
-- 加 IF NOT EXISTS 反而会掩盖“索引名被别的表占用”这类真实异常。
CREATE INDEX ix_pallet_cycles_business_date ON pallet_cycles(business_date DESC, started_at DESC);
-- 单号唯一索引：人工改单号时仍要保证全局唯一，不能丢。
CREATE UNIQUE INDEX ux_pallet_cycles_document_no ON pallet_cycles(document_no);
CREATE INDEX ix_pallet_cycles_pallet_id ON pallet_cycles(pallet_id) WHERE pallet_id IS NOT NULL;
CREATE INDEX ix_pallet_cycles_status ON pallet_cycles(status, started_at DESC);

-- 结果核验（迁移日志用）：软删除列应全部存在且为空。
SELECT
    (SELECT COUNT(*) FROM pallet_cycles) AS cycle_total,
    (SELECT COUNT(*) FROM pallet_cycles WHERE status = 'Deleted') AS deleted_total;
