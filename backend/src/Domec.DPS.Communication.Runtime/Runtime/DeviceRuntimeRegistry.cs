using System.Collections.Frozen;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Communication.Runtime.Graph;
using Domec.DPS.Communication.Runtime.Health;

namespace Domec.DPS.Communication.Runtime.Runtime;

/// <summary>
/// Runtime Registry 只持有一个 volatile State 引用。Graph、Catalog、DeviceRuntime 与
/// ConnectionRuntime 映射在一次写入中共同切换，禁止读者看到混合 Revision。
/// </summary>
internal sealed class DeviceRuntimeRegistry
{
    private RegistryState? _state;

    public DeviceCatalog? CurrentCatalog => Volatile.Read(ref _state)?.Catalog;

    public ActiveRuntimeGraphSnapshot? ActiveGraph => Volatile.Read(ref _state)?.Graph;

    public RuntimeRegistryActivation? CaptureActivation()
    {
        var state = Volatile.Read(ref _state);
        return state is null
            ? null
            : new RuntimeRegistryActivation(
                state.Graph,
                state.Catalog,
                state.ActivationOrder.Select(runtime => runtime.DeviceId).ToArray(),
                state.Connections.Keys.ToArray());
    }

    public void Activate(
        ActiveRuntimeGraphSnapshot graph,
        DeviceCatalog catalog,
        IReadOnlyList<DeviceRuntime> runtimesInActivationOrder,
        IReadOnlyDictionary<string, ConnectionRuntime> connections)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(runtimesInActivationOrder);
        ArgumentNullException.ThrowIfNull(connections);

        if (graph.Revision != catalog.Revision ||
            graph.Devices.Count != runtimesInActivationOrder.Count ||
            graph.Connections.Count != connections.Count ||
            runtimesInActivationOrder.Any(runtime => !graph.Devices.ContainsKey(runtime.DeviceId)) ||
            connections.Any(pair =>
                !graph.Connections.TryGetValue(pair.Key, out var graphConnection) ||
                !string.Equals(graphConnection.ProtocolId, pair.Value.ProtocolId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Active Runtime Graph, Catalog and Runtime revisions do not align.");
        }

        var state = new RegistryState(
            graph,
            catalog,
            runtimesInActivationOrder.ToArray(),
            runtimesInActivationOrder.ToFrozenDictionary(runtime => runtime.DeviceId),
            connections.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase));
        Volatile.Write(ref _state, state);
    }

    public DeviceRuntime[] ActivationOrder => Volatile.Read(ref _state)?.ActivationOrder.ToArray() ?? [];

    public bool TryGet(DeviceId device, out DeviceRuntime runtime)
    {
        var state = Volatile.Read(ref _state);
        if (state is not null && state.Runtimes.TryGetValue(device, out runtime!))
        {
            return true;
        }

        runtime = null!;
        return false;
    }

    public DeviceRuntimeHealthSnapshot CaptureHealthSnapshot(TimeProvider timeProvider)
    {
        var state = Volatile.Read(ref _state);
        return new DeviceRuntimeHealthSnapshot(
            timeProvider.GetUtcNow(),
            state?.ActivationOrder.Select(runtime => runtime.CaptureHealth()).ToArray() ?? []);
    }

    private sealed record RegistryState(
        ActiveRuntimeGraphSnapshot Graph,
        DeviceCatalog Catalog,
        DeviceRuntime[] ActivationOrder,
        FrozenDictionary<DeviceId, DeviceRuntime> Runtimes,
        FrozenDictionary<string, ConnectionRuntime> Connections);
}

internal sealed record RuntimeRegistryActivation(
    ActiveRuntimeGraphSnapshot Graph,
    DeviceCatalog Catalog,
    IReadOnlyList<DeviceId> DeviceIds,
    IReadOnlyList<string> ConnectionIds);
