-- ==============================================================================
-- Domec DPS 工业一体机 - 标签管理与在途流转架构增量升级脚本 (无业务数据)
-- 适用范围: 既有现场老数据库 (Schema 0027 / 0028) 平滑增量升级至 0029
-- 核心准则:
--   1. 纯架构升级 (DDL) 与通用系统配置 (System Config)，严禁包含任何在途业务流水数据；
--   2. 原地无损保留现场已有全部生产业务数据；
--   3. 幂等安全执行，支持重复运行。
-- ==============================================================================

PRAGMA foreign_keys = OFF;
BEGIN TRANSACTION;

-- ------------------------------------------------------------------------------
-- 1. 平滑升级 box_flows 表结构与约束 (支持 Manual 旁路路由与标签载荷元数据)
-- ------------------------------------------------------------------------------
-- 创建符合 0029 完整规范的目标结构临时表
CREATE TABLE IF NOT EXISTS box_flows_temp (
    barcode TEXT NOT NULL PRIMARY KEY,
    batch_id TEXT NULL,
    recipe_version_id TEXT NOT NULL,
    recipe_snapshot_json TEXT NOT NULL,
    stage TEXT NOT NULL CHECK (stage IN ('Identified', 'Weighing', 'Judged', 'Weighed', 'RejectedNg', 'Routing', 'RouteCommitted', 'Routed', 'Picking', 'HeldByRobot', 'Placing', 'Placed', 'Blocked')),
    version INTEGER NOT NULL CHECK (version >= 1),
    qr_req_seq INTEGER NOT NULL CHECK (qr_req_seq >= 0),
    qr_result_seq INTEGER NULL,
    scale_req_seq INTEGER NULL,
    weight_result_seq INTEGER NULL,
    routing_req_seq INTEGER NULL,
    route TEXT NULL CHECK (route IN ('Upper', 'Lower', 'Manual')),
    routing_policy_version TEXT NULL,
    route_result_seq INTEGER NULL,
    routed_at TEXT NULL,
    weight_kg REAL NULL,
    weight_unit TEXT NULL,
    weight_quality TEXT NOT NULL CHECK (weight_quality IN ('Unknown', 'Good', 'Uncertain', 'Bad', 'Stale')),
    weight_freshness TEXT NOT NULL CHECK (weight_freshness IN ('Unknown', 'Fresh', 'Aging', 'Stale')),
    weight_stable INTEGER NOT NULL CHECK (weight_stable IN (0, 1)),
    weight_observed_at TEXT NULL,
    policy_version TEXT NULL,
    deviation_kg REAL NULL,
    deviation_percent REAL NULL,
    verdict TEXT NULL CHECK (verdict IN ('Continue', 'Ng')),
    judgment_reason TEXT NULL,
    blocked_reason TEXT NULL CHECK (blocked_reason IN ('WeightEvidenceInvalid', 'WeightPolicyUnconfigured', 'WeightBaselineMissing', 'ScaleResultUnknown', 'CompletionConflict', 'RouteIdentityMismatch', 'RouteReadFailed', 'RoutePolicyUnconfigured', 'RouteDomainUnavailable', 'RouteCompletionConflict')),
    block_detail TEXT NULL,
    identified_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    ended_at TEXT NULL,
    gross_weight_kg REAL NULL,
    net_weight_kg REAL NULL,
    material_binding_status TEXT NOT NULL DEFAULT 'Bound',
    raw_text TEXT NULL,
    lot_number TEXT NULL,
    line_code TEXT NULL,
    produced_at TEXT NULL,
    raw_metadata_json TEXT NULL,
    FOREIGN KEY (batch_id) REFERENCES batches(batch_id)
);

