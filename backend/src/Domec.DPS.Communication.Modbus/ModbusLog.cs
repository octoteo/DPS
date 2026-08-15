using Microsoft.Extensions.Logging;

namespace Domec.DPS.Communication.Modbus;

/// <summary>Communication.Modbus 统一日志（LoggerMessage source generator，事件号 3001 起）。</summary>
internal static partial class ModbusLog
{
    [LoggerMessage(3001, LogLevel.Debug, "Modbus 连接已建立 {deviceId} -> {host}:{port}（unitId={unitId}，epoch {epoch}）")]
    public static partial void ConnectionEstablished(
        ILogger logger,
        string deviceId,
        string host,
        int port,
        int unitId,
        long epoch);

    [LoggerMessage(3002, LogLevel.Warning, "Modbus 连接丢失 {deviceId}：{reason}")]
    public static partial void ConnectionLost(
        ILogger logger,
        string deviceId,
        string reason);

    [LoggerMessage(3003, LogLevel.Warning, "Modbus 设备 {deviceId} 事务 {transactionId} 超时（{timeoutMs}ms），事务已放弃，迟到响应按孤儿丢弃")]
    public static partial void TransactionTimedOut(
        ILogger logger,
        string deviceId,
        int transactionId,
        int timeoutMs);

    [LoggerMessage(3004, LogLevel.Warning, "Modbus 设备 {deviceId} 孤儿响应丢弃：事务 {transactionId} 无在途请求")]
    public static partial void OrphanResponseDropped(
        ILogger logger,
        string deviceId,
        int transactionId);

    [LoggerMessage(3005, LogLevel.Warning, "Modbus 设备 {deviceId} 扫描组读取失败：区域 {area} 起始 {startAddress} 数量 {quantity}：{status}")]
    public static partial void ScanGroupFailed(
        ILogger logger,
        string deviceId,
        string area,
        int startAddress,
        int quantity,
        string status);
}
