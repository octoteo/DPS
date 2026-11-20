-- Migration 0037: Align ROBOT-01 & ROBOT-02 ledger connection profile with live Siemens S7-1500 PLC (192.168.105.20:4840)
UPDATE device_ledger
SET
    enabled = 1,
    protocol = 'OpcUa',
    connection_profile = '{"protocol":"OpcUa","host":"192.168.105.20","port":4840,"extraOptions":{"endpointUrl":"opc.tcp://192.168.105.20:4840/","securityPolicyUri":"http://opcfoundation.org/UA/SecurityPolicy#None","allowNoneSecurityPolicy":"true","keepAliveIntervalMs":"5000","reconnectPeriodMs":"5000"}}',
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id IN ('ROBOT-01', 'ROBOT-02');

-- 同步更新活动快照资产
UPDATE device_config_assets
SET content_json = (SELECT connection_profile FROM device_ledger WHERE device_id = 'ROBOT-01')
WHERE asset_key = 'ROBOT-01/connection';

UPDATE device_config_assets
SET content_json = (SELECT connection_profile FROM device_ledger WHERE device_id = 'ROBOT-02')
WHERE asset_key = 'ROBOT-02/connection';
