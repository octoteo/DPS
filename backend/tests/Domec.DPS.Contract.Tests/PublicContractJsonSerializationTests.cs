using System.Text.Json;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Bootstrap;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Common;
using Domec.DPS.Contracts.Runtime;

namespace Domec.DPS.Contract.Tests;

public sealed class PublicContractJsonSerializationTests
{
    private static readonly DateTimeOffset Timestamp =
        new(2026, 8, 11, 1, 2, 3, TimeSpan.Zero);

    private static readonly Guid CommandId =
        new("11111111-2222-3333-4444-555555555555");

    [Fact]
    public void Bootstrap_response_has_stable_web_json_shape()
    {
        var currentUser = new CurrentUserResponse(
            "user-1",
            "operator",
            "Operator One",
            ["Operator"],
            ["Production.Read"],
            RequiresPasswordChange: false,
            SessionLocked: false,
            SessionExpiresAt: Timestamp.AddHours(8),
            RecentReauthenticationUntil: null);
        var response = new BootstrapResponse(
            "3.0.0-candidate",
            "2.1.0-candidate",
            "release-20260811.1",
            "release-20260811.1",
            new SchemaVersionsResponse("dps-1", "identity-1"),
            "epoch-1",
            "Initializing",
            true,
            false,
            ["PLC contract unavailable"],
            currentUser,
            Timestamp);

        var json = ContractJson.Serialize(response);

        Assert.Equal(
            "{\"apiContractVersion\":\"3.0.0-candidate\",\"realtimeContractVersion\":\"2.1.0-candidate\",\"serverReleaseId\":\"release-20260811.1\",\"hmiReleaseId\":\"release-20260811.1\",\"schemaVersions\":{\"dps\":\"dps-1\",\"identity\":\"identity-1\"},\"serverEpoch\":\"epoch-1\",\"runtimeState\":\"Initializing\",\"serviceReady\":true,\"operationalReady\":false,\"operationalDisabledReasons\":[\"PLC contract unavailable\"],\"currentUser\":{\"userId\":\"user-1\",\"userName\":\"operator\",\"displayName\":\"Operator One\",\"roles\":[\"Operator\"],\"permissions\":[\"Production.Read\"],\"requiresPasswordChange\":false,\"sessionLocked\":false,\"sessionExpiresAt\":\"2026-08-11T09:02:03+00:00\",\"recentReauthenticationUntil\":null},\"serverTime\":\"2026-08-11T01:02:03+00:00\",\"reauthenticationEnabled\":true}",
            json);
    }

    [Fact]
    public void Command_request_and_receipt_have_stable_web_json_shapes()
    {
        JsonElement payload = JsonSerializer.SerializeToElement(
            new { action = "start", target = "ROBOT-01" },
            ContractJson.Options);
        var request = new CommandRequest(
            CommandId,
            ExpectedVersion: 7,
            Reason: "operator check",
            Timestamp,
            payload);
        var receipt = new CommandAcceptedResponse(
            CommandId,
            "corr-1",
            CommandState.Accepted,
            Timestamp,
            Version: 8,
            Duplicate: false);

        Assert.Equal(
            "{\"commandId\":\"11111111-2222-3333-4444-555555555555\",\"expectedVersion\":7,\"reason\":\"operator check\",\"clientTimestamp\":\"2026-08-11T01:02:03+00:00\",\"payload\":{\"action\":\"start\",\"target\":\"ROBOT-01\"}}",
            ContractJson.Serialize(request));
        Assert.Equal(
            "{\"commandId\":\"11111111-2222-3333-4444-555555555555\",\"correlationId\":\"corr-1\",\"currentState\":\"Accepted\",\"acceptedAt\":\"2026-08-11T01:02:03+00:00\",\"version\":8,\"duplicate\":false}",
            ContractJson.Serialize(receipt));
    }

    [Fact]
    public void Problem_details_has_stable_web_json_shape()
    {
        var problem = new ApiProblemDetails(
            "https://dps.local/problems/version-conflict",
            "Version conflict",
            409,
            "VersionConflict",
            "The resource changed.",
            "corr-2",
            new Dictionary<string, string[]> { ["expectedVersion"] = ["Expected 7, actual 8."] },
            "Refresh the current state.",
            "Reload and retry with a new commandId.");

        Assert.Equal(
            "{\"type\":\"https://dps.local/problems/version-conflict\",\"title\":\"Version conflict\",\"status\":409,\"code\":\"VersionConflict\",\"detail\":\"The resource changed.\",\"correlationId\":\"corr-2\",\"fieldErrors\":{\"expectedVersion\":[\"Expected 7, actual 8.\"]},\"disabledReason\":\"Refresh the current state.\",\"recoveryHint\":\"Reload and retry with a new commandId.\"}",
            ContractJson.Serialize(problem));
    }

    [Fact]
    public void Realtime_envelope_has_stable_web_json_shape_and_string_enums()
    {
        var change = new CommandStateChanged(
            CommandId,
            "Device.Reset",
            CommandState.Executing,
            Version: 3,
            "corr-3",
            FailureCode: null,
            FailureDetail: null);
        var envelope = new RealtimeEnvelope<CommandStateChanged>(
            "epoch-1",
            SnapshotVersion: 42,
            StreamSeq: 801,
            Timestamp,
            "CommandStateChanged",
            change);

        Assert.Equal(
            "{\"serverEpoch\":\"epoch-1\",\"snapshotVersion\":42,\"streamSeq\":801,\"occurredAt\":\"2026-08-11T01:02:03+00:00\",\"type\":\"CommandStateChanged\",\"data\":{\"commandId\":\"11111111-2222-3333-4444-555555555555\",\"commandType\":\"Device.Reset\",\"state\":\"Executing\",\"version\":3,\"correlationId\":\"corr-3\",\"failureCode\":null,\"failureDetail\":null}}",
            ContractJson.Serialize(envelope));
    }

    [Fact]
    public void Runtime_snapshot_has_stable_web_json_shape()
    {
        var device = new DeviceHealthResponse(
            "PLC-01",
            "Ready",
            DataQuality.Good,
            FreshnessState.Fresh,
            Timestamp.AddMilliseconds(-50),
            Timestamp,
            ConnectionEpoch: 4,
            Version: 12,
            DisabledReason: null);
        var snapshot = new RuntimeSnapshotResponse(
            "epoch-1",
            SnapshotVersion: 42,
            LastStreamSeq: 800,
            Timestamp,
            OperatingMode.Automatic,
            RuntimeState.Ready,
            true,
            true,
            [],
            [device],
            ActiveCommandCount: 0,
            ActiveCommandsTruncated: false,
            [],
            []);

        Assert.Equal(
            "{\"serverEpoch\":\"epoch-1\",\"snapshotVersion\":42,\"lastStreamSeq\":800,\"generatedAt\":\"2026-08-11T01:02:03+00:00\",\"operatingMode\":\"Automatic\",\"runtimeState\":\"Ready\",\"serviceReady\":true,\"operationalReady\":true,\"operationalDisabledReasons\":[],\"devices\":[{\"deviceId\":\"PLC-01\",\"runtimeState\":\"Ready\",\"quality\":\"Good\",\"freshness\":\"Fresh\",\"sourceTimestamp\":\"2026-08-11T01:02:02.95+00:00\",\"receivedAt\":\"2026-08-11T01:02:03+00:00\",\"connectionEpoch\":4,\"version\":12,\"disabledReason\":null}],\"activeCommandCount\":0,\"activeCommandsTruncated\":false,\"activeCommands\":[],\"activeAlarms\":[]}",
            ContractJson.Serialize(snapshot));
    }
}
