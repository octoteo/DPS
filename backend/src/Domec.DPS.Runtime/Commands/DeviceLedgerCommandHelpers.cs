using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Catalog;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Runtime.Commands;

/// <summary>台账命令共享工具：payload 解析、Profile JSON 反序列化、SHA256 与激活资产构造。</summary>
internal static class DeviceLedgerCommandHelpers
{
    public static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    /// <summary>反序列化并校验三段 Profile JSON；返回 (binding, connection, timing|null, 各段原始文本)。</summary>
    public static (BindingProfile Binding, ConnectionProfileDescriptor Connection, TimingProfile? Timing, string BindingJson, string ConnectionJson, string? TimingJson)
        ParseProfiles(DeviceLedgerSaveIntent payload)
    {
        BindingProfile? binding;
        ConnectionProfileDescriptor? connection;
        try
        {
            binding = payload.BindingProfile.Deserialize<BindingProfile>(JsonOptions);
            connection = payload.ConnectionProfile.Deserialize<ConnectionProfileDescriptor>(JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new DomainRuleException("InvalidDeviceProfilePayload", exception.Message);
        }

        if (binding is null || string.IsNullOrWhiteSpace(binding.ProfileId))
            throw new DomainRuleException("InvalidBindingProfile", "bindingProfile must contain a profileId.");
        if (!string.IsNullOrWhiteSpace(payload.Protocol) &&
            !string.Equals(binding.Protocol, payload.Protocol, StringComparison.Ordinal))
            throw new DomainRuleException("BindingProtocolMismatch",
                $"bindingProfile protocol '{binding.Protocol}' does not match ledger protocol '{payload.Protocol}'.");
        if (connection is null || string.IsNullOrWhiteSpace(connection.Host))
            throw new DomainRuleException("InvalidConnectionProfile", "connectionProfile must contain a host.");

        TimingProfile? timing = null;
        string? timingJson = null;
        if (payload.TimingProfile is { ValueKind: JsonValueKind.Object } timingElement)
        {
            try
            {
                timing = timingElement.Deserialize<TimingProfile>(JsonOptions);
            }
            catch (JsonException exception)
            {
                throw new DomainRuleException("InvalidDeviceProfilePayload", exception.Message);
            }

            timingJson = timingElement.GetRawText();
        }

        return (binding, connection, timing, payload.BindingProfile.GetRawText(), payload.ConnectionProfile.GetRawText(), timingJson);
    }

    /// <summary>
    /// 校验生效连接地址（文档 spec §2.1）：
    /// - Host 必须非空且 Port 在 1..65535；
    /// - 若 requireSiteConfirmed 为 true（草稿启用态或激活时），Host 不得包含 TODO_SITE_CONFIRMATION；
    /// - 若协议为 OpcUa 且包含 extraOptions.endpointUrl：
    ///   校验其为合法 opc.tcp:// URI，且主机与端口与 Host/Port 必须强一致；
    ///   若不一致且含占位符抛 DeviceEndpointNotConfigured，若数值冲突抛 ConnectionEndpointMismatch。
    /// </summary>
    public static void ValidateEffectiveEndpoint(
        string protocol,
        ConnectionProfileDescriptor connection,
        bool requireSiteConfirmed)
    {
        if (string.IsNullOrWhiteSpace(connection.Host))
        {
            throw new DomainRuleException("InvalidConnectionProfile", "Connection profile must contain a valid Host.");
        }

        if (connection.Port is < 1 or > 65535)
        {
            throw new DomainRuleException("InvalidConnectionProfile", "Connection profile Port must be between 1 and 65535.");
        }

        if (requireSiteConfirmed && connection.Host.Contains("TODO_SITE_CONFIRMATION", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainRuleException("DeviceEndpointNotConfigured",
                $"Device host '{connection.Host}' contains placeholder 'TODO_SITE_CONFIRMATION'. Real address is required for enabled devices or activation.");
        }

        if (string.Equals(protocol, "OpcUa", StringComparison.OrdinalIgnoreCase) &&
            connection.ExtraOptions is not null &&
            connection.ExtraOptions.TryGetValue("endpointUrl", out var endpointUrlObj) &&
            endpointUrlObj is not null)
        {
            var endpointUrl = endpointUrlObj.ToString();
            if (!string.IsNullOrWhiteSpace(endpointUrl))
            {
                if (!Uri.TryCreate(endpointUrl, UriKind.Absolute, out var uri) ||
                    !string.Equals(uri.Scheme, "opc.tcp", StringComparison.OrdinalIgnoreCase))
                {
                    throw new DomainRuleException("InvalidConnectionProfile",
                        $"OPC UA endpointUrl '{endpointUrl}' is not a valid opc.tcp:// URI.");
                }

                if (requireSiteConfirmed && endpointUrl.Contains("TODO_SITE_CONFIRMATION", StringComparison.OrdinalIgnoreCase))
                {
                    throw new DomainRuleException("DeviceEndpointNotConfigured",
                        $"OPC UA endpointUrl '{endpointUrl}' contains placeholder 'TODO_SITE_CONFIRMATION'.");
                }

                var uriPort = uri.Port == -1 ? 4840 : uri.Port;
                if (!string.Equals(uri.Host, connection.Host, StringComparison.OrdinalIgnoreCase) || uriPort != connection.Port)
                {
                    throw new DomainRuleException("ConnectionEndpointMismatch",
                        $"OPC UA endpointUrl host/port ({uri.Host}:{uriPort}) does not match ConnectionProfile Host/Port ({connection.Host}:{connection.Port}).");
                }
            }
        }
    }

    private static readonly HashSet<string> PlaintextSecretKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "pwd", "secret", "token", "accesstoken", "refreshtoken", "privatekey"
    };

    /// <summary>
    /// 校验连接配置中严禁存储明文敏感凭据（docs/architecture/device-communication.md §304 / 文档 #46）：
    /// 凭据仅允许通过 passwordSecretRef 等受保护的秘密引用配置，严禁明文密码落地持久化。
    /// </summary>
    public static void ValidateConnectionSecrets(ConnectionProfileDescriptor connection)
    {
        if (connection.ExtraOptions is null)
        {
            return;
        }

        foreach (var key in connection.ExtraOptions.Keys)
        {
            if (PlaintextSecretKeys.Contains(key))
            {
                throw new DomainRuleException(
                    "DevicePlaintextSecretNotAllowed",
                    $"设备台账连接配置中严禁存储明文敏感凭据（检测到敏感键 '{key}'），必须通过 passwordSecretRef 配置受保护的秘密引用。");
            }
        }
    }
    /// <summary>
    /// Modbus 生产激活阻断门禁（spec §2.1）：
    /// 本阶段物理设备 ModbusTcp 在生产环境下统一阻断，错误码 SitePointTableNotConfirmed。
    /// </summary>
    public static void ValidateProductionModbusActivation(string protocol)
    {
        if (string.Equals(protocol, "ModbusTcp", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainRuleException("SitePointTableNotConfirmed",
                "Modbus TCP devices cannot be activated in production without confirmed point table evidence (BLOCKED_TBC).");
        }
    }

    /// <summary>计算配置指纹（文档 #44/#45）：对 DeviceProfile/Protocol/Binding/Connection/Timing JSON 拼接取 SHA256。</summary>
    public static string ComputeConfigurationSha256(
        string deviceProfile,
        string protocol,
        string bindingJson,
        string connectionJson,
        string? timingJson)
    {
        var separator = "\u0000";
        var content = string.Join(separator,
            deviceProfile, protocol, bindingJson, connectionJson, timingJson ?? string.Empty);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    }

    /// <summary>构造激活快照资产集（Profile 完整运行定义 + 三段 Profile，写入 device_config_assets）。</summary>
    public static List<DeviceConfigAsset> BuildActivationAssets(
        DeviceLedgerDraft draft,
        long activationRevision,
        string configurationSha256,
        string bindingJson,
        string connectionJson,
        string? timingJson)
    {
        var assets = new List<DeviceConfigAsset>
        {
            new(
                $"{draft.DeviceId}/profile",
                "Profile",
                activationRevision,
                JsonSerializer.Serialize(new DeviceLedgerEntry(
                    new DeviceId(draft.DeviceId),
                    draft.Name,
                    draft.DeviceType,
                    draft.DeviceProfile,
                    draft.Protocol,
                    $"{draft.DeviceId}/connection@{activationRevision}",
                    $"{draft.DeviceId}/binding@{activationRevision}",
                    draft.Enabled,
                    ParseCriticality(draft.Criticality),
                    timingJson is null ? string.Empty : $"{draft.DeviceId}/timing@{activationRevision}",
                    (int)activationRevision),
                    JsonOptions),
                configurationSha256),
            new($"{draft.DeviceId}/binding", "BindingProfile", activationRevision, bindingJson, Sha256Of(bindingJson)),
            new($"{draft.DeviceId}/connection", "ConnectionProfile", activationRevision, connectionJson, Sha256Of(connectionJson)),
        };
        if (timingJson is not null)
        {
            assets.Add(new DeviceConfigAsset(
                $"{draft.DeviceId}/timing", "TimingProfile", activationRevision, timingJson, Sha256Of(timingJson)));
        }

        return assets;
    }

    /// <summary>用当前草稿构造干跑编译用的台账条目（revision = 激活后的 Revision N+1，文档 #44）。</summary>
    public static DeviceLedgerEntry BuildValidationEntry(DeviceLedgerDraft draft, BindingProfile binding)
    {
        var nextRevision = draft.Revision + 1;
        return new DeviceLedgerEntry(
            new DeviceId(draft.DeviceId),
            draft.Name,
            draft.DeviceType,
            draft.DeviceProfile,
            draft.Protocol,
            $"{draft.DeviceId}/connection@{nextRevision}",
            binding.ProfileId,
            draft.Enabled,
            ParseCriticality(draft.Criticality),
            string.Empty,
            nextRevision);
    }

    /// <summary>干跑编译验证（激活前置校验，文档 #44）；失败抛 DomainRuleException。</summary>
    public static void ValidateCompilation(DeviceCatalog catalog, DeviceLedgerEntry entry, BindingProfile binding)
    {
        var errors = catalog.ValidateEntry(entry, binding);
        if (errors.Count > 0)
        {
            throw new DomainRuleException("DeviceBindingCompilationFailed",
                $"Device '{entry.DeviceId.Value}' binding compilation failed: {string.Join("; ", errors)}");
        }
    }

    public static DeviceCriticality ParseCriticality(string criticality) =>
        string.Equals(criticality, "Critical", StringComparison.Ordinal)
            ? DeviceCriticality.Critical
            : DeviceCriticality.Normal;

    private static string Sha256Of(string content) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
