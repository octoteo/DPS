-- ============================================================================
-- 0051: 工位 ↔ 托盘一对一绑定纳入迁移（路线 A 收口）
--
-- 背景：
--   开单已要求「工位必须绑定启用托盘」，但 20 组绑定此前只存在于
--   eng/scripts/bind-stations-to-pallets.sql 手工脚本中。其他环境仅执行迁移时，
--   会出现「20 个工位全部无法开工」的故障——绑定属于业务必需数据，必须随迁移下发。
--
-- 幂等性：
--   仅在 pallet_id 为空时写入，不覆盖现场已通过界面调整过的绑定关系，
--   因此可安全重复执行（迁移器本身也只执行一次）。
--
-- 为何不放进 0050：
--   迁移器对已应用版本做 checksum 校验，改动已发布的 0050 会导致
--   已升级库在启动时校验失败。新增版本是唯一安全路径。
-- ============================================================================

-- 用显式映射表生成 20 组关系，避免字符串拼接在序号进位时出错。
WITH mapping(station_code, pallet_code) AS (
    SELECT 'A101', 'A01' UNION ALL SELECT 'A102', 'A02' UNION ALL SELECT 'A103', 'A03'
    UNION ALL SELECT 'A104', 'A04' UNION ALL SELECT 'A105', 'A05' UNION ALL SELECT 'A106', 'A06'
    UNION ALL SELECT 'A107', 'A07' UNION ALL SELECT 'A108', 'A08' UNION ALL SELECT 'A109', 'A09'
    UNION ALL SELECT 'A110', 'A10'
    UNION ALL SELECT 'B101', 'B01' UNION ALL SELECT 'B102', 'B02' UNION ALL SELECT 'B103', 'B03'
    UNION ALL SELECT 'B104', 'B04' UNION ALL SELECT 'B105', 'B05' UNION ALL SELECT 'B106', 'B06'
    UNION ALL SELECT 'B107', 'B07' UNION ALL SELECT 'B108', 'B08' UNION ALL SELECT 'B109', 'B09'
    UNION ALL SELECT 'B110', 'B10'
)
UPDATE pallet_stations
SET pallet_id = (SELECT p.pallet_id FROM pallets p WHERE p.code_normalized = mapping.pallet_code),
    state_version = state_version + 1,
    updated_at = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
FROM mapping
WHERE pallet_stations.pallet_station_id = mapping.station_code
  AND (pallet_stations.pallet_id IS NULL OR pallet_stations.pallet_id = '');

-- 结果核验（迁移日志用）：bound_station_total 应等于 station_total
SELECT
    (SELECT COUNT(*) FROM pallet_stations) AS station_total,
    (SELECT COUNT(*) FROM pallet_stations WHERE pallet_id IS NOT NULL AND pallet_id <> '') AS bound_station_total;
