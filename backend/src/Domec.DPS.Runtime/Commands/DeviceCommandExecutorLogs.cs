using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// 设备命令执行器强类型高性能日志定义 (源生成器)。
/// </summary>
internal static partial class DeviceCommandExecutorLogs
{
    [LoggerMessage(1070, LogLevel.Warning, "[JogController] 写入点动加速度参数警告: {Status}, {ProtocolStatus}")]
    public static partial void LogJogAccelWarning(ILogger logger, string status, string? protocolStatus);

    [LoggerMessage(1071, LogLevel.Warning, "[JogController] 写入点动减速度参数警告: {Status}, {ProtocolStatus}")]
    public static partial void LogJogDecelWarning(ILogger logger, string status, string? protocolStatus);

    [LoggerMessage(1072, LogLevel.Information, "[JogController] 机械手 {RobotId} 轴 {Axis} 点动动力学配置完成: 设定比率={Percent}%, 下发速度={Speed}{Unit}, 加速度={Acc}, 减速度={Dec}, 限制状态={Clamped}({Reason})")]
    public static partial void LogJogKinematicConfigured(ILogger logger, string robotId, string axis, decimal percent, double speed, string unit, double acc, double dec, bool clamped, string reason);
}
