using System.Reflection;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Runtime;
using Domec.DPS.Server.Security;

namespace Domec.DPS.Contract.Tests;

public sealed class CommandEventCatalogConsistencyTests
{
    private static readonly string RealtimeSchemaPath = Path.Combine(
        AppContext.BaseDirectory,
        "contracts",
        "generated",
        "realtime",
        "command-state-changed.schema.json");

    private static readonly string OperationGateMatrixPath = Path.Combine(
        AppContext.BaseDirectory,
        "contracts",
        "operation-gate-matrix.json");

    /// <summary>
    /// Public Catalog of Command-state values exposed by the realtime Contract.
    /// Transport-only states (Queued, Sending, ProtocolSucceeded, ProtocolRejected, ConnectionLost)
    /// are intentionally excluded—see <see cref="Public_application_command_state_excludes_transport_only_states"/>.
    /// </summary>
    private static readonly HashSet<string> ExpectedCommandStates =
        new(StringComparer.Ordinal)
        {
            "Requested",
            "Validating",
            "Accepted",
            "Executing",
            "Completed",
            "Rejected",
            "Failed",
            "TimedOut",
            "Cancelled",
            "Unknown",
        };

    /// <summary>
    /// Transport-only states that may appear in device/protocol layers but must never be
    /// projected onto the public Application Command state machine.
    /// </summary>
    private static readonly HashSet<string> TransportOnlyStates =
        new(StringComparer.Ordinal)
        {
            "Queued",
            "Sending",
            "ProtocolSucceeded",
            "ProtocolRejected",
            "ConnectionLost",
        };

    /// <summary>
    /// Closed Catalog of Error Codes that may appear in Problem Details <c>code</c> extensions.
    /// Adding a new code requires updating this Catalog, the ApiExceptionHandler/Endpoint mappings
    /// and the machine traceability contract in the same change.
    /// </summary>
    private static readonly HashSet<string> ExpectedErrorCodes =
        new(StringComparer.Ordinal)
        {
            // Command gate (CommandGateEvaluator)
            "PermissionDenied",
            "RecentReauthenticationRequired",
            "CommandReasonRequired",
            "OperatingModeNotAllowed",
            "RuntimeStateNotAllowed",
            "ServiceNotReady",
            "OperationalNotReady",
            "DeviceEvidenceNotReady",
            "TargetStateGateNotSatisfied",
            "ExpectedVersionRequired",
            // Command endpoints / runtime readiness
            "CommandStatusAccessDenied",
            "DpsDatabaseUnavailable",
            "IdentityDatabaseUnavailable",
            "RealtimeDeliveryUnavailable",
            "RuntimeServiceNotReady",
            // API exception handler
            "AntiForgeryValidationFailed",
            "CommandIdPayloadMismatch",
            "CommandNotFound",
            "QueueCapacityExceeded",
            "UnsupportedCommandType",
            "InvalidRequest",
            "InternalServerError",
            "DomainRuleViolation",
            // Auth endpoints
            "InvalidCredentials",
            "AccountLocked",
            "AccountDisabled",
            "AccountUnavailable",
            "WorkstationNotLocked",
            "PasswordChangeRejected",
            "IdentityUpdateFailed",
            "SessionUnavailable",
            // Realtime delivery health
            "RealtimeDeliveryNotInitialized",
            "RealtimeDeliveryStale",
            "RealtimeDeliveryPublishFailed",
            "RealtimeDeliveryReadFailed",
            "RealtimeDeliveryInvariantViolated",
        };

    /// <summary>
    /// Closed Catalog of Realtime Event types (the <c>type</c> field of the SignalR Envelope).
    /// Adding a new type requires a new generated/<c>realtime/*.schema.json</c> and Contract Test.
    /// </summary>
    private static readonly HashSet<string> ExpectedRealtimeEventTypes =
        new(StringComparer.Ordinal)
        {
            "CommandStateChanged",
            "RecipeVersionChanged",
            "BatchChanged",
            "PalletStationChanged",
            "BarcodeLabelChanged",
            "RecoveryCaseChanged",
            "ControlLeaseChanged",
            "SystemDictUpdated",
            "BomChanged",
        };

