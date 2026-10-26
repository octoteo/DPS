-- 0028_label_management_payload_and_manual_routing.sql
-- 标签管理载荷字段、默认配方标记、在途活动索引与通用 MES 系统配置

ALTER TABLE box_flows ADD COLUMN gross_weight_kg REAL NULL;
ALTER TABLE box_flows ADD COLUMN net_weight_kg REAL NULL;
ALTER TABLE box_flows ADD COLUMN material_binding_status TEXT NOT NULL DEFAULT 'Bound';

ALTER TABLE recipe_versions ADD COLUMN is_default INTEGER NOT NULL DEFAULT 0;

CREATE INDEX IF NOT EXISTS ix_box_flows_active
ON box_flows(stage, material_binding_status);

INSERT OR IGNORE INTO system_configs (code, name, value, group_code, is_system, order_no, remark, version, updated_by, updated_at)
VALUES
    ('Mes.Integration.Enabled', 'MES集成启用开关', 'false', 'Integration', 1, 10, '是否在S1扫码时实时与工厂MES/ERP交互富化物料信息', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('Mes.Integration.BaseUrl', 'MES服务基础接口地址', 'http://127.0.0.1:8080', 'Integration', 1, 20, 'MES API 基础 URL', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('Mes.Integration.ApiKey', 'MES接口访问秘钥', '', 'Integration', 1, 30, 'MES 认证 ApiKey', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('Mes.Integration.SecretKey', 'MES接口签名私钥', '', 'Integration', 1, 40, 'MES 认证 SecretKey', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('Mes.Integration.TimeoutMs', 'MES接口超时时间(毫秒)', '3000', 'Integration', 1, 50, 'MES 请求超时毫秒数', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
