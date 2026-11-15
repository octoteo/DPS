using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Ledger;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Devices;

/// <summary>
/// 持久化台账来源（文档 #7/#43/#45）：读取 enabled 且已激活（active_revision 非空）的设备，
/// 从不可变 Profile 快照资产（device_config_assets，kind='Profile'，version=active_revision）
/// 反序列化 DeviceLedgerEntry——激活后行内草稿被编辑不影响运行定义；enabled 仍取行内实时值（设备启停）。
/// 三段 Profile 的引用名（"{deviceId}/{kind}@{activeRevision}"）由
/// <see cref="SqlSugarCommunicationProfileSource"/> 从资产表解析。
/// </summary>
internal sealed class SqlSugarDeviceLedgerSource(ISqlSugarClient database) : IDeviceLedgerSource
{
    internal const string BindingAssetSuffix = "binding";
    internal const string ConnectionAssetSuffix = "connection";
    internal const string TimingAssetSuffix = "timing";

    private static readonly JsonSerializerOptions ProfileJsonOptions = CreateProfileJsonOptions();

    public ValueTask<IReadOnlyList<DeviceLedgerEntry>> LoadActiveAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rows = database.Queryable<DeviceLedgerEntity>()
            .Where(row => row.ActiveRevision != null && row.Enabled)
            .OrderBy(row => row.DeviceId, OrderByType.Asc)
            .ToList();
        if (rows.Count == 0)
        {
            return ValueTask.FromResult<IReadOnlyList<DeviceLedgerEntry>>([]);
        }

        var snapshots = database.Queryable<DeviceConfigAssetEntity>()
            .Where(asset => asset.Kind == "Profile")
            .ToList();
        var snapshotByVersion = snapshots.ToDictionary(
            asset => (asset.AssetKey, asset.Version),
            asset => asset,
            StringAndLongComparer.Instance);

        var entries = new List<DeviceLedgerEntry>(rows.Count);
        foreach (var row in rows)
        {
            var key = ($"{row.DeviceId}/profile", (long)row.ActiveRevision!.Value);
            if (!snapshotByVersion.TryGetValue(key, out var snapshot))
            {
                continue;
            }

            var entry = JsonSerializer.Deserialize<DeviceLedgerEntry>(snapshot.ContentJson, ProfileJsonOptions);
            if (entry is not null && row.Enabled)
            {
                entries.Add(entry.Enabled == row.Enabled ? entry : entry with { Enabled = row.Enabled });
            }
        }

        return ValueTask.FromResult<IReadOnlyList<DeviceLedgerEntry>>(entries);
    }

    public ValueTask<IReadOnlyList<DeviceLedgerEntry>> LoadCandidateAsync(
        CandidateActivationIdentity identity,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // 候选运行图由两部分组成：
        // 1. 当前正在被激活/切换的目标候选设备（由本次候选决定）；
        // 2. 其余当前处于启用状态（row.Enabled == true）且已激活（ActiveRevision != null）的设备。
        // 未启用的设备严禁被纳入候选运行图进行沙箱握手探测，以支持单机试车与渐进式硬件调试。
        var rows = database.Queryable<DeviceLedgerEntity>()
            .Where(row => row.DeviceId == identity.DeviceId || (row.ActiveRevision != null && row.Enabled))
            .OrderBy(row => row.DeviceId, OrderByType.Asc)
            .ToList();
        if (rows.Count == 0)
        {
            return ValueTask.FromResult<IReadOnlyList<DeviceLedgerEntry>>([]);
        }

        var snapshots = database.Queryable<DeviceConfigAssetEntity>()
            .Where(asset => asset.Kind == "Profile")
            .ToList();
        var snapshotByVersion = snapshots.ToDictionary(
            asset => (asset.AssetKey, asset.Version),
            asset => asset,
            StringAndLongComparer.Instance);

        var entries = new List<DeviceLedgerEntry>(rows.Count);
        foreach (var row in rows)
        {
            long targetVersion;
            var isCandidate = string.Equals(row.DeviceId, identity.DeviceId, StringComparison.Ordinal);
            if (isCandidate)
            {
                targetVersion = identity.CandidateRevision;
            }
            else if (row.ActiveRevision.HasValue && row.Enabled)
            {
                targetVersion = row.ActiveRevision.Value;
            }
            else
            {
                continue;
            }

            var key = ($"{row.DeviceId}/profile", targetVersion);
            if (!snapshotByVersion.TryGetValue(key, out var snapshot))
            {
                if (isCandidate)
                {
                    throw new InvalidOperationException(
                        $"Candidate profile asset for device '{identity.DeviceId}' version {identity.CandidateRevision} was not found.");
                }
                continue;
            }

            var entry = JsonSerializer.Deserialize<DeviceLedgerEntry>(snapshot.ContentJson, ProfileJsonOptions);
            var effectiveEnabled = isCandidate ? (entry?.Enabled ?? false) : row.Enabled;
            if (entry is not null && effectiveEnabled)
            {
                entries.Add(entry.Enabled == effectiveEnabled ? entry : entry with { Enabled = effectiveEnabled });
            }
        }

        return ValueTask.FromResult<IReadOnlyList<DeviceLedgerEntry>>(entries);
    }

    /// <summary>生成激活快照的引用名（"{deviceId}/{kind}@{revision}"）。</summary>
    internal static string AssetReference(string deviceId, string kindSuffix, long revision) =>
        $"{deviceId}/{kindSuffix}@{revision}";

    private sealed class StringAndLongComparer : IEqualityComparer<(string AssetKey, long Version)>
    {
        public static readonly StringAndLongComparer Instance = new();

        public bool Equals((string AssetKey, long Version) x, (string AssetKey, long Version) y) =>
            string.Equals(x.AssetKey, y.AssetKey, StringComparison.Ordinal) && x.Version == y.Version;

        public int GetHashCode((string AssetKey, long Version) obj) =>
            HashCode.Combine(StringComparer.Ordinal.GetHashCode(obj.AssetKey), obj.Version);
    }

    private static JsonSerializerOptions CreateProfileJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        options.Converters.Add(new LenientStringDictionaryConverter());
        return options;
    }
}

