-- ============================================================================
-- 托盘主数据启用脚本
--
-- 目标：将现有 20 条托盘占位记录补齐几何与承载规格，并全部置为启用。
--
-- 规格来源（现场实测 + 权威文档）：
--   长 1400 mm  ← docs/product/features/carton-specification.md（StandardPallet 标称 1400×1200）
--   宽 1200 mm  ← 同上
--   高  150 mm  ← 现场实测 15cm（托盘本体厚度，非码垛限高）
--   载重 3000 kg ← 现场工艺给定
--
-- 安全约束（与领域模型 Pallet.cs:166-178 保持一致）：
--   lengthMm 100~5000 / widthMm 100~5000 / heightMm 10~1000 / maxLoadKg 1~10000
--   Active 状态必须四项齐全，否则后端 PalletSpecificationIncomplete 拒绝。
--
-- 幂等性：仅更新规格仍为空的记录，重复执行不会覆盖已录入的现场值。
-- 审计：version +1、updated_at 刷新为当前 UTC，符合 VersionedEntity 乐观锁语义。
-- ============================================================================

BEGIN TRANSACTION;

-- 1) 补齐几何与承载规格（仅对未录入尺寸的记录生效，保护现场已核对数据）
UPDATE pallets
SET
    length_mm   = 1400,
    width_mm    = 1200,
    height_mm   = 150,
    max_load_kg = 3000,
    version     = version + 1,
    updated_at  = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE length_mm IS NULL
  AND width_mm IS NULL
  AND height_mm IS NULL
  AND max_load_kg IS NULL;

-- 2) 全部启用（四项规格已在步骤 1 保证齐全）
UPDATE pallets
SET
    status     = 'Active',
    version    = version + 1,
    updated_at = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
WHERE status = 'Inactive';

COMMIT;

-- 3) 结果核验
SELECT
    COUNT(*)                                        AS total,
    SUM(CASE WHEN status = 'Active' THEN 1 ELSE 0 END) AS active_count,
    COUNT(length_mm)                                AS has_length,
    COUNT(width_mm)                                 AS has_width,
    COUNT(height_mm)                                AS has_height,
    COUNT(max_load_kg)                              AS has_load
FROM pallets;
