using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Projection;

/// <summary>
/// 运行期操作模式协调器契约 (P2-3)。
/// 负责管理上位机运行期手自动模式（OperatingMode）的线程安全流转与合法性校验。
/// </summary>
public interface IRuntimeOperatingModeCoordinator
{
    /// <summary>获取当前生效的操作模式（Manual / Automatic / Unknown）。</summary>
    string GetCurrentMode();

    /// <summary>
    /// 尝试受控变更操作模式。
    /// </summary>
    /// <param name="mode">目标操作模式名称。</param>
    /// <param name="errorMessage">校验失败时的错误说明。</param>
    /// <returns>变更是否成功。</returns>
    bool TrySetMode(string mode, out string? errorMessage);
}

/// <summary>
/// 运行期操作模式协调器默认实现 (P2-3)。
/// 遵循 Canonical 架构规范：启动时继承静态配置，运行期支持受控无锁原子流转。
/// </summary>
public sealed class RuntimeOperatingModeCoordinator : IRuntimeOperatingModeCoordinator
{
    private string _currentMode;

    public RuntimeOperatingModeCoordinator(IOptions<RuntimeProjectionOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _currentMode = options.Value.OperatingMode ?? "Unknown";
    }

    public string GetCurrentMode() => Volatile.Read(ref _currentMode);

    public bool TrySetMode(string mode, out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(mode))
        {
            errorMessage = "操作模式不能为空。";
            return false;
        }

        var trimmed = mode.Trim();
        if (!RuntimeProjectionOptions.ValidOperatingModes.Contains(trimmed))
        {
            errorMessage = $"非法操作模式 '{mode}'。仅支持合法模式: {string.Join(", ", RuntimeProjectionOptions.ValidOperatingModes.Order(StringComparer.Ordinal))}。";
            return false;
        }

        Interlocked.Exchange(ref _currentMode, trimmed);
        errorMessage = null;
        return true;
    }
}
