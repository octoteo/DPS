-- Migration 0032: Add Z-axis kinematic safety configuration parameters
INSERT OR IGNORE INTO system_configs (code, name, value, group_code, is_system, order_no, remark, version, updated_by, updated_at)
VALUES
    ('kinematics.z.lowInterferenceThreshold', '低位工件防撞干涉门限', '500', 'kinematics', 1, 310, '低于此高度触发低位防撞互锁，水平轴禁止高速', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('kinematics.z.safeElevation', '安全跨越与避让标高', '850', 'kinematics', 1, 320, '水平全速平移标高与叉车离线避让安全高度', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('kinematics.z.hysteresisBuffer', '防抖滞环缓冲距离', '20', 'kinematics', 1, 330, '临界防振荡滞环（解除干涉需达到门限 + 滞环）', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('kinematics.z.standbyElevation', '默认待料停泊标高', '850', 'kinematics', 1, 340, '一键回待料位与回原点的安全抬升基准标高', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