/// <summary>
/// 持久化 Profile 解析（ICommunicationProfileSource）：把台账引用名 "{deviceId}/{kind}@{revision}"
/// 解析为 device_config_assets 中对应的不可变快照并反序列化。
/// </summary>
internal sealed class SqlSugarCommunicationProfileSource(ISqlSugarClient database) : ICommunicationProfileSource
{
    private static readonly JsonSerializerOptions ProfileJsonOptions = CreateProfileJsonOptions();

    public BindingProfile? TryResolveBindingProfile(string profileId) =>
        Resolve<BindingProfile>(profileId, "BindingProfile");

    public ConnectionProfileDescriptor? TryResolveConnectionProfile(string profileId) =>
        Resolve<ConnectionProfileDescriptor>(profileId, "ConnectionProfile");

    public TimingProfile? TryResolveTimingProfile(string profileId) =>
        Resolve<TimingProfile>(profileId, "TimingProfile");

    private T? Resolve<T>(string reference, string kind)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(reference) ||
            !TryParseReference(reference, out var deviceId, out var suffix, out var version))
        {
            return null;
        }

        var assetKey = $"{deviceId}/{suffix}";
        var asset = database.Queryable<DeviceConfigAssetEntity>()
            .Where(row => row.AssetKey == assetKey && row.Kind == kind && row.Version == version)
            .First();
        if (asset is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(asset.ContentJson, ProfileJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryParseReference(string reference, out string deviceId, out string suffix, out long version)
    {
        deviceId = string.Empty;
        suffix = string.Empty;
        version = 0;
        var separator = reference.LastIndexOf('@');
        if (separator <= 0 || separator == reference.Length - 1)
        {
            return false;
        }

        if (!long.TryParse(reference[(separator + 1)..], out version))
        {
            return false;
        }

        var key = reference[..separator];
        var slash = key.LastIndexOf('/');
        if (slash <= 0 || slash == key.Length - 1)
        {
            return false;
        }

        deviceId = key[..slash];
        suffix = key[(slash + 1)..];
        return true;
    }

    private static JsonSerializerOptions CreateProfileJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        options.Converters.Add(new LenientStringDictionaryConverter());
        return options;
    }
}

internal sealed class LenientStringDictionaryConverter : JsonConverter<IReadOnlyDictionary<string, string?>>
{
    public override IReadOnlyDictionary<string, string?> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            return new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        }

        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                break;
            }

            if (reader.TokenType == JsonTokenType.PropertyName)
            {
                var key = reader.GetString()!;
                reader.Read();
                string? value = reader.TokenType switch
                {
                    JsonTokenType.String => reader.GetString(),
                    JsonTokenType.Number => reader.TryGetInt64(out var l) ? l.ToString(System.Globalization.CultureInfo.InvariantCulture) : reader.GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture),
                    JsonTokenType.True => "true",
                    JsonTokenType.False => "false",
                    JsonTokenType.Null => null,
                    _ => reader.GetString()
                };
                result[key] = value;
            }
        }
        return result;
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyDictionary<string, string?> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (k, v) in value)
        {
            writer.WriteString(k, v);
        }
        writer.WriteEndObject();
    }
}
