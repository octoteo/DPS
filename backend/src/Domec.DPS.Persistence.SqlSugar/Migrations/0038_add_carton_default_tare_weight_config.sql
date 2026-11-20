-- Migration 0038: Add carton default tare weight online system configuration
INSERT OR REPLACE INTO system_configs (
    code, name, value, group_code, is_system, order_no, remark, version, updated_by, updated_at
) VALUES (
    'process.carton.defaultTareWeightKg',
    '纸箱默认标称皮重',
    '1.0',
    'process',
    0,
    65,
    '当包装纸箱 BOM 差异数据缺失、为负或异常时回退采用的在线标称皮重 (kg)',
    1,
    'system:bootstrap',
    strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
);
