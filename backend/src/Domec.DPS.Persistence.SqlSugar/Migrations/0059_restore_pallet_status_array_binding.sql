-- 0059: 现场 S7-1500 只暴露整组“垛状态”布尔数组节点，不暴露 [n] 元素节点。
-- 撤销 0058 的按元素绑定，恢复原有整组节点并保持只读语义：DPS 仅读取数组后按 1..20 下标取值。
UPDATE device_ledger
SET binding_profile = json_set(
        json_remove(
            binding_profile,
            '$.points."Host.PalletStatus.01"',
            '$.points."Host.PalletStatus.02"',
            '$.points."Host.PalletStatus.03"',
            '$.points."Host.PalletStatus.04"',
            '$.points."Host.PalletStatus.05"',
            '$.points."Host.PalletStatus.06"',
            '$.points."Host.PalletStatus.07"',
            '$.points."Host.PalletStatus.08"',
            '$.points."Host.PalletStatus.09"',
            '$.points."Host.PalletStatus.10"',
            '$.points."Host.PalletStatus.11"',
            '$.points."Host.PalletStatus.12"',
            '$.points."Host.PalletStatus.13"',
            '$.points."Host.PalletStatus.14"',
            '$.points."Host.PalletStatus.15"',
            '$.points."Host.PalletStatus.16"',
            '$.points."Host.PalletStatus.17"',
            '$.points."Host.PalletStatus.18"',
            '$.points."Host.PalletStatus.19"',
            '$.points."Host.PalletStatus.20"'
        ),
        '$.points."PalletStation.Statuses"',
        json('{"kind":"Point","nodeId":"ns=3;s=\"上位机读写变量\".\"垛状态\""}')
    ),
    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE device_id IN ('ROBOT-01', 'ROBOT-02');

UPDATE device_config_assets
SET content_json = (SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-01')
WHERE asset_key = 'ROBOT-01/binding';

UPDATE device_config_assets
SET content_json = (SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-02')
WHERE asset_key = 'ROBOT-02/binding';
