-- Migration 0040: Align Watchdog.Heartbeat data type from Int16 to Int32 for ROBOT-01 and ROBOT-02
UPDATE device_ledger
SET
    binding_profile = REPLACE(binding_profile, '"Watchdog.Heartbeat":{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"上位机在线状态\"","dataType":"Int16"}', '"Watchdog.Heartbeat":{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"上位机在线状态\"","dataType":"Int32"}'),
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id IN ('ROBOT-01', 'ROBOT-02');

-- 同步更新活动快照资产
UPDATE device_config_assets
SET
    content_json = (SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-01')
WHERE asset_key = 'ROBOT-01/binding';

UPDATE device_config_assets
SET
    content_json = (SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-02')
WHERE asset_key = 'ROBOT-02/binding';