    [Fact]
    public void Command_state_enum_is_consistent_between_csharp_enum_and_realtime_json_schema()
    {
        var csharpStates = Enum.GetNames<CommandState>();
        Assert.Equal(ExpectedCommandStates, csharpStates.ToHashSet(StringComparer.Ordinal));

        using var document = JsonDocument.Parse(File.ReadAllText(RealtimeSchemaPath));
        var schemaStates = document.RootElement
            .GetProperty("$defs")
            .GetProperty("commandStateChanged")
            .GetProperty("properties")
            .GetProperty("state")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(item => item.GetString()!)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(ExpectedCommandStates, schemaStates);
        Assert.Equal("CommandStateChanged",
            document.RootElement.GetProperty("properties").GetProperty("type").GetProperty("const").GetString());
    }

    [Fact]
    public void Error_code_catalog_is_closed_and_covers_known_command_gate_codes()
    {
        var policy = BuildHighRiskPolicy();
        var catalogCodes = new HashSet<string>(StringComparer.Ordinal);

        // AuthorizationAndIntent deny paths
        CollectDenyCode(
            CommandGateEvaluator.EvaluateAuthorizationAndIntent(policy, permissionGranted: false, recentReauthenticationSatisfied: true, reason: "ops"),
            catalogCodes);
        CollectDenyCode(
            CommandGateEvaluator.EvaluateAuthorizationAndIntent(policy, permissionGranted: true, recentReauthenticationSatisfied: false, reason: "ops"),
            catalogCodes);
        CollectDenyCode(
            CommandGateEvaluator.EvaluateAuthorizationAndIntent(policy, permissionGranted: true, recentReauthenticationSatisfied: true, reason: null),
            catalogCodes);

        // RuntimeReadiness deny paths
        CollectDenyCode(
            CommandGateEvaluator.EvaluateRuntimeReadiness(
                policy,
                operatingMode: "Unknown",
                runtimeState: "Ready",
                serviceReady: true,
                serviceDisabledReason: null,
                operationalReady: true,
                operationalDisabledReasons: []),
            catalogCodes);
        CollectDenyCode(
            CommandGateEvaluator.EvaluateRuntimeReadiness(
                policy,
                operatingMode: "Manual",
                runtimeState: "Unknown",
                serviceReady: true,
                serviceDisabledReason: null,
                operationalReady: true,
                operationalDisabledReasons: []),
            catalogCodes);
        CollectDenyCode(
            CommandGateEvaluator.EvaluateRuntimeReadiness(
                policy,
                operatingMode: "Manual",
                runtimeState: "Ready",
                serviceReady: false,
                serviceDisabledReason: null,
                operationalReady: true,
                operationalDisabledReasons: []),
            catalogCodes);
        CollectDenyCode(
            CommandGateEvaluator.EvaluateRuntimeReadiness(
                policy,
                operatingMode: "Manual",
                runtimeState: "Ready",
                serviceReady: true,
                serviceDisabledReason: null,
                operationalReady: false,
                operationalDisabledReasons: ["OperationalNotReady"]),
            catalogCodes);

        // TargetEvidenceAndVersion deny paths
        CollectDenyCode(
            CommandGateEvaluator.EvaluateTargetEvidenceAndVersion(
                policy,
                expectedVersion: 1L,
                goodFreshDeviceEvidence: false,
                targetStateEvidence: true),
            catalogCodes);
        CollectDenyCode(
            CommandGateEvaluator.EvaluateTargetEvidenceAndVersion(
                policy,
                expectedVersion: 1L,
                goodFreshDeviceEvidence: true,
                targetStateEvidence: false),
            catalogCodes);
        CollectDenyCode(
            CommandGateEvaluator.EvaluateTargetEvidenceAndVersion(
                policy,
                expectedVersion: null,
                goodFreshDeviceEvidence: true,
                targetStateEvidence: true),
            catalogCodes);

        // Every emitted Command gate deny code must be in the closed Catalog
        Assert.Subset(ExpectedErrorCodes, catalogCodes);
        Assert.NotEmpty(catalogCodes);
    }

    [Fact]
    public void Error_code_catalog_covers_known_runtime_and_endpoint_codes()
    {
        // Sanity check: each well-known runtime/endpoint error code is present in the Catalog.
        var knownRuntimeAndEndpointCodes = new[]
        {
            "CommandStatusAccessDenied",
            "DpsDatabaseUnavailable",
            "IdentityDatabaseUnavailable",
            "RealtimeDeliveryUnavailable",
            "RuntimeServiceNotReady",
            "RealtimeDeliveryNotInitialized",
            "RealtimeDeliveryStale",
            "RealtimeDeliveryPublishFailed",
            "RealtimeDeliveryReadFailed",
            "RealtimeDeliveryInvariantViolated",
            "AntiForgeryValidationFailed",
            "CommandIdPayloadMismatch",
            "CommandNotFound",
            "QueueCapacityExceeded",
            "UnsupportedCommandType",
            "InvalidRequest",
            "InternalServerError",
        };

        foreach (var code in knownRuntimeAndEndpointCodes)
        {
            Assert.Contains(code, ExpectedErrorCodes);
        }
    }

