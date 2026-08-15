using System.Text.Json;

namespace Domec.DPS.Application.Devices;

/// <summary>
/// Device.LedgerSave 命令 Intent：三段 Profile 以原始 JSON 透传（激活时拼接计算 ConfigurationSha256，
/// 文档 #44/#45）。Criticality 为 Normal|Critical（对齐 DeviceCriticality 基线）。
/// </summary>
public sealed record DeviceLedgerSaveIntent(
    string DeviceId,
    string Name,
    string DeviceType,
    string DeviceProfile,
    string Protocol,
    JsonElement ConnectionProfile,
    JsonElement BindingProfile,
    JsonElement? TimingProfile,
    bool Enabled,
    string Criticality);

/// <summary>Device.LedgerActivate 命令 Intent：按 DeviceId 激活当前草稿（Revision N+1）。</summary>
public sealed record DeviceLedgerActivateIntent(string DeviceId);
