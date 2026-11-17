-- Migration 0035: Align CONVEYOR-01 ledger and points with live Siemens S7-1500 PLC (192.168.105.50:4840)
UPDATE device_ledger
SET
    name = '主输送线',
    enabled = 1,
    protocol = 'OpcUa',
    connection_profile = '{"protocol":"OpcUa","host":"192.168.105.50","port":4840,"extraOptions":{"endpointUrl":"opc.tcp://192.168.105.50:4840/","securityPolicyUri":"http://opcfoundation.org/UA/SecurityPolicy#None","allowNoneSecurityPolicy":"true"}}',
    binding_profile = '{"profileId":"Conveyor.V1.OpcUa","protocol":"OpcUa","points":{"Watchdog.LocalHeartbeat":{"nodeId":"ns=3;s=\"PLC_TO\".\"本站通讯心跳\""},"Watchdog.RemoteHeartbeat":{"nodeId":"ns=3;s=\"TO_PLC\".\"远程通讯心跳\""},"Recipe.BoxLength":{"nodeId":"ns=3;s=\"TO_PLC\".\"箱子长度\""},"Recipe.BoxWidth":{"nodeId":"ns=3;s=\"TO_PLC\".\"箱子宽度\""},"Recipe.BoxHeight":{"nodeId":"ns=3;s=\"TO_PLC\".\"箱子高度\""},"Station3011.ScanRequest":{"nodeId":"ns=3;s=\"PLC_TO\".\"3011扫码请求\""},"Station3011.ScanDone":{"nodeId":"ns=3;s=\"TO_PLC\".\"3011扫码完成\""},"Station3011.ScanFailed":{"nodeId":"ns=3;s=\"TO_PLC\".\"3011扫码失败\""},"Station3011.Barcode":{"nodeId":"ns=3;s=\"TO_PLC\".\"3011条码\""},"Station3012.ScaleRequest":{"nodeId":"ns=3;s=\"PLC_TO\".\"3012称重请求\""},"Station3012.DataRequest":{"nodeId":"ns=3;s=\"PLC_TO\".\"3012数据请求\""},"Station3012.DataAck":{"nodeId":"ns=3;s=\"PLC_TO\".\"3012数据接收完成\""},"Station3012.ScaleDone":{"nodeId":"ns=3;s=\"TO_PLC\".\"3012称重完成\""},"Station3012.GrossWeight":{"nodeId":"ns=3;s=\"TO_PLC\".\"毛重\""},"Station3012.NetWeight":{"nodeId":"ns=3;s=\"TO_PLC\".\"净重\""},"Station3012.QualityFlag":{"nodeId":"ns=3;s=\"TO_PLC\".\"3012不良品标识\""},"Station3022.ScanRequest":{"nodeId":"ns=3;s=\"PLC_TO\".\"3022扫码请求\""},"Station3022.DataRequest":{"nodeId":"ns=3;s=\"PLC_TO\".\"3022数据请求\""},"Station3022.DataAck":{"nodeId":"ns=3;s=\"PLC_TO\".\"3022数据接收完成\""},"Station3022.ScanDone":{"nodeId":"ns=3;s=\"TO_PLC\".\"3022扫码完成\""},"Station3022.Barcode":{"nodeId":"ns=3;s=\"TO_PLC\".\"3022条码\""},"Station3026.Destination":{"nodeId":"ns=3;s=\"TO_PLC\".\"3026目的地\""},"Station3028.DataReady":{"nodeId":"ns=3;s=\"PLC_TO\".\"3028数据发送\""},"Station3028.PickRequest":{"nodeId":"ns=3;s=\"PLC_TO\".\"3028取料请求\""},"Station3028.Barcode":{"nodeId":"ns=3;s=\"PLC_TO\".\"3028条码\""},"Station3028.GrossWeight":{"nodeId":"ns=3;s=\"PLC_TO\".\"3028毛重\""},"Station3028.NetWeight":{"nodeId":"ns=3;s=\"PLC_TO\".\"3028净重\""},"Station3028.BoxLength":{"nodeId":"ns=3;s=\"PLC_TO\".\"3028箱子长度\""},"Station3028.BoxWidth":{"nodeId":"ns=3;s=\"PLC_TO\".\"3028箱子宽度\""},"Station3028.BoxHeight":{"nodeId":"ns=3;s=\"PLC_TO\".\"3028箱子高度\""},"Station3028.DataAck":{"nodeId":"ns=3;s=\"TO_PLC\".\"3028数据接收完成\""},"Station3028.PickDone":{"nodeId":"ns=3;s=\"TO_PLC\".\"3028取料完成\""},"Station3028.QualityFlag":{"nodeId":"ns=3;s=\"TO_PLC\".\"3028不良品标识\""},"Station3032.DataReady":{"nodeId":"ns=3;s=\"PLC_TO\".\"3032数据发送\""},"Station3032.PickRequest":{"nodeId":"ns=3;s=\"PLC_TO\".\"3032取料请求\""},"Station3032.Barcode":{"nodeId":"ns=3;s=\"PLC_TO\".\"3032条码\""},"Station3032.GrossWeight":{"nodeId":"ns=3;s=\"PLC_TO\".\"3032毛重\""},"Station3032.NetWeight":{"nodeId":"ns=3;s=\"PLC_TO\".\"3032净重\""},"Station3032.BoxLength":{"nodeId":"ns=3;s=\"PLC_TO\".\"3032箱子长度\""},"Station3032.BoxWidth":{"nodeId":"ns=3;s=\"PLC_TO\".\"3032箱子宽度\""},"Station3032.BoxHeight":{"nodeId":"ns=3;s=\"PLC_TO\".\"3032箱子高度\""},"Station3032.QualityFlag":{"nodeId":"ns=3;s=\"PLC_TO\".\"3032不良品标识\""},"Station3032.DataAck":{"nodeId":"ns=3;s=\"TO_PLC\".\"3032数据接收完成\""},"Station3032.PickDone":{"nodeId":"ns=3;s=\"TO_PLC\".\"3032取料完成\""},"Status.Running":{"nodeId":"ns=3;s=\"PLC_TO\".\"本站通讯心跳\""},"Status.Fault":{"nodeId":"ns=3;s=\"PLC_TO\".\"本站通讯心跳\""},"Speed":{"nodeId":"ns=3;s=\"PLC_TO\".\"3028箱子长度\""}},"operations":{"Command.Start":{"nodeId":"ns=3;s=\"TO_PLC\".\"远程通讯心跳\""},"Command.Stop":{"nodeId":"ns=3;s=\"TO_PLC\".\"远程通讯心跳\""},"Command.Reset":{"nodeId":"ns=3;s=\"TO_PLC\".\"远程通讯心跳\""}}}',
    timing_profile = '{"pollIntervalMs":500,"timeoutMs":3000}',
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id = 'CONVEYOR-01';

-- 同步更新 CONVEYOR-01 活动快照资产
UPDATE device_config_assets
SET content_json = (SELECT connection_profile FROM device_ledger WHERE device_id = 'CONVEYOR-01')
WHERE asset_key = 'CONVEYOR-01/connection';

UPDATE device_config_assets
SET content_json = (SELECT binding_profile FROM device_ledger WHERE device_id = 'CONVEYOR-01')
WHERE asset_key = 'CONVEYOR-01/binding';

UPDATE device_config_assets
SET content_json = json_set(content_json, '$.name', '主输送线')
WHERE asset_key = 'CONVEYOR-01/profile';
