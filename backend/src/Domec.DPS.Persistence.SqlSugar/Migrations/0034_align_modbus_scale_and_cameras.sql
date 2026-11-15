-- Migration 0034: Align SCALE-01, CAM-01 and CAM-02 with Modbus TCP protocol and production field IP endpoints

-- 1. 更新 SCALE-01 动态称重机 (致远 ZNE-100TA 串口服务器接入，Modbus TCP 从站 1)
UPDATE device_ledger
SET
    name = '动态称重机',
    device_type = 'Scale',
    device_profile = 'Scale.V1',
    protocol = 'ModbusTcp',
    connection_profile = '{"host":"192.168.105.62","port":502,"extraOptions":{"unitId":1}}',
    binding_profile = '{"profileId":"Scale.V1.Modbus","protocol":"ModbusTcp","points":{"Status.Ready":{"area":"Coil","address":0,"dataType":"Bool"},"Status.Stable":{"area":"Coil","address":0,"dataType":"Bool"},"Status.Fault":{"area":"Coil","address":1,"dataType":"Bool"},"Data.Weight":{"area":"HoldingRegister","address":0,"dataType":"UInt16"},"Data.Unit":{"area":"HoldingRegister","address":0,"dataType":"String"}},"operations":{"Operation.Read":{"writeSequence":[0],"writeValues":[0]},"Operation.ReadStable":{"writeSequence":[0],"writeValues":[0]},"Operation.Zero":{"writeSequence":[0],"writeValues":[0]},"Operation.Tare":{"writeSequence":[0],"writeValues":[0]},"Operation.ClearTare":{"writeSequence":[0],"writeValues":[0]}}}',
    timing_profile = '{"pollIntervalMs":500,"timeoutMs":3000}',
    enabled = 1,
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id = 'SCALE-01';

-- 2. 更新 CAM-01 前置读码器 (海康读码器，Modbus TCP 从站 1)
UPDATE device_ledger
SET
    name = '前置二维码相机',
    device_type = 'BarcodeScanner',
    device_profile = 'CodeReader.V1',
    protocol = 'ModbusTcp',
    connection_profile = '{"host":"192.168.105.60","port":502,"extraOptions":{"unitId":1}}',
    binding_profile = '{"profileId":"CodeReader.V1.Modbus","protocol":"ModbusTcp","points":{"Status.Ready":{"area":"HoldingRegister","address":0,"dataType":"UInt16"},"Status.Fault":{"area":"HoldingRegister","address":1,"dataType":"UInt16"},"Data.LastCode":{"area":"HoldingRegister","address":3,"dataType":"String"},"Data.LastReadTime":{"area":"HoldingRegister","address":0,"dataType":"UInt16"}},"operations":{"Operation.Trigger":{"writeSequence":[0],"writeValues":[1]},"Operation.Reset":{"writeSequence":[0],"writeValues":[0]},"Operation.ChangeJob":{"writeSequence":[0],"writeValues":[0]}}}',
    timing_profile = '{"pollIntervalMs":500,"timeoutMs":3000}',
    enabled = 1,
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id = 'CAM-01';

-- 3. 更新 CAM-02 后置读码器 (海康读码器，Modbus TCP 从站 1)
UPDATE device_ledger
SET
    name = '后置二维码相机',
    device_type = 'BarcodeScanner',
    device_profile = 'CodeReader.V1',
    protocol = 'ModbusTcp',
    connection_profile = '{"host":"192.168.105.61","port":502,"extraOptions":{"unitId":1}}',
    binding_profile = '{"profileId":"CodeReader.V1.Modbus","protocol":"ModbusTcp","points":{"Status.Ready":{"area":"HoldingRegister","address":0,"dataType":"UInt16"},"Status.Fault":{"area":"HoldingRegister","address":1,"dataType":"UInt16"},"Data.LastCode":{"area":"HoldingRegister","address":3,"dataType":"String"},"Data.LastReadTime":{"area":"HoldingRegister","address":0,"dataType":"UInt16"}},"operations":{"Operation.Trigger":{"writeSequence":[0],"writeValues":[1]},"Operation.Reset":{"writeSequence":[0],"writeValues":[0]},"Operation.ChangeJob":{"writeSequence":[0],"writeValues":[0]}}}',
    timing_profile = '{"pollIntervalMs":500,"timeoutMs":3000}',
    enabled = 1,
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id = 'CAM-02';

-- 4. 同步更新设备配置快照资产 (device_config_assets)
INSERT OR REPLACE INTO device_config_assets (asset_key, kind, content_json, version, updated_at_utc)
VALUES
    ('SCALE-01/connection', 'ConnectionProfile', (SELECT connection_profile FROM device_ledger WHERE device_id = 'SCALE-01'), 1, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('SCALE-01/binding', 'BindingProfile', (SELECT binding_profile FROM device_ledger WHERE device_id = 'SCALE-01'), 1, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('CAM-01/connection', 'ConnectionProfile', (SELECT connection_profile FROM device_ledger WHERE device_id = 'CAM-01'), 1, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('CAM-01/binding', 'BindingProfile', (SELECT binding_profile FROM device_ledger WHERE device_id = 'CAM-01'), 1, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('CAM-02/connection', 'ConnectionProfile', (SELECT connection_profile FROM device_ledger WHERE device_id = 'CAM-02'), 1, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    ('CAM-02/binding', 'BindingProfile', (SELECT binding_profile FROM device_ledger WHERE device_id = 'CAM-02'), 1, strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));

-- 5. 初始化称重仪有效小数位数参数 (process.scale.decimals)
INSERT OR REPLACE INTO system_configs (code, name, value, group_code, is_system, order_no, remark, version, updated_by, updated_at)
VALUES (
    'process.scale.decimals',
    '称重仪有效小数位数',
    '3',
    'process',
    1,
    25,
    'Modbus称重仪原始寄存器整型读数的缩放小数位数(3代表0.001, 2代表0.01)',
    1,
    'system:bootstrap',
    strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
);
