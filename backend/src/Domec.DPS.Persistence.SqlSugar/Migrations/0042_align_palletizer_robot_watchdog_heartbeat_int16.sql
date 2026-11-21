-- Migration 0042: Align Watchdog.Heartbeat data type to physical Siemens S7-1500 PLC Int16 for ROBOT-01 and ROBOT-02
UPDATE device_ledger
SET
    binding_profile = REPLACE(
        REPLACE(
            binding_profile,
            '"Watchdog.Heartbeat":{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"上位机在线状态\"","dataType":"Int32"}',
            '"Watchdog.Heartbeat":{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"上位机在线状态\"","dataType":"Int16"}'
        ),
        '"Watchdog.Heartbeat":{"kind":"Point","nodeId":"ns=3;s=\u0022\u4E0A\u4F4D\u673A\u8BFB\u5199\u53D8\u91CF\u0022.\u0022\u4E0A\u4F4D\u673A\u5728\u7EBF\u72B6\u6001\u0022","dataType":"Int32"}',
        '"Watchdog.Heartbeat":{"kind":"Point","nodeId":"ns=3;s=\u0022\u4E0A\u4F4D\u673A\u8BFB\u5199\u53D8\u91CF\u0022.\u0022\u4E0A\u4F4D\u673A\u5728\u7EBF\u72B6\u6001\u0022","dataType":"Int16"}'
    ),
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