    [Fact]
    public void Error_code_catalog_constants_are_unique_and_ordinal()
    {
        Assert.Equal(
            ExpectedErrorCodes.Count,
            ExpectedErrorCodes.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Realtime_event_type_catalog_matches_generated_schema_const()
    {
        var schemaDirectory = Path.GetDirectoryName(RealtimeSchemaPath)!;
        var schemaTypes = Directory.GetFiles(schemaDirectory, "*.schema.json")
            .Select(path =>
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                return document.RootElement
                    .GetProperty("properties")
                    .GetProperty("type")
                    .GetProperty("const")
                    .GetString()!;
            })
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(ExpectedRealtimeEventTypes, schemaTypes);
    }

    [Fact]
    public void Public_application_command_state_excludes_transport_only_states()
    {
        // CONTRACT-GAP-001: Queued, Sending, ProtocolSucceeded, ProtocolRejected and
        // ConnectionLost are DeviceTransportStatus values. They MUST NOT leak into the
        // public Application Command state machine because HTTP 202 only signals
        // acceptance, not mechanical completion.
        var publicStates = Enum.GetNames<CommandState>().ToHashSet(StringComparer.Ordinal);

        foreach (var transportOnly in TransportOnlyStates)
        {
            Assert.DoesNotContain(transportOnly, publicStates);
        }

        // Cross-check: every public state is part of the Catalog
        Assert.Superset(ExpectedCommandStates, publicStates);
    }

    [Fact]
    public void Operation_gate_matrix_command_policies_reference_only_catalogued_permissions()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(OperationGateMatrixPath));
        var root = document.RootElement;
        var permissions = Permissions.All.ToHashSet(StringComparer.Ordinal);

        foreach (var command in root.GetProperty("commandPolicies").EnumerateArray())
        {
            var permission = command.GetProperty("permission");
            if (permission.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            var permissionValue = permission.GetString()
                ?? throw new InvalidDataException("commandPolicies contains a null Permission string.");
            Assert.Contains(permissionValue, permissions);
        }

        // Cross-check: every Active Server policy permission is in the public Permissions.All catalog.
        var serverCatalog = new CommandGatePolicyCatalog();
        foreach (var policy in serverCatalog.All)
        {
            Assert.Contains(policy.RequiredPermission, permissions);
        }
    }

    [Fact]
    public void Operation_gate_matrix_command_types_match_active_server_catalog()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(OperationGateMatrixPath));
        var matrixActive = document.RootElement.GetProperty("commandPolicies")
            .EnumerateArray()
            .Where(item => item.GetProperty("implementation").GetString() == "Active")
            .Select(item => item.GetProperty("commandType").GetString()!)
            .Order(StringComparer.Ordinal)
            .ToArray();

        var serverCatalog = new CommandGatePolicyCatalog();
        var serverActive = serverCatalog.All
            .Select(policy => policy.CommandType)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(matrixActive, serverActive);
    }

    private static CommandGatePolicy BuildHighRiskPolicy() =>
        new(
            CommandType: "Test.HighRisk",
            RequiredPermission: "Test.Control",
            RiskLevel: CommandRiskLevel.High,
            RequiresRecentReauthentication: true,
            RequiresReason: true,
            RequiresExpectedVersion: true,
            RequiresServiceReady: true,
            RequiresOperationalReady: true,
            RequiresGoodFreshDeviceEvidence: true,
            RequiresTargetStateEvidence: true,
            AllowedOperatingModes: new HashSet<string>(["Manual"], StringComparer.Ordinal),
            AllowedRuntimeStates: new HashSet<string>(["Ready"], StringComparer.Ordinal));

    private static void CollectDenyCode(CommandGateDecision decision, HashSet<string> sink)
    {
        if (!decision.Allowed && !string.IsNullOrEmpty(decision.Code))
        {
            sink.Add(decision.Code);
        }
    }
}
