-- 1. 通用单据编号序列表
CREATE TABLE document_number_sequences (
    doc_type TEXT NOT NULL,
    period_key TEXT NOT NULL,
    current_seq INTEGER NOT NULL CHECK (current_seq >= 0),
    updated_at TEXT NOT NULL,
    PRIMARY KEY (doc_type, period_key)
);

-- 2. 工位绑定默认/当前选中托盘主数据
ALTER TABLE pallet_stations ADD COLUMN pallet_id TEXT NULL REFERENCES pallets(pallet_id);
CREATE INDEX ix_pallet_stations_pallet_id ON pallet_stations(pallet_id) WHERE pallet_id IS NOT NULL;

-- 3. 托盘周期升级为每日业务单据：增加单据编号、业务日期与托盘快照
ALTER TABLE pallet_cycles ADD COLUMN document_no TEXT NULL;
ALTER TABLE pallet_cycles ADD COLUMN business_date TEXT NULL;
ALTER TABLE pallet_cycles ADD COLUMN pallet_id TEXT NULL REFERENCES pallets(pallet_id);
ALTER TABLE pallet_cycles ADD COLUMN pallet_code TEXT NULL;
ALTER TABLE pallet_cycles ADD COLUMN pallet_name TEXT NULL;
ALTER TABLE pallet_cycles ADD COLUMN pallet_dimensions TEXT NULL;
ALTER TABLE pallet_cycles ADD COLUMN pallet_max_load_kg REAL NULL;

-- 为存量历史托盘周期回填唯一单据编号与业务日期
WITH numbered AS (
    SELECT pallet_cycle_id,
           substr(started_at, 1, 10) AS bdate,
           replace(substr(started_at, 1, 10), '-', '') AS dkey,
           ROW_NUMBER() OVER (PARTITION BY substr(started_at, 1, 10) ORDER BY started_at, pallet_cycle_id) AS seq
    FROM pallet_cycles
)
UPDATE pallet_cycles
SET business_date = (SELECT bdate FROM numbered WHERE numbered.pallet_cycle_id = pallet_cycles.pallet_cycle_id),
    document_no = 'PRD-' || (SELECT dkey || '-' || printf('%04d', seq) FROM numbered WHERE numbered.pallet_cycle_id = pallet_cycles.pallet_cycle_id);

CREATE UNIQUE INDEX ux_pallet_cycles_document_no ON pallet_cycles(document_no);
CREATE INDEX ix_pallet_cycles_business_date ON pallet_cycles(business_date DESC, started_at DESC);
CREATE INDEX ix_pallet_cycles_pallet_id ON pallet_cycles(pallet_id) WHERE pallet_id IS NOT NULL;