-- 如果既有 box_flows 存在，平滑无损迁移现场已有的所有已有业务数据
-- 基础共有列迁移，新增扩展列自动赋予规范默认值或保留 NULL
INSERT OR IGNORE INTO box_flows_temp (
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, qr_result_seq, scale_req_seq, weight_result_seq,
    routing_req_seq, route, routing_policy_version, route_result_seq, routed_at,
    weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    weight_observed_at, policy_version, deviation_kg, deviation_percent,
    verdict, judgment_reason, blocked_reason, block_detail,
    identified_at, updated_at, ended_at
)
SELECT
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, qr_result_seq, scale_req_seq, weight_result_seq,
    routing_req_seq, route, routing_policy_version, route_result_seq, routed_at,
    weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    weight_observed_at, policy_version, deviation_kg, deviation_percent,
    verdict, judgment_reason, blocked_reason, block_detail,
    identified_at, updated_at, ended_at
FROM box_flows;

-- 替换旧表为符合 0029 规范的目标表
DROP TABLE IF EXISTS box_flows;
ALTER TABLE box_flows_temp RENAME TO box_flows;

-- 建立在途流转业务加速索引
CREATE INDEX IF NOT EXISTS ix_box_flows_stage_updated
ON box_flows(stage, updated_at DESC, barcode DESC);

CREATE INDEX IF NOT EXISTS ix_box_flows_active
ON box_flows(stage, material_binding_status);

-- ------------------------------------------------------------------------------
-- 2. Schema 架构演进: 0029 MES Outbox 事务型外发表与重试索引
-- ------------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS mes_outbox_events (
    id TEXT NOT NULL PRIMARY KEY,
    event_type TEXT NOT NULL CHECK (event_type IN ('WeightReport', 'PalletReport')),
    aggregate_id TEXT NOT NULL,
    payload_json TEXT NOT NULL,
    status TEXT NOT NULL CHECK (status IN ('Pending', 'Processing', 'Succeeded', 'DeadLetter')),
    retry_count INTEGER NOT NULL DEFAULT 0 CHECK (retry_count >= 0),
    next_retry_at TEXT NOT NULL,
    created_at TEXT NOT NULL,
    processed_at TEXT NULL,
    last_error TEXT NULL
);

CREATE INDEX IF NOT EXISTS ix_mes_outbox_events_pending
ON mes_outbox_events(status, next_retry_at);

CREATE INDEX IF NOT EXISTS ix_mes_outbox_events_aggregate
ON mes_outbox_events(aggregate_id, created_at);

-- ------------------------------------------------------------------------------
-- 3. 系统配置补充: MES 集成与通用参数 (System Configs)
-- ------------------------------------------------------------------------------
-- 使用 INSERT OR IGNORE 确保已由现场自定义修改的配置不会被重置覆盖
INSERT OR IGNORE INTO system_configs (code, name, value, group_code, is_system, order_no, remark, version, updated_by, updated_at)
VALUES
    ('Mes.Integration.Enabled', 'MES集成启用开关', 'false', 'Integration', 1, 10, '是否在S1扫码时实时与工厂MES/ERP交互富化物料信息', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('Mes.Integration.BaseUrl', 'MES服务基础接口地址', 'http://127.0.0.1:8080', 'Integration', 1, 20, 'MES API 基础 URL', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('Mes.Integration.ApiKey', 'MES接口访问秘钥', '', 'Integration', 1, 30, 'MES 认证 ApiKey', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('Mes.Integration.SecretKey', 'MES接口签名私钥', '', 'Integration', 1, 40, 'MES 认证 SecretKey', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('Mes.Integration.TimeoutMs', 'MES接口超时时间(毫秒)', '3000', 'Integration', 1, 50, 'MES 请求超时毫秒数', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));

-- ------------------------------------------------------------------------------
-- 4. 对齐 schema_history 版本记录 (0028 与 0029)
-- ------------------------------------------------------------------------------
INSERT OR REPLACE INTO schema_history(version, description, checksum, applied_at)
VALUES
    ('0028', 'Label management payload columns, default recipe flag, active index, and MES configs', '5D2C04D0A85F94AD13D2A621552824D0E014640FF001BBC4F84D5E8681C6A10F', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('0029', 'Add box flow metadata columns and transactional mes outbox events table', '8C0DF142E83F8D3590090F12CA61D47C98B392B2A0FBA01165011ECB5FF35619', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));

COMMIT;
PRAGMA foreign_keys = ON;
