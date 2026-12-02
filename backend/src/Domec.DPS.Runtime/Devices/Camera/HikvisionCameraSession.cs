using System;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Inspection;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Runtime.Devices.Camera;

/// <summary>
/// 海康读码相机受管长连接会话实现：
/// 1. 长连接池化保活：消除高频来箱下的套接字溢出与 TIME_WAIT 堆积；
/// 2. 串行互斥网关：SemaphoreSlim 确保双通道通信绝对不发生时序踩踏；
/// 3. 断线自动自愈：探测套接字活性并在断线时自动重连；
/// 4. 故障精准分类：区分 HardwareDisconnected、TriggerTimeout、OpticalNoRead 与 Success。
/// </summary>
public sealed class HikvisionCameraSession : IHikvisionCameraSession, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ILogger<HikvisionCameraSession> _logger;

    private TcpClient? _modbusClient;
    private NetworkStream? _modbusStream;
    private TcpClient? _triggerClient;
    private NetworkStream? _triggerStream;
    private string? _currentHost;
    private int _cameraModbusTransactionId;
    private bool _disposed;

    public HikvisionCameraSession(ILogger<HikvisionCameraSession> logger)
    {
        _logger = logger;
    }

    public async ValueTask<CameraExecutionResult> ExecuteTriggerAndReadAsync(
        string host,
        CameraHardwareOptions options,
        int unitId,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var sw = Stopwatch.StartNew();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(options.ConnectTimeoutMs + options.PollTimeoutMs + 1000));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
            var token = linkedCts.Token;

            // 1. 确保长连接保活并连接正常
            var connectOk = await EnsureConnectedAsync(host, options, token).ConfigureAwait(false);
            if (!connectOk || _modbusStream is null)
            {
                var latency = sw.ElapsedMilliseconds;
                RuntimeLog.CameraConnectFailed(_logger, host, options.ModbusPort, latency);
                return new CameraExecutionResult(
                    CameraExecutionStatus.HardwareDisconnected,
                    "NoRead",
                    latency,
                    $"Cannot connect to camera at {host}:{options.ModbusPort}");
            }

            // 2. 步骤 1：清零水印 (FC 06 向保持寄存器 WatermarkRegister 写入 0)
            try
            {
                ushort clearTxId = unchecked((ushort)Interlocked.Increment(ref _cameraModbusTransactionId));
                byte[] clearWatermarkCmd = [
                    (byte)(clearTxId >> 8), (byte)(clearTxId & 0xFF),
                    0x00, 0x00,
                    0x00, 0x06,
                    (byte)unitId,
                    0x06,
                    (byte)(options.WatermarkRegister >> 8), (byte)(options.WatermarkRegister & 0xFF),
                    0x00, 0x00
                ];
                await _modbusStream.WriteAsync(clearWatermarkCmd, token).ConfigureAwait(false);
                await _modbusStream.FlushAsync(token).ConfigureAwait(false);
                _ = await ReadModbusResponseAsync(_modbusStream, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                CloseSockets();
                var latency = sw.ElapsedMilliseconds;
                RuntimeLog.CameraWatermarkFailed(_logger, latency, ex);
                return new CameraExecutionResult(
                    CameraExecutionStatus.HardwareDisconnected,
                    "NoRead",
                    latency,
                    $"Watermark write failed: {ex.Message}");
            }

            // 3. 步骤 2：下发软触发指令 (TCP 2001 <Exec,TriSoft>，降级 start)
            if (_triggerStream is not null)
            {
                try
                {
                    byte[] softTriCmd = Encoding.ASCII.GetBytes("<Exec,TriSoft>");
                    await _triggerStream.WriteAsync(softTriCmd, token).ConfigureAwait(false);
                    await _triggerStream.FlushAsync(token).ConfigureAwait(false);

                    bool triggerConfirmed = false;
                    byte[] replyBuf = new byte[256];
                    using (var readTimeoutCts = new CancellationTokenSource(300))
                    using (var triReadCts = CancellationTokenSource.CreateLinkedTokenSource(token, readTimeoutCts.Token))
                    {
                        try
                        {
                            int readBytes = await _triggerStream.ReadAsync(replyBuf, triReadCts.Token).ConfigureAwait(false);
                            if (readBytes > 0 && Encoding.ASCII.GetString(replyBuf, 0, readBytes).Contains("<Exec,TriSoft,OK>", StringComparison.OrdinalIgnoreCase))
                            {
                                triggerConfirmed = true;
                            }
                        }
                        catch (OperationCanceledException) when (readTimeoutCts.IsCancellationRequested && !token.IsCancellationRequested)
                        {
                        }
                    }

                    if (!triggerConfirmed)
                    {
                        byte[] startCmd = Encoding.ASCII.GetBytes("start");
                        await _triggerStream.WriteAsync(startCmd, token).ConfigureAwait(false);
                        await _triggerStream.FlushAsync(token).ConfigureAwait(false);
                        await Task.Delay(30, token).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is SocketException or IOException)
                {
                    // 指令通道短暂异常不阻断本轮轮询，立即释放失效触发套接字以便下次重连
                    CloseTriggerSocket();
                    RuntimeLog.CameraCommandChannelWarn(_logger, ex);
                }
            }

            // 4. 步骤 3：动态轮询保持寄存器有效长度
            var pollSw = Stopwatch.StartNew();
            int detectedStrLen = 0;
            while (pollSw.ElapsedMilliseconds < options.PollTimeoutMs && !token.IsCancellationRequested)
            {
                await Task.Delay(options.PollIntervalMs, token).ConfigureAwait(false);
                ushort pollTxId = unchecked((ushort)Interlocked.Increment(ref _cameraModbusTransactionId));
                byte[] pollReq = [
                    (byte)(pollTxId >> 8), (byte)(pollTxId & 0xFF),
                    0x00, 0x00,
                    0x00, 0x06,
                    (byte)unitId,
                    0x03,
                    (byte)(options.LengthRegister >> 8), (byte)(options.LengthRegister & 0xFF),
                    0x00, 0x01
                ];

                try
                {
                    await _modbusStream.WriteAsync(pollReq, token).ConfigureAwait(false);
                    await _modbusStream.FlushAsync(token).ConfigureAwait(false);

                    var pollResp = await ReadModbusResponseAsync(_modbusStream, token).ConfigureAwait(false);
                    if (pollResp.Length >= 11 && pollResp[7] == 0x03 && pollResp[8] == 0x02)
                    {
                        int curLen = (pollResp[9] << 8) | pollResp[10];
                        if (curLen > 0)
                        {
                            detectedStrLen = curLen;
                            break;
                        }
                    }
                }
                catch (Exception ex) when (ex is SocketException or IOException)
                {
                    CloseSockets();
                    var latency = sw.ElapsedMilliseconds;
                    RuntimeLog.CameraPollDisconnected(_logger, latency, ex);
                    return new CameraExecutionResult(
                        CameraExecutionStatus.HardwareDisconnected,
                        "NoRead",
                        latency,
                        $"Polling failed: {ex.Message}");
                }
            }

            if (detectedStrLen <= 0)
            {
                // 超时未收到相机响应，重置双通道会话以防止半开或僵死连接持续超时
                CloseSockets();
                var latency = sw.ElapsedMilliseconds;
                RuntimeLog.CameraTriggerTimeout(_logger, options.PollTimeoutMs, latency);
                return new CameraExecutionResult(
                    CameraExecutionStatus.TriggerTimeout,
                    "NoRead",
                    latency,
                    $"Trigger timed out after {options.PollTimeoutMs}ms without response");
            }

            // 5. 步骤 4 & 5：拉取保持寄存器并执行两字节对调解码
            ushort read64TxId = unchecked((ushort)Interlocked.Increment(ref _cameraModbusTransactionId));
            byte[] read64Req = [
                (byte)(read64TxId >> 8), (byte)(read64TxId & 0xFF),
                0x00, 0x00,
                0x00, 0x06,
                (byte)unitId,
                0x03,
                (byte)(options.DataStartRegister >> 8), (byte)(options.DataStartRegister & 0xFF),
                (byte)(options.DataRegisterCount >> 8), (byte)(options.DataRegisterCount & 0xFF)
            ];

            await _modbusStream.WriteAsync(read64Req, token).ConfigureAwait(false);
            await _modbusStream.FlushAsync(token).ConfigureAwait(false);

            var resp = await ReadModbusResponseAsync(_modbusStream, token).ConfigureAwait(false);
            string? barcode = null;
            if (resp.Length >= 9 && resp[7] == 0x03)
            {
                int byteCount = resp[8];
                if (resp.Length >= 9 + byteCount && byteCount >= 6)
                {
                    int regLen = (resp[13] << 8) | resp[14];
                    int effectiveLen = regLen > 0 ? regLen : detectedStrLen;
                    int maxPayloadBytes = byteCount - 6;

                    if (effectiveLen > 0 && effectiveLen <= maxPayloadBytes)
                    {
                        var rawBytes = new byte[effectiveLen];
                        for (int i = 0; i < effectiveLen; i++)
                        {
                            int regOffset = i / 2;
                            int idx = 15 + regOffset * 2;
                            rawBytes[i] = (i % 2 == 0)
                                ? ((idx + 1 < 9 + byteCount) ? resp[idx + 1] : (byte)0)
                                : ((idx < 9 + byteCount) ? resp[idx] : (byte)0);
                        }
                        barcode = Encoding.UTF8.GetString(rawBytes).Trim('\0', ' ', '\r', '\n');
                    }
                }
            }

            var totalLatency = sw.ElapsedMilliseconds;
            if (string.IsNullOrWhiteSpace(barcode) || string.Equals(barcode, "NoRead", StringComparison.OrdinalIgnoreCase))
            {
                return new CameraExecutionResult(
                    CameraExecutionStatus.OpticalNoRead,
                    "NoRead",
                    totalLatency,
                    "Camera exposed normally but no barcode was recognized in frame");
            }

            return new CameraExecutionResult(
                CameraExecutionStatus.Success,
                barcode,
                totalLatency,
                "Barcode successfully decoded");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            CloseSockets();
            var latency = sw.ElapsedMilliseconds;
            RuntimeLog.CameraUnexpectedError(_logger, latency, ex);
            return new CameraExecutionResult(
                CameraExecutionStatus.ProtocolError,
                "NoRead",
                latency,
                $"Unexpected camera error: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async ValueTask<bool> EnsureConnectedAsync(string host, CameraHardwareOptions options, CancellationToken cancellationToken)
    {
        if (_modbusClient is not null && _modbusClient.Connected && _modbusStream is not null &&
            string.Equals(_currentHost, host, StringComparison.OrdinalIgnoreCase))
        {
            if (_triggerClient is null || !_triggerClient.Connected || _triggerStream is null)
            {
                await TryReconnectTriggerChannelAsync(host, options, cancellationToken).ConfigureAwait(false);
            }
            return true;
        }

        CloseSockets();
        try
        {
            var modbus = new TcpClient { NoDelay = true };
            using (var connectCts = new CancellationTokenSource(options.ConnectTimeoutMs))
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, connectCts.Token))
            {
                await modbus.ConnectAsync(host, options.ModbusPort, linked.Token).ConfigureAwait(false);
            }
            _modbusClient = modbus;
            _modbusStream = modbus.GetStream();

            await TryReconnectTriggerChannelAsync(host, options, cancellationToken).ConfigureAwait(false);

            _currentHost = host;
            RuntimeLog.CameraSessionConnected(_logger, host, options.ModbusPort, options.CommandPort);
            return true;
        }
        catch (Exception ex)
        {
            CloseSockets();
            RuntimeLog.CameraSessionConnectFailed(_logger, host, options.ModbusPort, ex);
            return false;
        }
    }

    private async Task TryReconnectTriggerChannelAsync(string host, CameraHardwareOptions options, CancellationToken cancellationToken)
    {
        CloseTriggerSocket();
        try
        {
            var trigger = new TcpClient { NoDelay = true };
            using var triConnectCts = new CancellationTokenSource(options.ConnectTimeoutMs);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, triConnectCts.Token);
            await trigger.ConnectAsync(host, options.CommandPort, linked.Token).ConfigureAwait(false);
            _triggerClient = trigger;
            _triggerStream = trigger.GetStream();
        }
        catch (Exception ex)
        {
            CloseTriggerSocket();
            RuntimeLog.CameraCommandChannelWarn(_logger, ex);
        }
    }

    private static async Task<byte[]> ReadModbusResponseAsync(NetworkStream stream, CancellationToken token)
    {
        var header = new byte[6];
        int headerRead = 0;
        while (headerRead < 6)
        {
            int r = await stream.ReadAsync(header.AsMemory(headerRead, 6 - headerRead), token).ConfigureAwait(false);
            if (r == 0) throw new IOException("Modbus TCP stream closed unexpectedly during header read.");
            headerRead += r;
        }
        int pduLength = (header[4] << 8) | header[5];
        if (pduLength is <= 0 or > 260) throw new InvalidOperationException($"Invalid Modbus length: {pduLength}");

        var fullFrame = new byte[6 + pduLength];
        Buffer.BlockCopy(header, 0, fullFrame, 0, 6);
        int pduRead = 0;
        while (pduRead < pduLength)
        {
            int r = await stream.ReadAsync(fullFrame.AsMemory(6 + pduRead, pduLength - pduRead), token).ConfigureAwait(false);
            if (r == 0) throw new IOException("Modbus TCP stream closed unexpectedly during PDU read.");
            pduRead += r;
        }
        return fullFrame;
    }

    private void CloseTriggerSocket()
    {
        try { _triggerStream?.Dispose(); } catch { }
        try { _triggerClient?.Dispose(); } catch { }
        _triggerStream = null;
        _triggerClient = null;
    }

    private void CloseSockets()
    {
        try { _modbusStream?.Dispose(); } catch { }
        try { _modbusClient?.Dispose(); } catch { }
        CloseTriggerSocket();
        _modbusStream = null;
        _modbusClient = null;
        _currentHost = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CloseSockets();
        _gate.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
