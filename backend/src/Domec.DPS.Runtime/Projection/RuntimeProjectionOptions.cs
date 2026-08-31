using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Projection;

/// <summary>
/// Runtime 投影的可配置基线（OperatingMode/RuntimeState/OperationalReady）。
/// 默认值保持 fail-closed（Unknown/Maintenance/false），与 TBC 未关闭的
/// 现场状态一致；只有部署侧通过显式配置（如本地产线仿真）才能放宽。
/// 正式的运行模式切换将随 Production.ChangeMode 命令化（R14）落地。
/// </summary>
public sealed class RuntimeProjectionOptions
{
    public const string SectionName = "Runtime:Projection";

    /// <summary>合法 OperatingMode 名称（与 Contracts.Runtime.OperatingMode 一致的静态镜像）。</summary>
    public static readonly IReadOnlySet<string> ValidOperatingModes =
        new HashSet<string>(["Unknown", "Manual", "Automatic"], StringComparer.Ordinal);

    /// <summary>合法 RuntimeState 名称（与 Contracts.Runtime.RuntimeState 一致的静态镜像）。</summary>
    public static readonly IReadOnlySet<string> ValidRuntimeStates =
        new HashSet<string>(
            ["Unknown", "Initializing", "Ready", "Paused", "Recovery", "Faulted", "Maintenance", "Stopping"],
            StringComparer.Ordinal);

    public string OperatingMode { get; set; } = "Unknown";

    public string RuntimeState { get; set; } = "Maintenance";

    public bool OperationalReady { get; set; }

    public IReadOnlyList<string>? OperationalDisabledReasons { get; set; }
}

internal sealed class RuntimeProjectionOptionsValidator : IValidateOptions<RuntimeProjectionOptions>
{
    public ValidateOptionsResult Validate(string? name, RuntimeProjectionOptions options)
    {
        var failures = new List<string>();
        if (!RuntimeProjectionOptions.ValidOperatingModes.Contains(options.OperatingMode))
        {
            failures.Add(
                $"Runtime:Projection:OperatingMode '{options.OperatingMode}' is not a valid OperatingMode name. " +
                $"Allowed: {string.Join(", ", RuntimeProjectionOptions.ValidOperatingModes.Order(StringComparer.Ordinal))}.");
        }
        if (!RuntimeProjectionOptions.ValidRuntimeStates.Contains(options.RuntimeState))
        {
            failures.Add(
                $"Runtime:Projection:RuntimeState '{options.RuntimeState}' is not a valid RuntimeState name. " +
                $"Allowed: {string.Join(", ", RuntimeProjectionOptions.ValidRuntimeStates.Order(StringComparer.Ordinal))}.");
        }
        if (options.OperationalReady && options.OperationalDisabledReasons is { Count: > 0 })
        {
            failures.Add(
                "Runtime:Projection:OperationalReady cannot be true while OperationalDisabledReasons are configured.");
        }
        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }
}
