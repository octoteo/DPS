-- Migration 0046: 恢复 1 纸箱 = 1 BOM 头唯一约束，并将装箱参数回填至明细行

UPDATE material_bom_items
SET
    pack_quantity = COALESCE(
        (SELECT h.pack_quantity FROM material_bom_headers h WHERE h.bom_id = material_bom_items.bom_id),
        pack_quantity),
    nominal_gross_weight_kg = COALESCE(
        nominal_gross_weight_kg,
        (SELECT h.nominal_gross_weight_kg FROM material_bom_headers h WHERE h.bom_id = material_bom_items.bom_id)),
    nominal_net_weight_kg = COALESCE(
        nominal_net_weight_kg,
        (SELECT h.nominal_net_weight_kg FROM material_bom_headers h WHERE h.bom_id = material_bom_items.bom_id));

DROP INDEX IF EXISTS ix_material_bom_headers_pkg_id;

CREATE UNIQUE INDEX IF NOT EXISTS ux_material_bom_headers_pkg_id
ON material_bom_headers(packaging_material_id);
