-- Migration 0029: Add box flow metadata columns and transactional mes outbox events table
ALTER TABLE box_flows ADD COLUMN raw_text TEXT NULL;
ALTER TABLE box_flows ADD COLUMN lot_number TEXT NULL;
ALTER TABLE box_flows ADD COLUMN line_code TEXT NULL;
ALTER TABLE box_flows ADD COLUMN produced_at TEXT NULL;
ALTER TABLE box_flows ADD COLUMN raw_metadata_json TEXT NULL;

CREATE TABLE IF NOT EXISTS mes_outbox_events (
    id TEXT NOT NULL PRIMARY KEY,
    event_type TEXT NOT NULL CHECK (event_type IN ('WeightReport', 'PalletReport')),
    aggregate_id TEXT NOT NULL,
    payload_json TEXT NOT NULL,
    status TEXT NOT NULL CHECK (status IN ('Pending', 'Processing', 'Succeeded', 'DeadLetter')),
    retry_count INTEGER NOT NULL DEFAULT 0 CHECK (retry_count >= 0),
    next_retry_at TEXT NOT NULL,
    created_at TEXT NOT NULL,
    processed_at TEXT NULL,
    last_error TEXT NULL
);

CREATE INDEX IF NOT EXISTS ix_mes_outbox_events_pending
ON mes_outbox_events(status, next_retry_at);

CREATE INDEX IF NOT EXISTS ix_mes_outbox_events_aggregate
ON mes_outbox_events(aggregate_id, created_at);
