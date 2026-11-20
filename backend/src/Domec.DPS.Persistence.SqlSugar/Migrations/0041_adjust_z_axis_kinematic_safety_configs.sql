-- Migration 0041: Adjust Z-axis kinematic safety parameters for top-zero coordinate system
UPDATE system_configs
SET
    value = '0',
    remark = '垂直升降轴顶端最高安全标高 (mm)，回原点与平移避让安全高度',
    updated_at = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE code = 'kinematics.z.safeElevation';

UPDATE system_configs
SET
    value = '0',
    remark = '垂直升降轴默认待料停泊标高 (mm)，一键回待料位顶端安全高度',
    updated_at = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE code = 'kinematics.z.standbyElevation';

UPDATE system_configs
SET
    value = '1000',
    remark = '垂直升降轴低位防撞干涉门限 (mm)，下降深度超过此值触发低位互锁限制水平高速',
    updated_at = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE code = 'kinematics.z.lowInterferenceThreshold';

UPDATE system_configs
SET
    value = '20',
    remark = '临界防振荡滞环 (mm)，解除干涉需上升至门限减去滞环 (<= 980mm)',
    updated_at = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE code = 'kinematics.z.hysteresisBuffer';
