-- 0028_label_management_payload_and_manual_routing.sql
-- 标签管理载荷字段、放宽 S2 路由 Manual 域、默认配方标记、在途活动索引与通用 MES 系统配置

CREATE TABLE box_flows_new (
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
    FOREIGN KEY (batch_id) REFERENCES batches(batch_id)
);

INSERT INTO box_flows_new (
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, qr_result_seq, scale_req_seq, weight_result_seq,
    routing_req_seq, route, routing_policy_version, route_result_seq, routed_at,
    weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    weight_observed_at, policy_version, deviation_kg, deviation_percent,
    verdict, judgment_reason, blocked_reason, block_detail,
    identified_at, updated_at, ended_at,
    gross_weight_kg, net_weight_kg, material_binding_status)
SELECT
    barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
    qr_req_seq, qr_result_seq, scale_req_seq, weight_result_seq,
    routing_req_seq, route, routing_policy_version, route_result_seq, routed_at,
    weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
    weight_observed_at, policy_version, deviation_kg, deviation_percent,
    verdict, judgment_reason, blocked_reason, block_detail,
    identified_at, updated_at, ended_at,
    NULL, NULL, 'Bound'
FROM box_flows;

DROP TABLE box_flows;

ALTER TABLE box_flows_new RENAME TO box_flows;

CREATE INDEX IF NOT EXISTS ix_box_flows_stage_updated
ON box_flows(stage, updated_at DESC, barcode DESC);

CREATE INDEX IF NOT EXISTS ix_box_flows_active
ON box_flows(stage, material_binding_status);

ALTER TABLE recipe_versions ADD COLUMN is_default INTEGER NOT NULL DEFAULT 0;

INSERT OR IGNORE INTO system_configs (code, name, value, group_code, is_system, order_no, remark, version, updated_by, updated_at)
VALUES
    ('Mes.Integration.Enabled', 'MES集成启用开关', 'false', 'Integration', 1, 10, '是否在S1扫码时实时与工厂MES/ERP交互富化物料信息', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('Mes.Integration.BaseUrl', 'MES服务基础接口地址', 'http://127.0.0.1:8080', 'Integration', 1, 20, 'MES API 基础 URL', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('Mes.Integration.ApiKey', 'MES接口访问秘钥', '', 'Integration', 1, 30, 'MES 认证 ApiKey', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('Mes.Integration.SecretKey', 'MES接口签名私钥', '', 'Integration', 1, 40, 'MES 认证 SecretKey', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('Mes.Integration.TimeoutMs', 'MES接口超时时间(毫秒)', '3000', 'Integration', 1, 50, 'MES 请求超时毫秒数', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
