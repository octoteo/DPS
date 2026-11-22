-- Migration 0032: Add Z-axis kinematic safety configuration parameters
INSERT OR IGNORE INTO system_configs (code, name, value, group_code, is_system, order_no, remark, version, updated_by, updated_at)
VALUES
    ('kinematics.z.lowInterferenceThreshold', '低位工件防撞门限', '1000', 'kinematics', 1, 310, '垂直升降轴低位防撞干涉门限 (mm)，下降深度超过此值触发低位互锁限制水平高速', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('kinematics.z.safeElevation', '安全跨越与避让标高', '0', 'kinematics', 1, 320, '垂直升降轴顶端最高安全标高 (0 mm)，回原点与平移避让安全高度', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('kinematics.z.hysteresisBuffer', '防抖滞环缓冲距离', '20', 'kinematics', 1, 330, '临界防振荡滞环（解除干涉需达到门限 + 滞环）', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('kinematics.z.standbyElevation', '默认待料停泊标高', '0', 'kinematics', 1, 340, '垂直升降轴默认待料停泊标高 (0 mm)，一键回待料位顶端安全高度', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
