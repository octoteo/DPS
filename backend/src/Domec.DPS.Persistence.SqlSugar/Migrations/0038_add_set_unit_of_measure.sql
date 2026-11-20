-- Migration 0038: Add 'set' (套) unit of measure to UnitOfMeasure dictionary
INSERT OR IGNORE INTO sys_dict_data (
    id, type_code, label, value, is_enabled, is_system, is_core, order_no, remark, version, updated_by, updated_at
) VALUES (
    '01920000-0000-7000-8000-000000000025', 'UnitOfMeasure', '套', 'set', 1, 1, 0, 15,
    '成套包装成品单位', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
);
