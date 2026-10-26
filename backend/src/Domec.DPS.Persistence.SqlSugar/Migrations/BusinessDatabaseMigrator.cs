using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Migrations;

internal sealed class BusinessDatabaseMigrator(
    ISqlSugarClient database,
    IOptions<DpsDatabaseOptions> options) : IBusinessDatabaseMigrator
{
    public const string CurrentVersion = "0029";

    private static readonly SemaphoreSlim MigrationLock = new(1, 1);

    private static readonly IReadOnlyDictionary<string, string[]> RequiredTableColumns =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["schema_history"] = ["version", "description", "checksum", "applied_at"],
            ["alarms"] =
            [
                "alarm_id", "code", "severity", "message", "source", "raised_at",
                "acknowledged_at", "acknowledged_by", "reset_at", "reset_by", "state", "version",
            ],
            ["system_configs"] =
            [
                "code", "name", "value", "group_code", "is_system", "order_no",
                "remark", "version", "updated_by", "updated_at",
            ],
            ["sys_dict_types"] =
            [
                "code", "name", "is_system", "is_closed", "order_no",
                "remark", "type_instance_id", "version", "updated_by", "updated_at",
            ],
            ["sys_dict_data"] =
            [
                "id", "type_code", "label", "value", "is_enabled",
                "is_system", "is_core", "order_no", "remark", "version",
                "updated_by", "updated_at",
            ],
            ["command_records"] =
            [
                "command_id", "command_type", "payload_json", "payload_hash", "actor_user_id",
                "correlation_id", "reason", "expected_version", "status", "version", "created_at",
                "updated_at", "failure_code", "failure_detail", "terminal_id",
            ],
            ["outbox_events"] =
            [
                "event_id", "aggregate_id", "aggregate_type", "event_type", "payload_json", "occurred_at",
                "published_at", "attempts", "last_error", "server_epoch", "snapshot_version", "stream_sequence",
            ],
            ["materials"] =
            [
                "material_id", "code", "code_normalized", "name", "kind", "status",
                "length_mm", "width_mm", "height_mm", "unit_of_measure", "barcode", "gtin",
                "tare_weight_kg", "enabled_for_palletizing", "notes", "version", "created_at", "updated_at",
                "spec", "label_face",
            ],
            ["pallets"] =
            [
                "pallet_id", "code", "code_normalized", "name", "area",
                "length_mm", "width_mm", "height_mm", "max_load_kg",
                "status", "notes", "version", "created_at", "updated_at",
            ],
            ["packaging_capability_profiles"] =
            [
                "profile_id", "scope", "revision", "dimension_policy",
                "min_length_mm", "max_length_mm", "min_width_mm", "max_width_mm",
                "min_height_mm", "max_height_mm", "lifecycle", "based_on_profile_id",
                "based_on_version", "reason", "created_by", "activated_by", "version",
                "created_at", "updated_at", "activated_at", "superseded_at",
            ],
            ["device_ledger"] =
            [
                "device_id", "name", "device_type", "device_profile", "protocol",
                "connection_profile", "binding_profile", "enabled", "criticality", "timing_profile",
                "revision", "active_revision", "configuration_sha256", "created_at_utc", "updated_at_utc",
                "staged_revision", "staged_sha256", "staged_activation_id", "activation_phase",
            ],
            ["device_config_assets"] =
            [
                "asset_id", "kind", "asset_key", "version", "content_json", "sha256", "created_at_utc",
            ],
            ["device_write_audit"] =
            [
                "audit_id", "device_id", "logical_key", "operation_kind", "value_summary", "protocol",
                "correlation_id", "command_id", "user", "requested_at_utc", "completed_at_utc",
                "duration_ms", "result_transport_status", "protocol_status",
            ],
            ["production_intents"] =
            [
                "intent_id", "command_id", "intent_type", "payload_json", "status",
                "created_at", "completed_at",
            ],
            ["device_outbox"] =
            [
                "effect_id", "command_id", "intent_id", "device_id", "operation_key",
                "payload_json", "idempotency_key", "state", "attempt_count", "current_dispatch_id",
                "outcome", "created_at", "updated_at", "completed_at",
            ],
            ["device_dispatch_journal"] =
            [
                "dispatch_id", "effect_id", "command_id", "attempt", "server_epoch",
                "started_at", "completed_at", "outcome", "protocol_code", "detail",
            ],
            ["device_inbox"] =
            [
                "result_id", "dispatch_id", "effect_id", "command_id", "outcome", "received_at",
            ],
            ["side_effect_audit"] =
            [
                "audit_id", "result_id", "dispatch_id", "effect_id", "command_id", "outcome",
                "protocol_code", "detail", "recorded_at",
            ],
            ["recipe_versions"] =
            [
                "recipe_version_id", "recipe_id", "revision", "code", "code_normalized", "name",
                "lifecycle", "finished_material_id", "packaging_material_id",
                "nominal_packed_unit_weight_kg", "definition_json", "publication_json",
                "eligibility_status", "content_hash", "created_by", "published_by",
                "publish_reason", "version", "created_at", "updated_at", "published_at",
                "is_default",
            ],
            ["batches"] =
            [
                "batch_id", "code", "code_normalized", "recipe_version_id", "finished_material_id",
                "recipe_snapshot_json", "planned_quantity", "actual_quantity", "source", "status",
                "created_by", "started_by", "completed_by", "completion_reason", "version",
                "created_at", "updated_at", "started_at", "completed_at",
            ],
            ["pallet_stations"] =
            [
                "pallet_station_id", "state", "state_version", "current_cycle_id", "blocked_reason",
                "created_at", "updated_at",
            ],
            ["pallet_cycles"] =
            [
                "pallet_cycle_id", "pallet_station_id", "batch_id", "recipe_version_id",
                "finished_material_id", "recipe_snapshot_json", "status", "started_by", "clear_reason",
                "cleared_by", "clear_device_result", "version", "started_at", "updated_at", "ended_at",
                "cleared_at",
            ],
            ["pallet_placements"] =
            [
                "pallet_cycle_id", "global_sequence", "layer_number", "placement_id", "committed_at",
            ],
            ["box_flows"] =
            [
                // 列序与 0011 重建后的实际 schema 一致（S2 路由列位于称重列之后）。
                "barcode", "batch_id", "recipe_version_id", "recipe_snapshot_json", "stage", "version",
                "qr_req_seq", "qr_result_seq", "scale_req_seq", "weight_result_seq",
                "routing_req_seq", "route", "routing_policy_version", "route_result_seq", "routed_at",
                "weight_kg", "weight_unit", "weight_quality", "weight_freshness", "weight_stable",
                "weight_observed_at", "policy_version", "deviation_kg", "deviation_percent",
                "verdict", "judgment_reason", "blocked_reason", "block_detail",
                "identified_at", "updated_at", "ended_at",
                "gross_weight_kg", "net_weight_kg", "material_binding_status",
                "raw_text", "lot_number", "line_code", "produced_at", "raw_metadata_json",
            ],
            ["mes_outbox_events"] =
            [
                "id", "event_type", "aggregate_id", "payload_json", "status", "retry_count",
                "next_retry_at", "created_at", "processed_at", "last_error",
            ],
            ["inspection_events"] =
            [
                "event_id", "kind", "seq", "barcode", "code", "detail", "result_seq", "occurred_at",
            ],
            ["pick_tasks"] =
            [
                "task_id", "barcode", "area", "robot_id", "pick_req_seq", "task_seq",
                "status", "version", "failure_detail", "created_at", "updated_at", "finished_at",
            ],
            ["place_tasks"] =
            [
                "task_id", "barcode", "area", "robot_id", "pallet_station_id", "global_sequence",
                "layer_number", "placement_id", "task_seq", "status", "version", "failure_detail",
                "created_at", "updated_at", "finished_at",
            ],
            ["recovery_cases"] =
            [
                "case_id", "target_kind", "target_id", "barcode", "reason", "reason_detail",
                "status", "verdict", "resolved_by", "resolution_reason", "version",
                "created_at", "updated_at", "resolved_at",
            ],
            ["control_leases"] =
            [
                "lease_id", "target", "owner_user_id", "terminal_id", "status",
                "last_heartbeat_at", "version", "created_at", "updated_at", "ended_at",
            ],
            ["remote_control_policy"] =
            [
                "id", "enabled", "changed_by", "changed_at", "version",
            ],
            ["inspection_seq_cursors"] =
            [
                "cursor_key", "last_seq", "updated_at",
            ],
            ["pallet_station_calibrations"] =
            [
                "calibration_id", "target_type", "target_id", "area", "station_id",
                "x", "y", "z", "r", "version", "updated_by", "created_at", "updated_at",
                "remark",
            ],
        };

    private static readonly string[] RequiredIndexes =
    [
        "ix_command_records_status_updated",
        "ix_command_records_audit_updated",
        "ix_outbox_events_unpublished",
        "ux_outbox_events_epoch_sequence",
        "ix_outbox_events_epoch_pending",
        "ux_materials_code_normalized",
        "ix_materials_kind_status_code",
        "ux_pallets_code_normalized",
        "ix_pallets_area_status_code",
        "ux_capability_scope_revision",
        "ux_capability_active_scope",
        "ix_capability_scope_lifecycle_revision",
        "ix_device_ledger_device_type_protocol",
        "ux_device_config_assets_key_version",
        "ix_device_write_audit_device_requested",
        "ix_device_write_audit_device_requested_id",
        "ix_device_write_audit_command",
        "ux_production_intents_command",
        "ux_device_outbox_intent",
        "ux_device_outbox_idempotency",
        "ix_device_outbox_pending",
        "ux_device_dispatch_effect_attempt",
        "ix_device_dispatch_incomplete",
        "ix_device_inbox_effect",
        "ux_side_effect_audit_result",
        "ix_side_effect_audit_command",
        "ux_recipe_family_revision",
        "ux_recipe_code_revision",
        "ix_recipe_lifecycle_updated",
        "ix_recipe_material_dependencies",
        "ux_batches_code_normalized",
        "ux_batches_single_active",
        "ix_batches_status_updated",
        "ix_pallet_cycles_station_started",
        "ix_pallet_cycles_batch",
        "ux_pallet_placements_cycle_sequence",
        "ix_box_flows_stage_updated",
        "ux_inspection_events_kind_seq",
        "ix_inspection_events_occurred",
        "ix_pick_tasks_robot_status",
        "ix_pick_tasks_barcode",
        "ix_place_tasks_robot_status",
        "ix_place_tasks_barcode",
        "ix_recovery_cases_target",
        "ix_recovery_cases_status_updated",
        "ix_control_leases_target_status",
        "ux_sys_dict_data_type_value",
        "ix_sys_dict_data_type_order",
        "ux_pallet_station_calibrations_target_id",
        "ux_pallet_station_calibrations_pick_baseline_area",
        "ix_pallet_station_calibrations_area",
        "ix_box_flows_active",
        "ix_mes_outbox_events_pending",
        "ix_mes_outbox_events_aggregate",
    ];

    private static readonly MigrationDefinition[] Migrations =
    [
        new(
            "0001",
            "Initial command inbox and outbox schema",
            """
            CREATE TABLE IF NOT EXISTS command_records (
                command_id TEXT NOT NULL PRIMARY KEY,
                command_type TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                payload_hash TEXT NOT NULL,
                actor_user_id TEXT NOT NULL,
                correlation_id TEXT NOT NULL,
                reason TEXT NULL,
                expected_version INTEGER NULL,
                status TEXT NOT NULL,
                version INTEGER NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                failure_code TEXT NULL,
                failure_detail TEXT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_command_records_status_updated
            ON command_records(status, updated_at);

            CREATE TABLE IF NOT EXISTS outbox_events (
                event_id TEXT NOT NULL PRIMARY KEY,
                aggregate_id TEXT NOT NULL,
                aggregate_type TEXT NOT NULL,
                event_type TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                occurred_at TEXT NOT NULL,
                published_at TEXT NULL,
                attempts INTEGER NOT NULL DEFAULT 0,
                last_error TEXT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_outbox_events_unpublished
            ON outbox_events(published_at, occurred_at);
            """),
        new(
            "0002",
            "Add durable realtime delivery cursor",
            """
            ALTER TABLE outbox_events ADD COLUMN server_epoch TEXT NULL;
            ALTER TABLE outbox_events ADD COLUMN snapshot_version INTEGER NULL;
            ALTER TABLE outbox_events ADD COLUMN stream_sequence INTEGER NULL;

            CREATE UNIQUE INDEX IF NOT EXISTS ux_outbox_events_epoch_sequence
            ON outbox_events(server_epoch, stream_sequence)
            WHERE server_epoch IS NOT NULL AND stream_sequence IS NOT NULL;

            CREATE INDEX IF NOT EXISTS ix_outbox_events_epoch_pending
            ON outbox_events(server_epoch, published_at, stream_sequence);
            """),
        new(
            "0003",
            "Add stable command audit pagination index",
            """
            CREATE INDEX IF NOT EXISTS ix_command_records_audit_updated
            ON command_records(updated_at DESC, command_id DESC);
            """),
        new(
            "0004",
            "Add versioned Material master data",
            """
            CREATE TABLE IF NOT EXISTS materials (
                material_id TEXT NOT NULL PRIMARY KEY,
                code TEXT NOT NULL,
                code_normalized TEXT NOT NULL,
                name TEXT NOT NULL,
                kind TEXT NOT NULL,
                status TEXT NOT NULL,
                length_mm NUMERIC NULL,
                width_mm NUMERIC NULL,
                height_mm NUMERIC NULL,
                unit_of_measure TEXT NOT NULL,
                barcode TEXT NULL,
                gtin TEXT NULL,
                tare_weight_kg NUMERIC NULL,
                enabled_for_palletizing INTEGER NOT NULL DEFAULT 0,
                notes TEXT NULL,
                version INTEGER NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                CHECK (kind IN ('FinishedGoods', 'Packaging')),
                CHECK (status IN ('Active', 'Inactive', 'NeedsMapping')),
                CHECK (enabled_for_palletizing IN (0, 1))
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_materials_code_normalized
            ON materials(code_normalized);

            CREATE INDEX IF NOT EXISTS ix_materials_kind_status_code
            ON materials(kind, status, code_normalized);
            """),
        new(
            "0005",
            "Add versioned Packaging Capability profiles",
            """
            CREATE TABLE IF NOT EXISTS packaging_capability_profiles (
                profile_id TEXT NOT NULL PRIMARY KEY,
                scope TEXT NOT NULL,
                revision INTEGER NOT NULL,
                dimension_policy TEXT NOT NULL,
                min_length_mm NUMERIC NOT NULL,
                max_length_mm NUMERIC NOT NULL,
                min_width_mm NUMERIC NOT NULL,
                max_width_mm NUMERIC NOT NULL,
                min_height_mm NUMERIC NOT NULL,
                max_height_mm NUMERIC NOT NULL,
                lifecycle TEXT NOT NULL,
                based_on_profile_id TEXT NULL,
                based_on_version INTEGER NULL,
                reason TEXT NOT NULL,
                created_by TEXT NOT NULL,
                activated_by TEXT NULL,
                version INTEGER NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                activated_at TEXT NULL,
                superseded_at TEXT NULL,
                CHECK (scope IN ('Mechanical', 'Operational')),
                CHECK (dimension_policy IN ('NormalizedHorizontalSides', 'AxisLocked')),
                CHECK (lifecycle IN ('Draft', 'Active', 'Superseded')),
                CHECK (revision > 0),
                CHECK (min_length_mm > 0 AND min_length_mm <= max_length_mm),
                CHECK (min_width_mm > 0 AND min_width_mm <= max_width_mm),
                CHECK (min_height_mm > 0 AND min_height_mm <= max_height_mm)
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_capability_scope_revision
            ON packaging_capability_profiles(scope, revision);

            CREATE UNIQUE INDEX IF NOT EXISTS ux_capability_active_scope
            ON packaging_capability_profiles(scope)
            WHERE lifecycle = 'Active';

            CREATE INDEX IF NOT EXISTS ix_capability_scope_lifecycle_revision
            ON packaging_capability_profiles(scope, lifecycle, revision DESC);
            """),
        new(
            "0006",
            "Add device communication ledger, config assets and write audit",
            """
            CREATE TABLE IF NOT EXISTS device_ledger (
                device_id TEXT NOT NULL PRIMARY KEY,
                name TEXT NOT NULL,
                device_type TEXT NOT NULL,
                device_profile TEXT NOT NULL,
                protocol TEXT NOT NULL,
                connection_profile TEXT NOT NULL,
                binding_profile TEXT NOT NULL,
                enabled INTEGER NOT NULL DEFAULT 0 CHECK (enabled IN (0, 1)),
                criticality TEXT NOT NULL DEFAULT 'Normal' CHECK (criticality IN ('Normal', 'Critical')),
                timing_profile TEXT NOT NULL DEFAULT '',
                revision INTEGER NOT NULL CHECK (revision >= 1),
                active_revision INTEGER NULL,
                configuration_sha256 TEXT NULL,
                created_at_utc TEXT NOT NULL,
                updated_at_utc TEXT NOT NULL,
                CHECK (active_revision IS NULL OR active_revision <= revision)
            );

            CREATE INDEX IF NOT EXISTS ix_device_ledger_device_type_protocol
            ON device_ledger(device_type, protocol, device_id);

            CREATE TABLE IF NOT EXISTS device_config_assets (
                asset_id TEXT NOT NULL PRIMARY KEY,
                kind TEXT NOT NULL CHECK (kind IN ('Profile', 'BindingProfile', 'TimingProfile', 'ConnectionProfile')),
                asset_key TEXT NOT NULL,
                version INTEGER NOT NULL CHECK (version >= 1),
                content_json TEXT NOT NULL,
                sha256 TEXT NOT NULL,
                created_at_utc TEXT NOT NULL
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_device_config_assets_key_version
            ON device_config_assets(asset_key, kind, version);

            CREATE TABLE IF NOT EXISTS device_write_audit (
                audit_id TEXT NOT NULL PRIMARY KEY,
                device_id TEXT NOT NULL,
                logical_key TEXT NOT NULL,
                operation_kind TEXT NOT NULL CHECK (operation_kind IN ('Write', 'Invoke')),
                value_summary TEXT NOT NULL,
                protocol TEXT NOT NULL,
                correlation_id TEXT NULL,
                command_id TEXT NOT NULL,
                user TEXT NULL,
                requested_at_utc TEXT NOT NULL,
                completed_at_utc TEXT NOT NULL,
                duration_ms INTEGER NOT NULL CHECK (duration_ms >= 0),
                result_transport_status TEXT NOT NULL,
                protocol_status TEXT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_device_write_audit_device_requested
            ON device_write_audit(device_id, requested_at_utc DESC);

            CREATE INDEX IF NOT EXISTS ix_device_write_audit_command
            ON device_write_audit(command_id);
            """),
        new(
            "0007",
            "Add production intent and durable device side-effect journal",
            """
            CREATE TABLE IF NOT EXISTS production_intents (
                intent_id TEXT NOT NULL PRIMARY KEY,
                command_id TEXT NOT NULL,
                intent_type TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                status TEXT NOT NULL CHECK (status IN (
                    'Staged', 'Completed', 'DispatchedButUnknown', 'ProtocolRejected',
                    'RemoteRejected', 'RemoteFailed')),
                created_at TEXT NOT NULL,
                completed_at TEXT NULL
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_production_intents_command
            ON production_intents(command_id);

            CREATE TABLE IF NOT EXISTS device_outbox (
                effect_id TEXT NOT NULL PRIMARY KEY,
                command_id TEXT NOT NULL,
                intent_id TEXT NOT NULL,
                device_id TEXT NOT NULL,
                operation_key TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                idempotency_key TEXT NOT NULL,
                state TEXT NOT NULL CHECK (state IN ('Pending', 'Dispatching', 'Completed')),
                attempt_count INTEGER NOT NULL DEFAULT 0 CHECK (attempt_count >= 0),
                current_dispatch_id TEXT NULL,
                outcome TEXT NULL CHECK (outcome IS NULL OR outcome IN (
                    'DispatchedButUnknown', 'ProtocolRejected', 'RemoteRejected',
                    'RemoteFailed', 'Succeeded')),
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                completed_at TEXT NULL
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_device_outbox_intent
            ON device_outbox(intent_id);

            CREATE UNIQUE INDEX IF NOT EXISTS ux_device_outbox_idempotency
            ON device_outbox(idempotency_key);

            CREATE INDEX IF NOT EXISTS ix_device_outbox_pending
            ON device_outbox(state, created_at);

            CREATE TABLE IF NOT EXISTS device_dispatch_journal (
                dispatch_id TEXT NOT NULL PRIMARY KEY,
                effect_id TEXT NOT NULL,
                command_id TEXT NOT NULL,
                attempt INTEGER NOT NULL CHECK (attempt >= 1),
                server_epoch TEXT NOT NULL,
                started_at TEXT NOT NULL,
                completed_at TEXT NULL,
                outcome TEXT NULL CHECK (outcome IS NULL OR outcome IN (
                    'NotDispatched', 'DispatchedButUnknown', 'ProtocolRejected',
                    'RemoteRejected', 'RemoteFailed', 'Succeeded')),
                protocol_code TEXT NULL,
                detail TEXT NULL
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_device_dispatch_effect_attempt
            ON device_dispatch_journal(effect_id, attempt);

            CREATE INDEX IF NOT EXISTS ix_device_dispatch_incomplete
            ON device_dispatch_journal(completed_at, started_at);

            CREATE TABLE IF NOT EXISTS device_inbox (
                result_id TEXT NOT NULL PRIMARY KEY,
                dispatch_id TEXT NOT NULL,
                effect_id TEXT NOT NULL,
                command_id TEXT NOT NULL,
                outcome TEXT NOT NULL CHECK (outcome IN (
                    'NotDispatched', 'DispatchedButUnknown', 'ProtocolRejected',
                    'RemoteRejected', 'RemoteFailed', 'Succeeded')),
                received_at TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_device_inbox_effect
            ON device_inbox(effect_id, received_at);

            CREATE TABLE IF NOT EXISTS side_effect_audit (
                audit_id TEXT NOT NULL PRIMARY KEY,
                result_id TEXT NOT NULL,
                dispatch_id TEXT NOT NULL,
                effect_id TEXT NOT NULL,
                command_id TEXT NOT NULL,
                outcome TEXT NOT NULL CHECK (outcome IN (
                    'NotDispatched', 'DispatchedButUnknown', 'ProtocolRejected',
                    'RemoteRejected', 'RemoteFailed', 'Succeeded')),
                protocol_code TEXT NULL,
                detail TEXT NULL,
                recorded_at TEXT NOT NULL
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_side_effect_audit_result
            ON side_effect_audit(result_id);

            CREATE INDEX IF NOT EXISTS ix_side_effect_audit_command
            ON side_effect_audit(command_id, recorded_at);
            """),
        new(
            "0008",
            "Add immutable Recipe versions and publication snapshots",
            """
            CREATE TABLE IF NOT EXISTS recipe_versions (
                recipe_version_id TEXT NOT NULL PRIMARY KEY,
                recipe_id TEXT NOT NULL,
                revision INTEGER NOT NULL CHECK (revision >= 1),
                code TEXT NOT NULL,
                code_normalized TEXT NOT NULL,
                name TEXT NOT NULL,
                lifecycle TEXT NOT NULL CHECK (lifecycle IN (
                    'Draft', 'ReviewReady', 'Approved', 'Published', 'NeedsRevalidation', 'Disabled')),
                finished_material_id TEXT NOT NULL,
                packaging_material_id TEXT NOT NULL,
                nominal_packed_unit_weight_kg NUMERIC NULL,
                definition_json TEXT NOT NULL,
                publication_json TEXT NULL,
                eligibility_status TEXT NOT NULL CHECK (eligibility_status IN (
                    'Eligible', 'Ineligible', 'NotEvaluated')),
                content_hash TEXT NULL,
                created_by TEXT NOT NULL,
                published_by TEXT NULL,
                publish_reason TEXT NULL,
                version INTEGER NOT NULL CHECK (version >= 1),
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                published_at TEXT NULL,
                CHECK ((lifecycle = 'Published' AND publication_json IS NOT NULL AND content_hash IS NOT NULL AND published_at IS NOT NULL)
                    OR lifecycle <> 'Published')
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_recipe_family_revision
            ON recipe_versions(recipe_id, revision);

            CREATE UNIQUE INDEX IF NOT EXISTS ux_recipe_code_revision
            ON recipe_versions(code_normalized, revision);

            CREATE INDEX IF NOT EXISTS ix_recipe_lifecycle_updated
            ON recipe_versions(lifecycle, updated_at DESC, recipe_version_id DESC);

            CREATE INDEX IF NOT EXISTS ix_recipe_material_dependencies
            ON recipe_versions(finished_material_id, packaging_material_id, lifecycle);
            """),
        new(
            "0009",
            "Add Batch and PalletStation/PalletCycle production runtime",
            """
            CREATE TABLE IF NOT EXISTS batches (
                batch_id TEXT NOT NULL PRIMARY KEY,
                code TEXT NOT NULL,
                code_normalized TEXT NOT NULL,
                recipe_version_id TEXT NOT NULL,
                finished_material_id TEXT NOT NULL,
                recipe_snapshot_json TEXT NOT NULL,
                planned_quantity INTEGER NOT NULL CHECK (planned_quantity > 0),
                actual_quantity INTEGER NOT NULL CHECK (actual_quantity >= 0 AND actual_quantity <= planned_quantity),
                source TEXT NOT NULL,
                status TEXT NOT NULL CHECK (status IN ('Planned', 'Active', 'Completed', 'Cancelled')),
                created_by TEXT NOT NULL,
                started_by TEXT NULL,
                completed_by TEXT NULL,
                completion_reason TEXT NULL,
                version INTEGER NOT NULL CHECK (version >= 1),
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                started_at TEXT NULL,
                completed_at TEXT NULL
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_batches_code_normalized
            ON batches(code_normalized);

            CREATE UNIQUE INDEX IF NOT EXISTS ux_batches_single_active
            ON batches(status) WHERE status = 'Active';

            CREATE INDEX IF NOT EXISTS ix_batches_status_updated
            ON batches(status, updated_at DESC, batch_id DESC);

            CREATE TABLE IF NOT EXISTS pallet_stations (
                pallet_station_id TEXT NOT NULL PRIMARY KEY,
                state TEXT NOT NULL CHECK (state IN ('Empty', 'Active', 'Full', 'Clearing', 'Reconciling', 'Blocked')),
                state_version INTEGER NOT NULL CHECK (state_version >= 1),
                current_cycle_id TEXT NULL,
                blocked_reason TEXT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS pallet_cycles (
                pallet_cycle_id TEXT NOT NULL PRIMARY KEY,
                pallet_station_id TEXT NOT NULL,
                batch_id TEXT NULL,
                recipe_version_id TEXT NOT NULL,
                finished_material_id TEXT NOT NULL,
                recipe_snapshot_json TEXT NOT NULL,
                status TEXT NOT NULL CHECK (status IN ('Active', 'Clearing', 'Completed', 'ForceEnded', 'Terminated')),
                started_by TEXT NOT NULL,
                clear_reason TEXT NULL,
                cleared_by TEXT NULL,
                clear_device_result TEXT NULL,
                version INTEGER NOT NULL CHECK (version >= 1),
                started_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                ended_at TEXT NULL,
                cleared_at TEXT NULL,
                FOREIGN KEY (pallet_station_id) REFERENCES pallet_stations(pallet_station_id),
                FOREIGN KEY (batch_id) REFERENCES batches(batch_id)
            );

            CREATE INDEX IF NOT EXISTS ix_pallet_cycles_station_started
            ON pallet_cycles(pallet_station_id, started_at DESC);

            CREATE INDEX IF NOT EXISTS ix_pallet_cycles_batch
            ON pallet_cycles(batch_id, started_at DESC);

            CREATE TABLE IF NOT EXISTS pallet_placements (
                pallet_cycle_id TEXT NOT NULL,
                global_sequence INTEGER NOT NULL CHECK (global_sequence > 0),
                layer_number INTEGER NOT NULL CHECK (layer_number > 0),
                placement_id TEXT NOT NULL,
                committed_at TEXT NOT NULL,
                FOREIGN KEY (pallet_cycle_id) REFERENCES pallet_cycles(pallet_cycle_id)
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_pallet_placements_cycle_sequence
            ON pallet_placements(pallet_cycle_id, global_sequence);

            CREATE UNIQUE INDEX IF NOT EXISTS ux_pallet_placements_cycle_placement
            ON pallet_placements(pallet_cycle_id, placement_id);

            WITH RECURSIVE station_number(value) AS (
                SELECT 1
                UNION ALL
                SELECT value + 1 FROM station_number WHERE value < 20
            )
            INSERT OR IGNORE INTO pallet_stations (
                pallet_station_id, state, state_version, current_cycle_id, blocked_reason, created_at, updated_at)
            SELECT printf('P%02d', value), 'Empty', 1, NULL, NULL,
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now'), strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
            FROM station_number;
            """),
        new(
            "0010",
            "Add S1 box flow inspection runtime",
            """
            CREATE TABLE IF NOT EXISTS box_flows (
                barcode TEXT NOT NULL PRIMARY KEY,
                batch_id TEXT NULL,
                recipe_version_id TEXT NOT NULL,
                recipe_snapshot_json TEXT NOT NULL,
                stage TEXT NOT NULL CHECK (stage IN ('Identified', 'Weighing', 'Judged', 'Weighed', 'RejectedNg', 'Blocked')),
                version INTEGER NOT NULL CHECK (version >= 1),
                qr_req_seq INTEGER NOT NULL CHECK (qr_req_seq >= 0),
                qr_result_seq INTEGER NULL,
                scale_req_seq INTEGER NULL,
                weight_result_seq INTEGER NULL,
                weight_kg REAL NULL,
                weight_unit TEXT NULL,
                weight_quality TEXT NOT NULL CHECK (weight_quality IN ('Unknown', 'Good', 'Uncertain', 'Bad', 'Stale')),
                weight_freshness TEXT NOT NULL CHECK (weight_freshness IN ('Unknown', 'Fresh', 'Aging', 'Stale')),
                weight_stable INTEGER NOT NULL CHECK (weight_stable IN (0, 1)),
                weight_observed_at TEXT NULL,
                policy_version TEXT NULL,
                deviation_kg REAL NULL,
                deviation_percent REAL NULL,
                verdict TEXT NULL CHECK (verdict IN ('Continue', 'Ng')),
                judgment_reason TEXT NULL,
                blocked_reason TEXT NULL CHECK (blocked_reason IN ('WeightEvidenceInvalid', 'WeightPolicyUnconfigured', 'WeightBaselineMissing', 'ScaleResultUnknown', 'CompletionConflict')),
                block_detail TEXT NULL,
                identified_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                ended_at TEXT NULL,
                FOREIGN KEY (batch_id) REFERENCES batches(batch_id)
            );

            CREATE INDEX IF NOT EXISTS ix_box_flows_stage_updated
            ON box_flows(stage, updated_at DESC, barcode DESC);

            CREATE TABLE IF NOT EXISTS inspection_events (
                event_id TEXT NOT NULL PRIMARY KEY,
                kind TEXT NOT NULL,
                seq INTEGER NOT NULL CHECK (seq >= 0),
                barcode TEXT NULL,
                code TEXT NOT NULL,
                detail TEXT NOT NULL,
                result_seq INTEGER NULL,
                occurred_at TEXT NOT NULL
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_inspection_events_kind_seq
            ON inspection_events(kind, seq);

            CREATE INDEX IF NOT EXISTS ix_inspection_events_occurred
            ON inspection_events(occurred_at DESC, event_id DESC);

            CREATE TABLE IF NOT EXISTS inspection_seq_cursors (
                cursor_key TEXT NOT NULL PRIMARY KEY,
                last_seq INTEGER NOT NULL CHECK (last_seq >= 0),
                updated_at TEXT NOT NULL
            );
            """),
        new(
            "0011",
            "Add S2 routing facts and robot task stages to box flows",
            """
            -- SQLite 不能修改 CHECK 约束：按标准 12 步流程重建 box_flows，
            -- 放宽 stage 域并追加 S2 路由事实列。
            CREATE TABLE box_flows_new (
                barcode TEXT NOT NULL PRIMARY KEY,
                batch_id TEXT NULL,
                recipe_version_id TEXT NOT NULL,
                recipe_snapshot_json TEXT NOT NULL,
                stage TEXT NOT NULL CHECK (stage IN ('Identified', 'Weighing', 'Judged', 'Weighed', 'RejectedNg', 'Routing', 'RouteCommitted', 'Routed', 'Picking', 'HeldByRobot', 'Placing', 'Placed', 'Blocked')),
                version INTEGER NOT NULL CHECK (version >= 1),
                qr_req_seq INTEGER NOT NULL CHECK (qr_req_seq >= 0),
                qr_result_seq INTEGER NULL,
                scale_req_seq INTEGER NULL,
                weight_result_seq INTEGER NULL,
                routing_req_seq INTEGER NULL,
                route TEXT NULL CHECK (route IN ('Upper', 'Lower')),
                routing_policy_version TEXT NULL,
                route_result_seq INTEGER NULL,
                routed_at TEXT NULL,
                weight_kg REAL NULL,
                weight_unit TEXT NULL,
                weight_quality TEXT NOT NULL CHECK (weight_quality IN ('Unknown', 'Good', 'Uncertain', 'Bad', 'Stale')),
                weight_freshness TEXT NOT NULL CHECK (weight_freshness IN ('Unknown', 'Fresh', 'Aging', 'Stale')),
                weight_stable INTEGER NOT NULL CHECK (weight_stable IN (0, 1)),
                weight_observed_at TEXT NULL,
                policy_version TEXT NULL,
                deviation_kg REAL NULL,
                deviation_percent REAL NULL,
                verdict TEXT NULL CHECK (verdict IN ('Continue', 'Ng')),
                judgment_reason TEXT NULL,
                blocked_reason TEXT NULL CHECK (blocked_reason IN ('WeightEvidenceInvalid', 'WeightPolicyUnconfigured', 'WeightBaselineMissing', 'ScaleResultUnknown', 'CompletionConflict', 'RouteIdentityMismatch', 'RouteReadFailed', 'RoutePolicyUnconfigured', 'RouteDomainUnavailable', 'RouteCompletionConflict')),
                block_detail TEXT NULL,
                identified_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                ended_at TEXT NULL,
                FOREIGN KEY (batch_id) REFERENCES batches(batch_id)
            );

            INSERT INTO box_flows_new (
                barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
                qr_req_seq, qr_result_seq, scale_req_seq, weight_result_seq,
                routing_req_seq, route, routing_policy_version, route_result_seq, routed_at,
                weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
                weight_observed_at, policy_version, deviation_kg, deviation_percent,
                verdict, judgment_reason, blocked_reason, block_detail,
                identified_at, updated_at, ended_at)
            SELECT
                barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
                qr_req_seq, qr_result_seq, scale_req_seq, weight_result_seq,
                NULL, NULL, NULL, NULL, NULL,
                weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
                weight_observed_at, policy_version, deviation_kg, deviation_percent,
                verdict, judgment_reason, blocked_reason, block_detail,
                identified_at, updated_at, ended_at
            FROM box_flows;

            DROP TABLE box_flows;

            ALTER TABLE box_flows_new RENAME TO box_flows;

            CREATE INDEX IF NOT EXISTS ix_box_flows_stage_updated
            ON box_flows(stage, updated_at DESC, barcode DESC);
            """),
        new(
            "0012",
            "Add robot pick/place task runtime",
            """
            CREATE TABLE IF NOT EXISTS pick_tasks (
                task_id TEXT NOT NULL PRIMARY KEY,
                barcode TEXT NOT NULL,
                area TEXT NOT NULL CHECK (area IN ('Upper', 'Lower')),
                robot_id TEXT NOT NULL,
                pick_req_seq INTEGER NOT NULL CHECK (pick_req_seq >= 0),
                task_seq INTEGER NULL,
                status TEXT NOT NULL CHECK (status IN ('Planned', 'Submitted', 'Executing', 'Done', 'Failed', 'Unknown')),
                version INTEGER NOT NULL CHECK (version >= 1),
                failure_detail TEXT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                finished_at TEXT NULL,
                FOREIGN KEY (barcode) REFERENCES box_flows(barcode)
            );

            CREATE INDEX IF NOT EXISTS ix_pick_tasks_robot_status
            ON pick_tasks(robot_id, status, updated_at DESC);

            CREATE INDEX IF NOT EXISTS ix_pick_tasks_barcode
            ON pick_tasks(barcode, updated_at DESC);

            CREATE TABLE IF NOT EXISTS place_tasks (
                task_id TEXT NOT NULL PRIMARY KEY,
                barcode TEXT NOT NULL,
                area TEXT NOT NULL CHECK (area IN ('Upper', 'Lower')),
                robot_id TEXT NOT NULL,
                pallet_station_id TEXT NOT NULL,
                global_sequence INTEGER NOT NULL CHECK (global_sequence > 0),
                layer_number INTEGER NOT NULL CHECK (layer_number > 0),
                placement_id TEXT NOT NULL,
                task_seq INTEGER NULL,
                status TEXT NOT NULL CHECK (status IN ('Planned', 'Submitted', 'Executing', 'Done', 'Failed', 'Unknown')),
                version INTEGER NOT NULL CHECK (version >= 1),
                failure_detail TEXT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                finished_at TEXT NULL,
                FOREIGN KEY (barcode) REFERENCES box_flows(barcode),
                FOREIGN KEY (pallet_station_id) REFERENCES pallet_stations(pallet_station_id)
            );

            CREATE INDEX IF NOT EXISTS ix_place_tasks_robot_status
            ON place_tasks(robot_id, status, updated_at DESC);

            CREATE INDEX IF NOT EXISTS ix_place_tasks_barcode
            ON place_tasks(barcode, updated_at DESC);
            """),
        new(
            "0013",
            "Add production recovery cases",
            """
            CREATE TABLE IF NOT EXISTS recovery_cases (
                case_id TEXT NOT NULL PRIMARY KEY,
                target_kind TEXT NOT NULL CHECK (target_kind IN ('PickTask', 'PlaceTask', 'BoxFlow')),
                target_id TEXT NOT NULL,
                barcode TEXT NULL,
                reason TEXT NOT NULL CHECK (reason IN ('RobotTaskUnknown', 'HeldByRobotStalled', 'BoxFlowBlocked')),
                reason_detail TEXT NOT NULL,
                status TEXT NOT NULL CHECK (status IN ('Open', 'Resolved', 'Cancelled')),
                verdict TEXT NULL CHECK (verdict IN ('ConfirmedStillAtPickStation', 'ConfirmedHeldByRobot', 'ConfirmedPlaced')),
                resolved_by TEXT NULL,
                resolution_reason TEXT NULL,
                version INTEGER NOT NULL CHECK (version >= 1),
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                resolved_at TEXT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_recovery_cases_target
            ON recovery_cases(target_kind, target_id, status);

            CREATE INDEX IF NOT EXISTS ix_recovery_cases_status_updated
            ON recovery_cases(status, updated_at DESC, case_id DESC);
            """),
        new(
            "0014",
            "Add control lease and remote control policy",
            """
            CREATE TABLE IF NOT EXISTS control_leases (
                lease_id TEXT NOT NULL PRIMARY KEY,
                target TEXT NOT NULL,
                owner_user_id TEXT NOT NULL,
                terminal_id TEXT NOT NULL,
                status TEXT NOT NULL CHECK (status IN ('Held', 'Released', 'Expired', 'TakenOver')),
                last_heartbeat_at TEXT NOT NULL,
                version INTEGER NOT NULL CHECK (version >= 1),
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                ended_at TEXT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_control_leases_target_status
            ON control_leases(target, status, updated_at DESC);

            CREATE TABLE IF NOT EXISTS remote_control_policy (
                id INTEGER NOT NULL PRIMARY KEY CHECK (id = 1),
                enabled INTEGER NOT NULL CHECK (enabled IN (0, 1)),
                changed_by TEXT NULL,
                changed_at TEXT NOT NULL,
                version INTEGER NOT NULL CHECK (version >= 1)
            );

            INSERT OR IGNORE INTO remote_control_policy (id, enabled, changed_by, changed_at, version)
            VALUES (1, 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'), 1);
            """),
        new(
            "0015",
            "Drop pallet placement id uniqueness (pattern repeats share placement ids across layers)",
            """
            DROP INDEX IF EXISTS ux_pallet_placements_cycle_placement;
            """),
        new(
            "0016",
            "Persist server-issued terminal identity separately from request correlation",
            """
            ALTER TABLE command_records ADD COLUMN terminal_id TEXT NULL;
            """),
        new(
            "0017",
            "Persist operational alarms for acknowledge/reset lifecycle",
            """
            CREATE TABLE alarms (
                alarm_id TEXT PRIMARY KEY,
                code TEXT NOT NULL,
                severity TEXT NOT NULL,
                message TEXT NOT NULL,
                source TEXT NOT NULL,
                raised_at TEXT NOT NULL,
                acknowledged_at TEXT NULL,
                acknowledged_by TEXT NULL,
                reset_at TEXT NULL,
                reset_by TEXT NULL,
                state TEXT NOT NULL,
                version INTEGER NOT NULL
            );
            CREATE INDEX ix_alarms_state_raised ON alarms (state, raised_at DESC);
            """),
        new(
            "0018",
            "Add system config parameters with built-in seed keys",
            """
            CREATE TABLE IF NOT EXISTS system_configs (
                code TEXT NOT NULL PRIMARY KEY,
                name TEXT NOT NULL,
                value TEXT NULL,
                group_code TEXT NULL,
                is_system INTEGER NOT NULL CHECK (is_system IN (0, 1)),
                order_no INTEGER NOT NULL DEFAULT 100,
                remark TEXT NULL,
                version INTEGER NOT NULL CHECK (version >= 1),
                updated_by TEXT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_system_configs_group
            ON system_configs(group_code, order_no, code);

            INSERT OR IGNORE INTO system_configs
                (code, name, value, group_code, is_system, order_no, remark, version, updated_by, updated_at)
            VALUES
                ('security.session.lifetimeMinutes', '会话时长（分钟）', '480', 'security', 1, 10,
                 '登录时覆盖会话时长；缺失或非法回落部署默认。', 1, 'system:bootstrap',
                 strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('security.login.singleDeviceEnabled', '单设备登录', 'false', 'security', 1, 20,
                 '开启后同一账号新登录将撤销其余活动会话并中断其连接。', 1, 'system:bootstrap',
                 strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            """),
        new(
            "0019",
            "Add system dictionary types and data with built-in seeds",
            """
            CREATE TABLE IF NOT EXISTS sys_dict_types (
                code TEXT NOT NULL PRIMARY KEY,
                name TEXT NOT NULL,
                is_system INTEGER NOT NULL CHECK (is_system IN (0, 1)),
                is_closed INTEGER NOT NULL DEFAULT 0 CHECK (is_closed IN (0, 1)),
                order_no INTEGER NOT NULL DEFAULT 100,
                remark TEXT NULL,
                type_instance_id TEXT NOT NULL,
                version INTEGER NOT NULL CHECK (version >= 1),
                updated_by TEXT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS sys_dict_data (
                id TEXT NOT NULL PRIMARY KEY,
                type_code TEXT NOT NULL,
                label TEXT NOT NULL,
                value TEXT NOT NULL,
                is_enabled INTEGER NOT NULL CHECK (is_enabled IN (0, 1)),
                is_system INTEGER NOT NULL CHECK (is_system IN (0, 1)),
                is_core INTEGER NOT NULL DEFAULT 0 CHECK (is_core IN (0, 1)),
                order_no INTEGER NOT NULL DEFAULT 100,
                remark TEXT NULL,
                version INTEGER NOT NULL CHECK (version >= 1),
                updated_by TEXT NULL,
                updated_at TEXT NOT NULL,
                FOREIGN KEY(type_code) REFERENCES sys_dict_types(code) ON DELETE RESTRICT
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_sys_dict_data_type_value
            ON sys_dict_data(type_code, value);

            CREATE INDEX IF NOT EXISTS ix_sys_dict_data_type_order
            ON sys_dict_data(type_code, order_no, value);

            INSERT OR IGNORE INTO sys_dict_types
                (code, name, is_system, is_closed, order_no, remark, type_instance_id, version, updated_by, updated_at)
            VALUES
                ('MaterialKind', '物料分类', 1, 1, 10, '物料领域分类（封闭字典，禁止扩充）',
                 '01920000-0000-7000-8000-000000000001', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('UnitOfMeasure', '计量单位', 1, 0, 20, '物料与生产计量单位',
                 '01920000-0000-7000-8000-000000000002', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));

            INSERT OR IGNORE INTO sys_dict_data
                (id, type_code, label, value, is_enabled, is_system, is_core, order_no, remark, version, updated_by, updated_at)
            VALUES
                ('01920000-0000-7000-8000-000000000011', 'MaterialKind', '成品物料', 'FinishedGoods', 1, 1, 1, 10,
                 '参与装盘与下线扫码', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000012', 'MaterialKind', '包装物料', 'Packaging', 1, 1, 1, 20,
                 '参与纸箱包材能力匹配', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000021', 'UnitOfMeasure', '件 / 个 (piece)', 'piece', 1, 1, 1, 10,
                 '系统既有基线默认单位', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000022', 'UnitOfMeasure', '箱 (box)', 'box', 1, 1, 0, 20,
                 '箱装单位', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000023', 'UnitOfMeasure', '托 (pallet)', 'pallet', 1, 1, 0, 30,
                 '整托单位', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000024', 'UnitOfMeasure', '千克 (kg)', 'kg', 1, 1, 0, 40,
                 '重量单位', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            """),
        new(
            "0020",
            "Add spec column to materials",
            """
            ALTER TABLE materials ADD COLUMN spec TEXT NULL;
            """),
        new(
            "0021",
            "Add MaterialStatus dictionary and update MaterialKind name",
            """
            UPDATE sys_dict_types SET name = '物料类型' WHERE code = 'MaterialKind';

            INSERT OR IGNORE INTO sys_dict_types
                (code, name, is_system, is_closed, order_no, remark, type_instance_id, version, updated_by, updated_at)
            VALUES
                ('MaterialStatus', '物料状态', 1, 1, 30, '物料生命周期状态（封闭字典，禁止扩充）',
                 '01920000-0000-7000-8000-000000000003', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));

            INSERT OR IGNORE INTO sys_dict_data
                (id, type_code, label, value, is_enabled, is_system, is_core, order_no, remark, version, updated_by, updated_at)
            VALUES
                ('01920000-0000-7000-8000-000000000031', 'MaterialStatus', '在役', 'Active', 1, 1, 1, 10,
                 '在役物料，可正常参与生产与配方', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000032', 'MaterialStatus', '草稿', 'NeedsMapping', 1, 1, 1, 20,
                 '草稿/待配置物料，不可直接用于生产', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000033', 'MaterialStatus', '已停用', 'Inactive', 1, 1, 1, 30,
                 '已停用物料，已发布配方失效', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            """),
        new(
            "0022",
            "Add pallets master data table, PalletStatus/PalletArea dictionaries and A01-A10/B01-B10 seeds",
            """
            CREATE TABLE IF NOT EXISTS pallets (
                pallet_id TEXT NOT NULL PRIMARY KEY,
                code TEXT NOT NULL,
                code_normalized TEXT NOT NULL,
                name TEXT NOT NULL,
                area TEXT NOT NULL,
                length_mm NUMERIC NULL,
                width_mm NUMERIC NULL,
                height_mm NUMERIC NULL,
                max_load_kg NUMERIC NULL,
                status TEXT NOT NULL CHECK (status IN ('Active', 'Inactive')),
                notes TEXT NULL,
                version INTEGER NOT NULL CHECK (version >= 1),
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_pallets_code_normalized
            ON pallets(code_normalized);

            CREATE INDEX IF NOT EXISTS ix_pallets_area_status_code
            ON pallets(area, status, code_normalized);

            INSERT OR IGNORE INTO sys_dict_types
                (code, name, is_system, is_closed, order_no, remark, type_instance_id, version, updated_by, updated_at)
            VALUES
                ('PalletStatus', '托盘状态', 1, 1, 40, '托盘基础资料状态（封闭字典，禁止扩充）',
                 '01920000-0000-7000-8000-000000000004', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('PalletArea', '托盘区域', 1, 0, 50, '托盘所属区域（可扩展字典，内置 A/B 区）',
                 '01920000-0000-7000-8000-000000000005', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));

            INSERT OR IGNORE INTO sys_dict_data
                (id, type_code, label, value, is_enabled, is_system, is_core, order_no, remark, version, updated_by, updated_at)
            VALUES
                ('01920000-0000-7000-8000-000000000041', 'PalletStatus', '启用', 'Active', 1, 1, 1, 10,
                 '托盘基础资料已启用，可供配方与生产选择', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000042', 'PalletStatus', '停用', 'Inactive', 1, 1, 1, 20,
                 '托盘基础资料已停用，需补齐长宽高与最大载重后方可启用', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000051', 'PalletArea', 'A区', 'A', 1, 1, 1, 10,
                 'A区码垛位', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000052', 'PalletArea', 'B区', 'B', 1, 1, 1, 20,
                 'B区码垛位', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));

            WITH RECURSIVE idx(n) AS (
                SELECT 1
                UNION ALL
                SELECT n + 1 FROM idx WHERE n < 10
            )
            INSERT OR IGNORE INTO pallets
                (pallet_id, code, code_normalized, name, area, length_mm, width_mm, height_mm, max_load_kg, status, notes, version, created_at, updated_at)
            SELECT
                printf('01920000-0000-7000-8000-0000000001%02d', n),
                printf('A%02d', n),
                printf('A%02d', n),
                printf('A区%02d号托盘', n),
                'A',
                NULL, NULL, NULL, NULL,
                'Inactive',
                NULL,
                1,
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
            FROM idx
            UNION ALL
            SELECT
                printf('01920000-0000-7000-8000-0000000002%02d', n),
                printf('B%02d', n),
                printf('B%02d', n),
                printf('B区%02d号托盘', n),
                'B',
                NULL, NULL, NULL, NULL,
                'Inactive',
                NULL,
                1,
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
            FROM idx;
            """),
        new(
            "0023",
            "Add device staged activation columns, audit index, 6 system dictionaries and 6 device drafts",
            """
            ALTER TABLE device_ledger ADD COLUMN staged_revision INTEGER NULL;
            ALTER TABLE device_ledger ADD COLUMN staged_sha256 TEXT NULL;
            ALTER TABLE device_ledger ADD COLUMN staged_activation_id TEXT NULL;
            ALTER TABLE device_ledger ADD COLUMN activation_phase TEXT NOT NULL DEFAULT 'None';

            CREATE INDEX IF NOT EXISTS ix_device_write_audit_device_requested_id
            ON device_write_audit(device_id, requested_at_utc DESC, audit_id DESC);

            INSERT OR IGNORE INTO sys_dict_types
                (code, name, is_system, is_closed, order_no, remark, type_instance_id, version, updated_by, updated_at)
            VALUES
                ('DeviceType', '设备类型', 1, 0, 60, '设备分类（可扩展字典）',
                 '01920000-0000-7000-8000-000000000006', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('DeviceProtocol', '通信协议', 1, 1, 70, '设备通信协议（封闭字典，禁止扩充）',
                 '01920000-0000-7000-8000-000000000007', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('DeviceCriticality', '关键等级', 1, 1, 80, '设备关键等级（封闭字典，禁止扩充）',
                 '01920000-0000-7000-8000-000000000008', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('DeviceEnabledStatus', '启用状态', 1, 1, 90, '设备启停状态（封闭字典，禁止扩充）',
                 '01920000-0000-7000-8000-000000000009', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('DeviceRuntimeState', '运行状态', 1, 1, 100, '设备实时运行状态（封闭字典，禁止扩充）',
                 '01920000-0000-7000-8000-00000000000a', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('DeviceDataQuality', '数据质量', 1, 1, 110, '设备数据质量（封闭字典，禁止扩充）',
                 '01920000-0000-7000-8000-00000000000b', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));

            INSERT OR IGNORE INTO sys_dict_data
                (id, type_code, label, value, is_enabled, is_system, is_core, order_no, remark, version, updated_by, updated_at)
            VALUES
                ('01920000-0000-7000-8000-000000000061', 'DeviceType', '码垛机器人', 'Robot', 1, 1, 1, 10, '码垛机器人', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000062', 'DeviceType', '输送线', 'Conveyor', 1, 1, 1, 20, '输送线', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000063', 'DeviceType', '二维码相机', 'BarcodeScanner', 1, 1, 1, 30, '二维码扫码相机', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000064', 'DeviceType', '称重机', 'Scale', 1, 1, 1, 40, '称重设备', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000065', 'DeviceType', 'PLC控制器', 'Plc', 1, 1, 1, 50, 'PLC及自动化控制器', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

                ('01920000-0000-7000-8000-000000000071', 'DeviceProtocol', 'OPC UA', 'OpcUa', 1, 1, 1, 10, 'OPC Unified Architecture 协议', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000072', 'DeviceProtocol', 'Modbus TCP', 'ModbusTcp', 1, 1, 1, 20, 'Modbus TCP 协议', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000073', 'DeviceProtocol', '自定义TCP', 'CustomTcp', 1, 1, 1, 30, '自定义专有 TCP 协议', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

                ('01920000-0000-7000-8000-000000000081', 'DeviceCriticality', '核心关键', 'Critical', 1, 1, 1, 10, '主要关键生产设备', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000082', 'DeviceCriticality', '普通设备', 'Normal', 1, 1, 1, 20, '普通外围设备', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

                ('01920000-0000-7000-8000-000000000091', 'DeviceEnabledStatus', '启用', 'Enabled', 1, 1, 1, 10, '设备已启用', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000092', 'DeviceEnabledStatus', '停用', 'Disabled', 1, 1, 1, 20, '设备已停用', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

                ('01920000-0000-7000-8000-0000000000a1', 'DeviceRuntimeState', '就绪', 'Ready', 1, 1, 1, 10, '设备就绪', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000a2', 'DeviceRuntimeState', '连接中', 'Connecting', 1, 1, 1, 20, '设备连接中', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000a3', 'DeviceRuntimeState', '重连中', 'Reconnecting', 1, 1, 1, 30, '设备重连中', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000a4', 'DeviceRuntimeState', '故障', 'Faulted', 1, 1, 1, 40, '设备故障', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000a5', 'DeviceRuntimeState', '已停止', 'Stopped', 1, 1, 1, 50, '设备已停止', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000a6', 'DeviceRuntimeState', '同步中', 'Synchronizing', 1, 1, 1, 60, '数据同步中', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000a7', 'DeviceRuntimeState', '降级运行', 'Degraded', 1, 1, 1, 70, '降级运行', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

                ('01920000-0000-7000-8000-0000000000b1', 'DeviceDataQuality', '良好', 'Good', 1, 1, 1, 10, '数据质量良好', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000b2', 'DeviceDataQuality', '不确定', 'Uncertain', 1, 1, 1, 20, '数据质量不确定', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000b3', 'DeviceDataQuality', '异常', 'Bad', 1, 1, 1, 30, '数据质量异常', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000b4', 'DeviceDataQuality', '陈旧', 'Stale', 1, 1, 1, 40, '数据已失鲜', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000b5', 'DeviceDataQuality', '未知', 'Unknown', 1, 1, 1, 50, '数据质量未知', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));

            INSERT OR IGNORE INTO device_ledger
                (device_id, name, device_type, device_profile, protocol, connection_profile, binding_profile, enabled, criticality, timing_profile, revision, active_revision, configuration_sha256, staged_revision, staged_sha256, staged_activation_id, activation_phase, created_at_utc, updated_at_utc)
            VALUES
                ('ROBOT-01', '码垛机器人1号', 'Robot', 'Robot.V1', 'OpcUa', '{"host":"TODO_SITE_CONFIRMATION","port":4840,"extraOptions":{"endpointUrl":"opc.tcp://TODO_SITE_CONFIRMATION:4840/"}}', '{}', 0, 'Critical', '{"pollIntervalMs":1000,"timeoutMs":3000}', 1, NULL, NULL, NULL, NULL, NULL, 'None', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'), strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('ROBOT-02', '码垛机器人2号', 'Robot', 'Robot.V1', 'OpcUa', '{"host":"TODO_SITE_CONFIRMATION","port":4840,"extraOptions":{"endpointUrl":"opc.tcp://TODO_SITE_CONFIRMATION:4840/"}}', '{}', 0, 'Critical', '{"pollIntervalMs":1000,"timeoutMs":3000}', 1, NULL, NULL, NULL, NULL, NULL, 'None', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'), strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('CONVEYOR-01', '主输送线', 'Conveyor', 'Conveyor.V1', 'OpcUa', '{"host":"TODO_SITE_CONFIRMATION","port":4840,"extraOptions":{"endpointUrl":"opc.tcp://TODO_SITE_CONFIRMATION:4840/"}}', '{}', 0, 'Critical', '{"pollIntervalMs":1000,"timeoutMs":3000}', 1, NULL, NULL, NULL, NULL, NULL, 'None', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'), strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('CAM-01', '前置二维码相机', 'BarcodeScanner', 'Camera.V1', 'CustomTcp', '{"host":"TODO_SITE_CONFIRMATION","port":2001}', '{}', 0, 'Normal', '{"pollIntervalMs":1000,"timeoutMs":3000}', 1, NULL, NULL, NULL, NULL, NULL, 'None', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'), strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('CAM-02', '后置二维码相机', 'BarcodeScanner', 'Camera.V1', 'CustomTcp', '{"host":"TODO_SITE_CONFIRMATION","port":2002}', '{}', 0, 'Normal', '{"pollIntervalMs":1000,"timeoutMs":3000}', 1, NULL, NULL, NULL, NULL, NULL, 'None', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'), strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('SCALE-01', '动态称重机', 'Scale', 'Scale.V1', 'CustomTcp', '{"host":"TODO_SITE_CONFIRMATION","port":3001}', '{}', 0, 'Normal', '{"pollIntervalMs":1000,"timeoutMs":3000}', 1, NULL, NULL, NULL, NULL, NULL, 'None', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'), strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            """),
        new(
            "0024",
            "Add common enabled status and recipe domain dictionaries",
            """
            INSERT OR IGNORE INTO sys_dict_types
                (code, name, is_system, is_closed, order_no, remark, type_instance_id, version, updated_by, updated_at)
            VALUES
                ('CommonStatus', '通用状态', 1, 1, 35, '系统公共启用与停用状态（封闭字典）',
                 '01920000-0000-7000-8000-00000000000c', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('RecipeLifecycle', '配方生命周期', 1, 1, 120, '码垛配方生命周期状态（封闭字典）',
                 '01920000-0000-7000-8000-00000000000d', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('LayerRuleKind', '层排布规则', 1, 1, 130, '配方层结构展开规则（封闭字典）',
                 '01920000-0000-7000-8000-00000000000e', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('BoxRotation', '箱体旋转角', 1, 1, 140, '码垛箱位正交旋转角度（封闭字典）',
                 '01920000-0000-7000-8000-00000000000f', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('LabelFace', '标签朝向', 1, 1, 150, '纸箱标签面朝向（封闭字典）',
                 '01920000-0000-7000-8000-000000000010', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('ProductionEligibilityStatus', '生产资格状态', 1, 1, 160, '配方生产资格状态（封闭字典）',
                 '01920000-0000-7000-8000-000000000011', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));

            INSERT OR IGNORE INTO sys_dict_data
                (id, type_code, label, value, is_enabled, is_system, is_core, order_no, remark, version, updated_by, updated_at)
            VALUES
                ('01920000-0000-7000-8000-0000000000c1', 'CommonStatus', '启用', 'Enabled', 1, 1, 1, 10, '已启用', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000c2', 'CommonStatus', '停用', 'Disabled', 1, 1, 1, 20, '已停用', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

                ('01920000-0000-7000-8000-0000000000d1', 'RecipeLifecycle', '草稿', 'Draft', 1, 1, 1, 10, '草稿设计中', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000d2', 'RecipeLifecycle', '待复核', 'ReviewReady', 1, 1, 1, 20, '设计完成待复核', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000d3', 'RecipeLifecycle', '已批准', 'Approved', 1, 1, 1, 30, '复核通过可发布', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000d4', 'RecipeLifecycle', '已发布', 'Published', 1, 1, 1, 40, '已发布不可修改', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000d5', 'RecipeLifecycle', '待重新校验', 'NeedsRevalidation', 1, 1, 1, 50, '依赖变更待复验', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000d6', 'RecipeLifecycle', '已停用', 'Disabled', 1, 1, 1, 60, '已停用禁止生产', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

                ('01920000-0000-7000-8000-0000000000e1', 'LayerRuleKind', '单层重复', 'SinglePatternRepeat', 1, 1, 1, 10, '各层重复相同层型', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000e2', 'LayerRuleKind', '奇偶层交替', 'Alternating', 1, 1, 1, 20, '奇数层与偶数层交错', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

                ('01920000-0000-7000-8000-0000000000f1', 'BoxRotation', '0° (正向)', 'Deg0', 1, 1, 1, 10, '保持正向', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000f2', 'BoxRotation', '90° (右旋)', 'Deg90', 1, 1, 1, 20, '顺时针90度', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000f3', 'BoxRotation', '180° (反向)', 'Deg180', 1, 1, 1, 30, '旋转180度', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-0000000000f4', 'BoxRotation', '270° (左旋)', 'Deg270', 1, 1, 1, 40, '顺时针270度', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

                ('01920000-0000-7000-8000-000000000101', 'LabelFace', '前向 (外侧)', 'Front', 1, 1, 1, 10, '标签朝前/外侧', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000102', 'LabelFace', '后向 (内侧)', 'Back', 1, 1, 1, 20, '标签朝后/内侧', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000103', 'LabelFace', '左向', 'Left', 1, 1, 1, 30, '标签朝左', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000104', 'LabelFace', '右向', 'Right', 1, 1, 1, 40, '标签朝右', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

                ('01920000-0000-7000-8000-000000000111', 'ProductionEligibilityStatus', '具备生产资格', 'Eligible', 1, 1, 1, 10, '符合当前生产能力要求', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000112', 'ProductionEligibilityStatus', '不具备资格', 'Ineligible', 1, 1, 1, 20, '不符合当前生产能力要求', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('01920000-0000-7000-8000-000000000113', 'ProductionEligibilityStatus', '待评估', 'NotEvaluated', 1, 1, 1, 30, '尚未评估生产资格', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            """),
        new(
            "0025",
            "Add label_face column to materials table and standardize LabelFace dict labels",
            """
            ALTER TABLE materials ADD COLUMN label_face TEXT NULL DEFAULT 'Right';
            UPDATE materials SET label_face = 'Right' WHERE kind = 'Packaging' AND (label_face IS NULL OR label_face = '');
            UPDATE sys_dict_data SET label = '右侧面' WHERE type_code = 'LabelFace' AND value = 'Right';
            UPDATE sys_dict_data SET label = '正面' WHERE type_code = 'LabelFace' AND value = 'Front';
            UPDATE sys_dict_data SET label = '背面' WHERE type_code = 'LabelFace' AND value = 'Back';
            UPDATE sys_dict_data SET label = '左侧面' WHERE type_code = 'LabelFace' AND value = 'Left';
            """),
        new(
            "0026",
            "Add pallet station calibrations and pick baseline points",
            """
            CREATE TABLE IF NOT EXISTS pallet_station_calibrations (
                calibration_id TEXT NOT NULL PRIMARY KEY,
                target_type TEXT NOT NULL CHECK (target_type IN ('Station', 'PickBaseline')),
                target_id TEXT NOT NULL,
                area TEXT NOT NULL CHECK (area IN ('A', 'B')),
                station_id TEXT NULL,
                x REAL NOT NULL,
                y REAL NOT NULL,
                z REAL NOT NULL,
                r REAL NOT NULL,
                version INTEGER NOT NULL CHECK (version >= 1),
                updated_by TEXT NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                remark TEXT NULL
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ux_pallet_station_calibrations_target_id
            ON pallet_station_calibrations(target_id);

            CREATE UNIQUE INDEX IF NOT EXISTS ux_pallet_station_calibrations_pick_baseline_area
            ON pallet_station_calibrations(area)
            WHERE target_type = 'PickBaseline';

            CREATE INDEX IF NOT EXISTS ix_pallet_station_calibrations_area
            ON pallet_station_calibrations(area);

            WITH RECURSIVE idx(n) AS (
                SELECT 1
                UNION ALL
                SELECT n + 1 FROM idx WHERE n < 10
            )
            INSERT OR IGNORE INTO pallet_station_calibrations (
                calibration_id, target_type, target_id, area, station_id,
                x, y, z, r, version, updated_by, created_at, updated_at, remark
            )
            SELECT
                printf('01920000-0000-7000-8000-0000000003%02d', n),
                'Station',
                printf('A1%02d', n),
                'A',
                printf('A1%02d', n),
                0.0, 0.0, 0.0, 0.0,
                1,
                'system:bootstrap',
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
                printf('A区托盘工位A1%02d初始物理世界坐标标定原点', n)
            FROM idx
            UNION ALL
            SELECT
                printf('01920000-0000-7000-8000-0000000004%02d', n),
                'Station',
                printf('B1%02d', n),
                'B',
                printf('B1%02d', n),
                0.0, 0.0, 0.0, 0.0,
                1,
                'system:bootstrap',
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
                printf('B区托盘工位B1%02d初始物理世界坐标标定原点', n)
            FROM idx
            UNION ALL
            SELECT
                '01920000-0000-7000-8000-000000000501',
                'PickBaseline',
                'PICK_A',
                'A',
                NULL,
                0.0, 0.0, 0.0, 0.0,
                1,
                'system:bootstrap',
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
                'A区来料输送线抓取点基准坐标'
            UNION ALL
            SELECT
                '01920000-0000-7000-8000-000000000502',
                'PickBaseline',
                'PICK_B',
                'B',
                NULL,
                0.0, 0.0, 0.0, 0.0,
                1,
                'system:bootstrap',
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
                strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
                'B区来料输送线抓取点基准坐标';
            """),
        new(
            "0027",
            "Align CONVEYOR-01 ledger with RiFeng EdgeLink live points",
            """
            UPDATE device_ledger
            SET
                name = '输送线',
                enabled = 1,
                connection_profile = '{"host":"127.0.0.1","port":48421,"extraOptions":{"endpointUrl":"opc.tcp://127.0.0.1:48421/EdgeLinkServer"}}',
                binding_profile = '{"profileId":"Conveyor.V1.OpcUa","protocol":"OpcUa","points":{"Watchdog.LocalHeartbeat":{"nodeId":"ns=2;s=本站通讯心跳"},"Watchdog.RemoteHeartbeat":{"nodeId":"ns=2;s=远程通讯心跳"},"Recipe.BoxLength":{"nodeId":"ns=2;s=箱子长度"},"Recipe.BoxWidth":{"nodeId":"ns=2;s=箱子宽度"},"Recipe.BoxHeight":{"nodeId":"ns=2;s=箱子高度"},"Station3011.ScanRequest":{"nodeId":"ns=2;s=3011扫码请求"},"Station3011.ScanDone":{"nodeId":"ns=2;s=3011扫码完成"},"Station3011.Barcode":{"nodeId":"ns=2;s=3011条码"},"Station3012.ScaleRequest":{"nodeId":"ns=2;s=3012称重请求"},"Station3012.DataRequest":{"nodeId":"ns=2;s=3012数据请求"},"Station3012.DataAck":{"nodeId":"ns=2;s=3012数据接收完成"},"Station3012.ScaleDone":{"nodeId":"ns=2;s=3012称重完成"},"Station3012.GrossWeight":{"nodeId":"ns=2;s=毛重"},"Station3012.NetWeight":{"nodeId":"ns=2;s=净重"},"Station3012.QualityFlag":{"nodeId":"ns=2;s=3012不良品标识"},"Station3022.ScanRequest":{"nodeId":"ns=2;s=3022扫码请求"},"Station3022.DataRequest":{"nodeId":"ns=2;s=3022数据请求"},"Station3022.DataAck":{"nodeId":"ns=2;s=3022数据接收完成"},"Station3022.ScanDone":{"nodeId":"ns=2;s=3022扫码完成"},"Station3022.Barcode":{"nodeId":"ns=2;s=3022条码"},"Station3026.Destination":{"nodeId":"ns=2;s=3026目的地"},"Station3028.DataReady":{"nodeId":"ns=2;s=3028数据发送"},"Station3028.PickRequest":{"nodeId":"ns=2;s=3028取料请求"},"Station3028.Barcode":{"nodeId":"ns=2;s=3028条码"},"Station3028.GrossWeight":{"nodeId":"ns=2;s=3028毛重"},"Station3028.NetWeight":{"nodeId":"ns=2;s=3028净重"},"Station3028.BoxLength":{"nodeId":"ns=2;s=3028箱子长度"},"Station3028.BoxWidth":{"nodeId":"ns=2;s=3028箱子宽度"},"Station3028.BoxHeight":{"nodeId":"ns=2;s=3028箱子高度"},"Station3028.DataAck":{"nodeId":"ns=2;s=3028数据接收完成"},"Station3028.PickDone":{"nodeId":"ns=2;s=3028取料完成"},"Station3028.QualityFlag":{"nodeId":"ns=2;s=3028不良品标识"},"Station3032.DataReady":{"nodeId":"ns=2;s=3032数据发送"},"Station3032.PickRequest":{"nodeId":"ns=2;s=3032取料请求"},"Station3032.Barcode":{"nodeId":"ns=2;s=3032条码"},"Station3032.GrossWeight":{"nodeId":"ns=2;s=3032毛重"},"Station3032.NetWeight":{"nodeId":"ns=2;s=3032净重"},"Station3032.BoxLength":{"nodeId":"ns=2;s=3032箱子长度"},"Station3032.BoxWidth":{"nodeId":"ns=2;s=3032箱子宽度"},"Station3032.BoxHeight":{"nodeId":"ns=2;s=3032箱子高度"},"Station3032.QualityFlag":{"nodeId":"ns=2;s=3032不良品标识"},"Station3032.DataAck":{"nodeId":"ns=2;s=3032数据接收完成"},"Station3032.PickDone":{"nodeId":"ns=2;s=3032取料完成"},"Status.Running":{"nodeId":"ns=2;s=Status.Running"},"Status.Fault":{"nodeId":"ns=2;s=Status.Fault"},"Speed":{"nodeId":"ns=2;s=Speed"}},"operations":{"Command.Start":{"nodeId":"ns=2;s=Command.Start"},"Command.Stop":{"nodeId":"ns=2;s=Command.Stop"},"Command.Reset":{"nodeId":"ns=2;s=Command.Reset"}}}',
                timing_profile = '{"pollIntervalMs":500,"timeoutMs":3000}',
                updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
            WHERE device_id = 'CONVEYOR-01';

            UPDATE device_config_assets
            SET content_json = json_set(content_json, '$.name', '输送线')
            WHERE asset_key = 'CONVEYOR-01/profile';
            """),
        new(
            "0028",
            "Label management payload columns, default recipe flag, active index, and MES configs",
            """
            CREATE TABLE box_flows_new (
                barcode TEXT NOT NULL PRIMARY KEY,
                batch_id TEXT NULL,
                recipe_version_id TEXT NOT NULL,
                recipe_snapshot_json TEXT NOT NULL,
                stage TEXT NOT NULL CHECK (stage IN ('Identified', 'Weighing', 'Judged', 'Weighed', 'RejectedNg', 'Routing', 'RouteCommitted', 'Routed', 'Picking', 'HeldByRobot', 'Placing', 'Placed', 'Blocked')),
                version INTEGER NOT NULL CHECK (version >= 1),
                qr_req_seq INTEGER NOT NULL CHECK (qr_req_seq >= 0),
                qr_result_seq INTEGER NULL,
                scale_req_seq INTEGER NULL,
                weight_result_seq INTEGER NULL,
                routing_req_seq INTEGER NULL,
                route TEXT NULL CHECK (route IN ('Upper', 'Lower', 'Manual')),
                routing_policy_version TEXT NULL,
                route_result_seq INTEGER NULL,
                routed_at TEXT NULL,
                weight_kg REAL NULL,
                weight_unit TEXT NULL,
                weight_quality TEXT NOT NULL CHECK (weight_quality IN ('Unknown', 'Good', 'Uncertain', 'Bad', 'Stale')),
                weight_freshness TEXT NOT NULL CHECK (weight_freshness IN ('Unknown', 'Fresh', 'Aging', 'Stale')),
                weight_stable INTEGER NOT NULL CHECK (weight_stable IN (0, 1)),
                weight_observed_at TEXT NULL,
                policy_version TEXT NULL,
                deviation_kg REAL NULL,
                deviation_percent REAL NULL,
                verdict TEXT NULL CHECK (verdict IN ('Continue', 'Ng')),
                judgment_reason TEXT NULL,
                blocked_reason TEXT NULL CHECK (blocked_reason IN ('WeightEvidenceInvalid', 'WeightPolicyUnconfigured', 'WeightBaselineMissing', 'ScaleResultUnknown', 'CompletionConflict', 'RouteIdentityMismatch', 'RouteReadFailed', 'RoutePolicyUnconfigured', 'RouteDomainUnavailable', 'RouteCompletionConflict')),
                block_detail TEXT NULL,
                identified_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                ended_at TEXT NULL,
                gross_weight_kg REAL NULL,
                net_weight_kg REAL NULL,
                material_binding_status TEXT NOT NULL DEFAULT 'Bound',
                FOREIGN KEY (batch_id) REFERENCES batches(batch_id)
            );

            INSERT INTO box_flows_new (
                barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
                qr_req_seq, qr_result_seq, scale_req_seq, weight_result_seq,
                routing_req_seq, route, routing_policy_version, route_result_seq, routed_at,
                weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
                weight_observed_at, policy_version, deviation_kg, deviation_percent,
                verdict, judgment_reason, blocked_reason, block_detail,
                identified_at, updated_at, ended_at,
                gross_weight_kg, net_weight_kg, material_binding_status)
            SELECT
                barcode, batch_id, recipe_version_id, recipe_snapshot_json, stage, version,
                qr_req_seq, qr_result_seq, scale_req_seq, weight_result_seq,
                routing_req_seq, route, routing_policy_version, route_result_seq, routed_at,
                weight_kg, weight_unit, weight_quality, weight_freshness, weight_stable,
                weight_observed_at, policy_version, deviation_kg, deviation_percent,
                verdict, judgment_reason, blocked_reason, block_detail,
                identified_at, updated_at, ended_at,
                NULL, NULL, 'Bound'
            FROM box_flows;

            DROP TABLE box_flows;

            ALTER TABLE box_flows_new RENAME TO box_flows;

            CREATE INDEX IF NOT EXISTS ix_box_flows_stage_updated
            ON box_flows(stage, updated_at DESC, barcode DESC);

            CREATE INDEX IF NOT EXISTS ix_box_flows_active
            ON box_flows(stage, material_binding_status);

            ALTER TABLE recipe_versions ADD COLUMN is_default INTEGER NOT NULL DEFAULT 0;

            INSERT OR IGNORE INTO system_configs (code, name, value, group_code, is_system, order_no, remark, version, updated_by, updated_at)
            VALUES
                ('Mes.Integration.Enabled', 'MES集成启用开关', 'false', 'Integration', 1, 10, '是否在S1扫码时实时与工厂MES/ERP交互富化物料信息', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Mes.Integration.BaseUrl', 'MES服务基础接口地址', 'http://127.0.0.1:8080', 'Integration', 1, 20, 'MES API 基础 URL', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Mes.Integration.ApiKey', 'MES接口访问秘钥', '', 'Integration', 1, 30, 'MES 认证 ApiKey', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Mes.Integration.SecretKey', 'MES接口签名私钥', '', 'Integration', 1, 40, 'MES 认证 SecretKey', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Mes.Integration.TimeoutMs', 'MES接口超时时间(毫秒)', '3000', 'Integration', 1, 50, 'MES 请求超时毫秒数', 1, 'system:bootstrap', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            """),
        new(
            "0029",
            "Add box flow metadata columns and transactional mes outbox events table",
            """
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
            """),
    ];

    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await MigrationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConfigureConnection();
            database.Ado.ExecuteCommand(
                """
                CREATE TABLE IF NOT EXISTS schema_history (
                    version TEXT NOT NULL PRIMARY KEY,
                    description TEXT NOT NULL,
                    checksum TEXT NOT NULL,
                    applied_at TEXT NOT NULL
                );
                """);

            foreach (var migration in Migrations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ApplyMigration(migration);
            }

            var integrity = database.Ado.GetString("PRAGMA quick_check;");
            if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"SQLite quick_check failed: {integrity}");
            }

            await ValidateAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            MigrationLock.Release();
        }
    }

    public async Task ValidateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var databasePath = Path.GetFullPath(options.Value.DatabasePath, AppContext.BaseDirectory);
        if (!File.Exists(databasePath))
        {
            throw new InvalidOperationException($"Business database does not exist at '{databasePath}'.");
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            DefaultTimeout = options.Value.BusyTimeoutSeconds,
        }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await ValidateMigrationHistoryAsync(connection, cancellationToken).ConfigureAwait(false);
        await ValidateSchemaShapeAsync(connection, cancellationToken).ConfigureAwait(false);
        await ValidateIntegrityAsync(connection, cancellationToken).ConfigureAwait(false);
    }

    public async Task<BusinessSchemaStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ValidateAsync(cancellationToken).ConfigureAwait(false);
            await ProbeWritableAsync(cancellationToken).ConfigureAwait(false);
            return new BusinessSchemaStatus(CurrentVersion, true, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new BusinessSchemaStatus(
                "unknown",
                false,
                $"Business database is unavailable: {exception.Message}");
        }
    }

    private async Task ProbeWritableAsync(CancellationToken cancellationToken)
    {
        var databasePath = Path.GetFullPath(options.Value.DatabasePath, AppContext.BaseDirectory);
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            DefaultTimeout = options.Value.BusyTimeoutSeconds,
        }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (var timeout = connection.CreateCommand())
        {
            timeout.CommandText = $"PRAGMA busy_timeout={options.Value.BusyTimeoutSeconds * 1000};";
            await timeout.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText =
            "UPDATE schema_history SET applied_at = $probeValue WHERE version = $version;";
        command.Parameters.AddWithValue("$probeValue", "DPS_WRITE_PROBE_ROLLBACK");
        command.Parameters.AddWithValue("$version", CurrentVersion);
        var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affected != 1)
        {
            throw new InvalidOperationException("Business database write probe did not update the current schema row.");
        }

        await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task ValidateMigrationHistoryAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var applied = new Dictionary<string, string>(StringComparer.Ordinal);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT version, checksum FROM schema_history ORDER BY version;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                applied.Add(reader.GetString(0), reader.GetString(1));
            }
        }

        var knownVersions = Migrations.Select(migration => migration.Version).ToHashSet(StringComparer.Ordinal);
        var unknownVersions = applied.Keys.Where(version => !knownVersions.Contains(version)).ToArray();
        if (unknownVersions.Length > 0)
        {
            throw new InvalidOperationException(
                $"Business database contains unsupported future migration(s): {string.Join(", ", unknownVersions)}.");
        }

        foreach (var migration in Migrations)
        {
            if (!applied.TryGetValue(migration.Version, out var checksum))
            {
                throw new InvalidOperationException(
                    $"Business database is missing required migration {migration.Version}; current is {CurrentVersion}.");
            }

            if (!string.Equals(checksum, migration.Checksum, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Migration checksum mismatch for version {migration.Version}. Database={checksum}, Code={migration.Checksum}.");
            }
        }
    }

    private static async Task ValidateSchemaShapeAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        foreach (var (tableName, requiredColumns) in RequiredTableColumns)
        {
            var actualColumns = new List<string>();
            await using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA table_info('{tableName}');";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                actualColumns.Add(reader.GetString(1));
            }

            if (!actualColumns.SequenceEqual(requiredColumns, StringComparer.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Business table {tableName} does not match the required {CurrentVersion} schema. " +
                    $"Expected=[{string.Join(",", requiredColumns)}], Actual=[{string.Join(",", actualColumns)}].");
            }
        }

        foreach (var indexName in RequiredIndexes)
        {
            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = $indexName;";
            command.Parameters.AddWithValue("$indexName", indexName);
            var count = Convert.ToInt32(
                await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
                System.Globalization.CultureInfo.InvariantCulture);
            if (count != 1)
            {
                throw new InvalidOperationException($"Business database is missing required index {indexName}.");
            }
        }
    }

    private static async Task ValidateIntegrityAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await using (var journalCommand = connection.CreateCommand())
        {
            journalCommand.CommandText = "PRAGMA journal_mode;";
            var journalMode = Convert.ToString(
                await journalCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
                System.Globalization.CultureInfo.InvariantCulture);
            if (!string.Equals(journalMode, "wal", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Business database journal_mode must be WAL, but is {journalMode}.");
            }
        }

        await using (var quickCheckCommand = connection.CreateCommand())
        {
            quickCheckCommand.CommandText = "PRAGMA quick_check;";
            var quickCheck = Convert.ToString(
                await quickCheckCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
                System.Globalization.CultureInfo.InvariantCulture);
            if (!string.Equals(quickCheck, "ok", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Business database quick_check failed: {quickCheck}.");
            }
        }

        await using var foreignKeyCommand = connection.CreateCommand();
        foreignKeyCommand.CommandText = "PRAGMA foreign_key_check;";
        await using var violations = await foreignKeyCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (await violations.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Business database foreign_key_check reported a violation.");
        }
    }

    private void ApplyMigration(MigrationDefinition migration)
    {
        var checksum = migration.Checksum;
        var existing = database.Ado.GetDataTable(
            "SELECT checksum FROM schema_history WHERE version = @version;",
            new SugarParameter("@version", migration.Version));

        if (existing.Rows.Count == 1)
        {
            var recordedChecksum = Convert.ToString(existing.Rows[0]["checksum"], System.Globalization.CultureInfo.InvariantCulture);
            if (!string.Equals(recordedChecksum, checksum, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Migration checksum mismatch for version {migration.Version}. Database={recordedChecksum}, Code={checksum}.");
            }

            return;
        }

        var result = database.Ado.UseTran(() =>
        {
            database.Ado.ExecuteCommand(migration.Sql);
            database.Ado.ExecuteCommand(
                """
                INSERT INTO schema_history(version, description, checksum, applied_at)
                VALUES (@version, @description, @checksum, @appliedAt);
                """,
                new SugarParameter("@version", migration.Version),
                new SugarParameter("@description", migration.Description),
                new SugarParameter("@checksum", checksum),
                new SugarParameter("@appliedAt", DateTimeOffset.UtcNow.ToString("O")));
        });

        if (!result.IsSuccess)
        {
            throw new InvalidOperationException(
                $"Business database migration {migration.Version} failed.",
                result.ErrorException);
        }
    }

    private void ConfigureConnection()
    {
        database.Ado.ExecuteCommand("PRAGMA journal_mode=WAL;");
        database.Ado.ExecuteCommand("PRAGMA foreign_keys=ON;");
        database.Ado.ExecuteCommand("PRAGMA synchronous=FULL;");
        database.Ado.ExecuteCommand(
            $"PRAGMA busy_timeout={options.Value.BusyTimeoutSeconds * 1000};");
    }

    private sealed record MigrationDefinition(string Version, string Description, string Sql)
    {
        public string Checksum { get; } = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Sql)));
    }
}
