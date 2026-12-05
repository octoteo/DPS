-- Migration 0047: Add global reauthentication toggle and 3012 scale commissioning pass-through configs
INSERT OR IGNORE INTO system_configs (
    code, name, value, group_code, is_system, order_no, remark, version, updated_by, updated_at
) VALUES
(
    'security.reauthentication.enabled',
    '高风险操作再次认证',
    'true',
    'security',
    1,
    30,
    '开启（true）时执行高风险工程或安全命令前须完成管理员密码再次认证；设为 false 后全局禁用再次认证校验与弹窗。',
    1,
    'system:bootstrap',
    strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
),
(
    'process.weight.commissioningPass',
    '3012 称重调试放行',
    'false',
    'process',
    1,
    70,
    '产线联调时设为 true，3012 称重超差、读数异常或未匹配条码均回写放行（保留原始异常事实供人工区核对）；常规生产须保持 false。',
    1,
    'system:bootstrap',
    strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
);

DELETE FROM system_configs WHERE code = 'security.highRisk.doubleConfirm';
