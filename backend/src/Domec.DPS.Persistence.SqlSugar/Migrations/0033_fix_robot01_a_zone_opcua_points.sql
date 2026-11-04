-- Migration 0033: Fix ROBOT-01 A-Zone OPC UA point addresses from "读取B区变量" to "读取A区变量"
UPDATE device_ledger
SET
    binding_profile = REPLACE(binding_profile, '\"读取B区变量\"', '\"读取A区变量\"'),
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id = 'ROBOT-01';

-- 同步更新 ROBOT-01 当前活动快照资产
UPDATE device_config_assets
SET
    content_json = (SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-01')
WHERE asset_key = 'ROBOT-01/binding';
