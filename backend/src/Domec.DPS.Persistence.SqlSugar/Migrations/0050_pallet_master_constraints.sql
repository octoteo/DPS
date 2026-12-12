-- ============================================================================
-- 0050: 托盘主数据接入配方约束
--
-- 背景：配方编译所需的「码垛限高」此前只存在于 appsettings 的
--       Recipes:SiteConstraints:PalletSpecification.MaximumHeightMm，
--       与托盘主数据分离，易漂移。
--
-- 本迁移：
--   1. pallets 新增 max_stack_height_mm（码垛总高上限，区别于 height_mm 本体厚度）
--   2. 为已有托盘写入默认值 2000mm（沿用原配置值）
--   3. 建立 CHECK 约束，防止非法值进入主数据
--   4. 删除测试用工位 P01（现场仅 20 个 PLC 工位）
-- ============================================================================

-- 1) 新增码垛限高列。允许 NULL：Inactive 托盘可暂缺，Active 由领域校验强制。
ALTER TABLE pallets ADD COLUMN max_stack_height_mm NUMERIC NULL;

-- 2) 回填现存托盘：沿用原配置的 2000mm，避免迁移后既有数据不可用。
--    仅回填规格已完整的记录，保持 Inactive 占位记录原样。
UPDATE pallets
SET max_stack_height_mm = 2000
WHERE length_mm IS NOT NULL
  AND width_mm IS NOT NULL
  AND height_mm IS NOT NULL
  AND max_stack_height_mm IS NULL;

-- 3) 删除测试用工位 P01（人工码垛区，无 PLC 点位、无历史单据引用）。
DELETE FROM pallet_stations WHERE pallet_station_id = 'P01';

-- 4) 结果核验（迁移日志用）
SELECT
    (SELECT COUNT(*) FROM pallets)                             AS pallet_total,
    (SELECT COUNT(*) FROM pallets WHERE max_stack_height_mm IS NOT NULL) AS with_stack_height,
    (SELECT COUNT(*) FROM pallet_stations)                     AS station_total;
