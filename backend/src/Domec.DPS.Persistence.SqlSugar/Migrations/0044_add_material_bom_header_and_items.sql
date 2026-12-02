-- Migration 0044: 新增标准头-体（Header-Detail）物料清单（Material BOM）主表与明细表

CREATE TABLE IF NOT EXISTS material_bom_headers (
    bom_id TEXT NOT NULL PRIMARY KEY,
    bom_code TEXT NOT NULL,
    bom_code_normalized TEXT NOT NULL,
    packaging_material_id TEXT NOT NULL,
    packaging_material_code TEXT NOT NULL,
    is_enabled INTEGER NOT NULL DEFAULT 1 CHECK (is_enabled IN (0, 1)),
    notes TEXT NULL,
    created_by TEXT NULL,
    version INTEGER NOT NULL DEFAULT 1 CHECK (version >= 1),
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    FOREIGN KEY (packaging_material_id) REFERENCES materials(material_id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_material_bom_headers_code_norm
ON material_bom_headers(bom_code_normalized);

CREATE UNIQUE INDEX IF NOT EXISTS ux_material_bom_headers_pkg_id
ON material_bom_headers(packaging_material_id);

CREATE TABLE IF NOT EXISTS material_bom_items (
    item_id TEXT NOT NULL PRIMARY KEY,
    bom_id TEXT NOT NULL,
    finished_material_id TEXT NOT NULL,
    finished_material_code TEXT NOT NULL,
    pack_quantity INTEGER NOT NULL DEFAULT 1 CHECK (pack_quantity > 0),
    nominal_gross_weight_kg NUMERIC NULL,
    nominal_net_weight_kg NUMERIC NULL,
    is_enabled INTEGER NOT NULL DEFAULT 1 CHECK (is_enabled IN (0, 1)),
    notes TEXT NULL,
    version INTEGER NOT NULL DEFAULT 1 CHECK (version >= 1),
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    FOREIGN KEY (bom_id) REFERENCES material_bom_headers(bom_id) ON DELETE CASCADE,
    FOREIGN KEY (finished_material_id) REFERENCES materials(material_id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_material_bom_items_bom_fg
ON material_bom_items(bom_id, finished_material_id);

CREATE UNIQUE INDEX IF NOT EXISTS ux_material_bom_items_active_fg
ON material_bom_items(finished_material_id)
WHERE is_enabled = 1;

CREATE INDEX IF NOT EXISTS ix_material_bom_items_bom_id
ON material_bom_items(bom_id);

CREATE INDEX IF NOT EXISTS ix_material_bom_items_fg_code
ON material_bom_items(finished_material_code);
