-- ============================================================================
-- 工位 ↔ 托盘一对一绑定（路线 A）
--
-- 现场 20 个 PLC 工位与 20 个托盘一一对应：
--   A101→A01, A102→A02 … A110→A10
--   B101→B01, B102→B02 … B110→B10
--
-- 绑定后开单只需选择工位，托盘由工位自动带出（后端
-- station.Configuration.PalletId 已是 resolvedPalletId 的兜底来源）。
--
-- 幂等性：仅在 pallet_id 为空时写入，重复执行不覆盖现场调整。
-- 审计：version +1、updated_at 刷新，符合 VersionedEntity 乐观锁语义。
-- ============================================================================

BEGIN TRANSACTION;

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

COMMIT;

-- 结果核验
SELECT
    (SELECT COUNT(*) FROM pallet_stations)                                      AS station_total,
    (SELECT COUNT(*) FROM pallet_stations WHERE pallet_id IS NOT NULL)          AS bound_total,
    (SELECT COUNT(*) FROM pallet_stations s
      LEFT JOIN pallets p ON p.pallet_id = s.pallet_id
      WHERE s.pallet_id IS NOT NULL AND p.pallet_id IS NULL)                    AS broken_binding;
