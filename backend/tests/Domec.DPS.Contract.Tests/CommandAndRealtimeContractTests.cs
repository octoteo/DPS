using System.Reflection;
using System.Text.Json;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Runtime;

namespace Domec.DPS.Contract.Tests;

public sealed class CommandAndRealtimeContractTests
{
    [Fact]
    public void Public_command_state_values_are_exact_and_transport_states_are_not_exposed()
    {
        string[] expected =
        [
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
        ];

        Assert.Equal(expected, Enum.GetNames<CommandState>());
        Assert.DoesNotContain("Sending", Enum.GetNames<CommandState>());
        Assert.DoesNotContain("ProtocolSucceeded", Enum.GetNames<CommandState>());
    }

    [Fact]
    public void Command_contract_fields_and_types_are_exact()
    {
        AssertProperties<CommandRequest>(
            ("CommandId", typeof(Guid)),
            ("ExpectedVersion", typeof(long?)),
            ("Reason", typeof(string)),
            ("ClientTimestamp", typeof(DateTimeOffset)),
            ("Payload", typeof(JsonElement)));
        AssertProperties<CommandAcceptedResponse>(
            ("CommandId", typeof(Guid)),
            ("CorrelationId", typeof(string)),
            ("CurrentState", typeof(CommandState)),
            ("AcceptedAt", typeof(DateTimeOffset)),
            ("Version", typeof(long)),
            ("Duplicate", typeof(bool)));
        AssertProperties<CommandStatusResponse>(
            ("CommandId", typeof(Guid)),
            ("CommandType", typeof(string)),
            ("State", typeof(CommandState)),
            ("Version", typeof(long)),
            ("CreatedAt", typeof(DateTimeOffset)),
            ("UpdatedAt", typeof(DateTimeOffset)),
            ("CorrelationId", typeof(string)),
            ("FailureCode", typeof(string)),
            ("FailureDetail", typeof(string)));
        AssertProperties<CommandStateChanged>(
            ("CommandId", typeof(Guid)),
            ("CommandType", typeof(string)),
            ("State", typeof(CommandState)),
            ("Version", typeof(long)),
            ("CorrelationId", typeof(string)),
            ("FailureCode", typeof(string)),
            ("FailureDetail", typeof(string)));
    }

    [Fact]
    public void Realtime_envelope_fields_and_types_are_exact()
    {
        AssertProperties<RealtimeEnvelope<string>>(
            ("ServerEpoch", typeof(string)),
            ("SnapshotVersion", typeof(long)),
            ("StreamSeq", typeof(long)),
            ("OccurredAt", typeof(DateTimeOffset)),
            ("Type", typeof(string)),
            ("Data", typeof(string)));
    }

    [Fact]
    public void Realtime_quality_and_freshness_values_are_exact()
    {
        Assert.Equal(
            ["Unknown", "Good", "Uncertain", "Bad", "Stale"],
            Enum.GetNames<DataQuality>());
        Assert.Equal(
            ["Unknown", "Fresh", "Aging", "Stale"],
            Enum.GetNames<FreshnessState>());
    }

    [Fact]
    public void Operating_mode_contains_only_mode_values()
    {
        Assert.Equal(
            ["Unknown", "Manual", "Automatic"],
            Enum.GetNames<OperatingMode>());
    }

    [Fact]
    public void Runtime_state_values_are_exact()
    {
        Assert.Equal(
            ["Unknown", "Initializing", "Ready", "Paused", "Recovery", "Faulted", "Maintenance", "Stopping"],
            Enum.GetNames<RuntimeState>());
    }

    [Fact]
    public void Runtime_snapshot_exposes_runtime_state_separately_from_operating_mode()
    {
        PropertyInfo? runtimeState = typeof(RuntimeSnapshotResponse)
            .GetProperty("RuntimeState", BindingFlags.Public | BindingFlags.Instance);

        Assert.NotNull(runtimeState);
        Assert.Equal(typeof(RuntimeState), runtimeState.PropertyType);
    }

    [Fact]
    public void Runtime_snapshot_fields_and_types_are_exact()
    {
        AssertProperties<RuntimeSnapshotResponse>(
            ("ServerEpoch", typeof(string)),
            ("SnapshotVersion", typeof(long)),
            ("LastStreamSeq", typeof(long)),
            ("GeneratedAt", typeof(DateTimeOffset)),
            ("OperatingMode", typeof(OperatingMode)),
            ("RuntimeState", typeof(RuntimeState)),
            ("ServiceReady", typeof(bool)),
            ("OperationalReady", typeof(bool)),
            ("OperationalDisabledReasons", typeof(IReadOnlyList<string>)),
            ("Devices", typeof(IReadOnlyList<DeviceHealthResponse>)),
            ("ActiveCommandCount", typeof(int)),
            ("ActiveCommandsTruncated", typeof(bool)),
            ("ActiveCommands", typeof(IReadOnlyList<CommandProjectionResponse>)),
            ("ActiveAlarms", typeof(IReadOnlyList<AlarmProjectionResponse>)));
    }

    private static void AssertProperties<T>(params (string Name, Type Type)[] expected)
    {
        Dictionary<string, Type> actual = typeof(T)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .ToDictionary(property => property.Name, property => property.PropertyType, StringComparer.Ordinal);

        Assert.Equal(expected.Length, actual.Count);
        foreach ((string name, Type type) in expected)
        {
            Assert.True(actual.TryGetValue(name, out Type? actualType), $"Missing public field '{name}' on {typeof(T).Name}.");
            Assert.Equal(type, actualType);
        }
    }
}
