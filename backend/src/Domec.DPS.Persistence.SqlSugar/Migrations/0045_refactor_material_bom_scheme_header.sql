-- Migration 0045: 将装箱数量与单箱标称毛重/净重上移至 material_bom_headers，并解除单纸箱仅建一套 BOM 的唯一约束

DROP INDEX IF EXISTS ux_material_bom_headers_pkg_id;

CREATE INDEX IF NOT EXISTS ix_material_bom_headers_pkg_id
ON material_bom_headers(packaging_material_id);

ALTER TABLE material_bom_headers
ADD COLUMN pack_quantity INTEGER NOT NULL DEFAULT 1 CHECK (pack_quantity > 0);

ALTER TABLE material_bom_headers
ADD COLUMN nominal_gross_weight_kg NUMERIC NULL;

ALTER TABLE material_bom_headers
ADD COLUMN nominal_net_weight_kg NUMERIC NULL;

UPDATE material_bom_headers
SET
    pack_quantity = COALESCE(
        (SELECT i.pack_quantity FROM material_bom_items i WHERE i.bom_id = material_bom_headers.bom_id ORDER BY i.is_enabled DESC, i.created_at ASC LIMIT 1),
        1),
    nominal_gross_weight_kg = (
        SELECT i.nominal_gross_weight_kg FROM material_bom_items i WHERE i.bom_id = material_bom_headers.bom_id ORDER BY i.is_enabled DESC, i.created_at ASC LIMIT 1),
    nominal_net_weight_kg = (
        SELECT i.nominal_net_weight_kg FROM material_bom_items i WHERE i.bom_id = material_bom_headers.bom_id ORDER BY i.is_enabled DESC, i.created_at ASC LIMIT 1);
