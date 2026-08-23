using Domec.DPS.Communication.Abstractions.Devices;

namespace Domec.DPS.Communication.Abstractions.Io;

/// <summary>
/// 统一设备 I/O 契约（文档 #11）：
/// DPS Application 只面对此接口，不知道 OPC UA/Modbus/Socket/NodeId/Register/Codec。
/// 统一的是语义（Read/Write/Observe/Invoke），不是协议实现（文档 #12）。
/// </summary>
public interface IDeviceIo
{
    DeviceValue<T> Read<T>(
        DeviceId device,
        DevicePoint<T> point,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>读取单个逻辑点，返回统一 DeviceValue。</summary>
    ValueTask<DeviceValue<T>> ReadAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        CancellationToken cancellationToken = default);

    ValueTask<DeviceValue<T>> ReadAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        DeviceIoOptions options,
        CancellationToken cancellationToken = default);

    DeviceWriteResult Write<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>写入单个逻辑点。写成功不等于机械动作完成（文档 #33）。</summary>
    ValueTask<DeviceWriteResult> WriteAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        CancellationToken cancellationToken = default);

    ValueTask<DeviceWriteResult> WriteAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        DeviceIoOptions options,
        CancellationToken cancellationToken = default);

    IDisposable Observe(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        Action<DeviceChange> callback,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>观察一组逻辑点，按变化推送 DeviceChange 流。</summary>
    IAsyncEnumerable<DeviceChange> ObserveAsync(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<DeviceChange> ObserveAsync(
        DeviceId device,
        IReadOnlyCollection<DevicePointKey> points,
        DeviceIoOptions options,
        CancellationToken cancellationToken = default);

    DeviceInvokeResult<TResponse> Invoke<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        DeviceIoOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>调用逻辑操作（Trigger/Reset/Zero/...）。</summary>
    ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        CancellationToken cancellationToken = default);

    ValueTask<DeviceInvokeResult<TResponse>> InvokeAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        DeviceIoOptions options,
        CancellationToken cancellationToken = default);
}
