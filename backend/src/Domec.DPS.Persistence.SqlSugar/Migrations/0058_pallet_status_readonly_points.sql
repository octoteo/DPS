-- 0058: 托盘在位改读 PLC“垛状态[1..20]”，DPS 不再覆盖写入该数组。
-- 两逻辑机械手共享同一 PLC 端点，因此都登记全部 20 个只读元素；业务读取仍按工区路由。
UPDATE device_ledger
SET binding_profile = json_set(
        json_remove(binding_profile, '$.points."PalletStation.Statuses"'),
        '$.points."Host.PalletStatus.01"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[1]"}'),
        '$.points."Host.PalletStatus.02"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[2]"}'),
        '$.points."Host.PalletStatus.03"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[3]"}'),
        '$.points."Host.PalletStatus.04"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[4]"}'),
        '$.points."Host.PalletStatus.05"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[5]"}'),
        '$.points."Host.PalletStatus.06"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[6]"}'),
        '$.points."Host.PalletStatus.07"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[7]"}'),
        '$.points."Host.PalletStatus.08"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[8]"}'),
        '$.points."Host.PalletStatus.09"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[9]"}'),
        '$.points."Host.PalletStatus.10"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[10]"}'),
        '$.points."Host.PalletStatus.11"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[11]"}'),
        '$.points."Host.PalletStatus.12"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[12]"}'),
        '$.points."Host.PalletStatus.13"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[13]"}'),
        '$.points."Host.PalletStatus.14"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[14]"}'),
        '$.points."Host.PalletStatus.15"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[15]"}'),
        '$.points."Host.PalletStatus.16"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[16]"}'),
        '$.points."Host.PalletStatus.17"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[17]"}'),
        '$.points."Host.PalletStatus.18"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[18]"}'),
        '$.points."Host.PalletStatus.19"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[19]"}'),
        '$.points."Host.PalletStatus.20"', json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\"[20]"}')
    ),
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id IN ('ROBOT-01', 'ROBOT-02');

UPDATE device_config_assets
SET content_json = (SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-01')
WHERE asset_key = 'ROBOT-01/binding';

UPDATE device_config_assets
SET content_json = (SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-02')
WHERE asset_key = 'ROBOT-02/binding';
