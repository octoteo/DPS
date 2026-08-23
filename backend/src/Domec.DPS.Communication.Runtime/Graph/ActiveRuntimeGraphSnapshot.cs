using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Integration;

namespace Domec.DPS.Communication.Runtime.Graph;

/// <summary>原子运行图中的 Logical Device 定义。</summary>
public sealed record RuntimeGraphDevice(
    DeviceId DeviceId,
    string ConnectionId,
    string ProtocolId,
    int Revision);

/// <summary>原子运行图中的物理连接定义及其共享 Logical Device。</summary>
public sealed record RuntimeGraphConnection(
    string ConnectionId,
    string ProtocolId,
    IReadOnlyList<DeviceId> LogicalDevices);

/// <summary>
/// 一次激活的不可变 Runtime Graph。Device、Connection、Contract 与 Error Mapping
/// Revision 由同一个对象发布，读者不会观察到混合 Revision。
/// </summary>
public sealed class ActiveRuntimeGraphSnapshot
{
    private ActiveRuntimeGraphSnapshot(
        Guid snapshotId,
        int revision,
        string contractVersion,
        string contentHash,
        DateTimeOffset activatedAt,
        FrozenDictionary<DeviceId, RuntimeGraphDevice> devices,
        FrozenDictionary<string, RuntimeGraphConnection> connections,
        string errorMappingVersion)
    {
        SnapshotId = snapshotId;
        Revision = revision;
        ContractVersion = contractVersion;
        ContentHash = contentHash;
        ActivatedAt = activatedAt;
        Devices = devices;
        Connections = connections;
        ErrorMappingVersion = errorMappingVersion;
    }

    public Guid SnapshotId { get; }

    public int Revision { get; }

    public string ContractVersion { get; }

    public string ContentHash { get; }

    public DateTimeOffset ActivatedAt { get; }

    public IReadOnlyDictionary<DeviceId, RuntimeGraphDevice> Devices { get; }

    public IReadOnlyDictionary<string, RuntimeGraphConnection> Connections { get; }

    public string ErrorMappingVersion { get; }

    public static ActiveRuntimeGraphSnapshot Create(
        int revision,
        string contractVersion,
        IEnumerable<RuntimeGraphDevice> devices,
        PlcErrorMappingCatalog mappingCatalog,
        DateTimeOffset activatedAt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(revision);

        if (string.IsNullOrWhiteSpace(contractVersion))
        {
            throw new ArgumentException("Contract version is required.", nameof(contractVersion));
        }

        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(mappingCatalog);

        var orderedDevices = devices
            .OrderBy(device => device.DeviceId.Value, StringComparer.Ordinal)
            .ToArray();
        if (orderedDevices.Any(device =>
                string.IsNullOrWhiteSpace(device.ConnectionId) ||
                string.IsNullOrWhiteSpace(device.ProtocolId)))
        {
            throw new InvalidOperationException("Runtime Graph device requires ConnectionId and ProtocolId.");
        }

        if (orderedDevices.Any(device => device.Revision != revision))
        {
            throw new InvalidOperationException("Runtime Graph contains a mixed device revision.");
        }

        var deviceMap = orderedDevices.ToFrozenDictionary(device => device.DeviceId);
        var connectionMap = orderedDevices
            .GroupBy(device => device.ConnectionId, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var protocols = group.Select(device => device.ProtocolId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (protocols.Length != 1)
                {
                    throw new InvalidOperationException(
                        $"ConnectionRuntime {group.Key} contains incompatible protocols: {string.Join(", ", protocols)}");
                }

                return new RuntimeGraphConnection(
                    group.Key,
                    protocols[0],
                    group.Select(device => device.DeviceId).OrderBy(id => id.Value, StringComparer.Ordinal).ToArray());
            })
            .ToFrozenDictionary(connection => connection.ConnectionId, StringComparer.OrdinalIgnoreCase);

        var canonical = new StringBuilder()
            .Append(revision).Append('|')
            .Append(contractVersion).Append('|')
            .Append(mappingCatalog.Version);
        foreach (var device in orderedDevices)
        {
            canonical.Append('|').Append(device.DeviceId.Value)
                .Append(':').Append(device.ConnectionId)
                .Append(':').Append(device.ProtocolId)
                .Append(':').Append(device.Revision);
        }

        var contentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()))).ToLowerInvariant();
        return new ActiveRuntimeGraphSnapshot(
            Guid.NewGuid(),
            revision,
            contractVersion,
            contentHash,
            activatedAt,
            deviceMap,
            connectionMap,
            mappingCatalog.Version);
    }
}
