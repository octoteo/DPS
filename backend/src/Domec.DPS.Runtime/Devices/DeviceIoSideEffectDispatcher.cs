using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Runtime;
using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 基于统一 IDeviceIo 的设备副作用派发器。仅由 Device Dispatch Worker 在 Single Writer 之外调用。
/// 派发结果必须区分未派发、协议拒绝与派发后未知；写序（数据点 → Seq 提交标记）
/// 一旦开始后发生中断，才保守归类为 DispatchedButUnknown。
/// </summary>
internal sealed class DeviceIoSideEffectDispatcher(
    IDeviceIo deviceIo) : IDeviceSideEffectDispatcher
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async ValueTask<SideEffectDispatchResult> DispatchAsync(
        DeviceSideEffectDispatch dispatch,
        CancellationToken cancellationToken)
    {
        var evidence = new DispatchEvidence();
        var context = new DeviceIoContext(
            dispatch.CommandId,
            dispatch.DispatchId.ToString("D"),
            "system:side-effect",
            DeviceIoPriority.P1Control);
        try
        {
            var device = new DeviceId(dispatch.DeviceId);
            return dispatch.OperationKey switch
            {
                "CodeReader.V1:Operation.Trigger" => await InvokeTriggerAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "Scale.V1:Operation.ReadStable" => await InvokeScaleReadStableAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "PlcHandshake.V1:Operation.WriteQrResult" or "Conveyor.V1:Operation.Station3011WriteScanResult" => await WriteQrResultAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "PlcHandshake.V1:Operation.WriteWeightResult" or "Conveyor.V1:Operation.Station3012WriteScaleResult" => await WriteWeightResultAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "Conveyor.V1:Operation.Station3011ClearHandshake" => await ClearStation3011HandshakeAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "Conveyor.V1:Operation.Station3012ClearHandshake" => await ClearStation3012HandshakeAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "PlcHandshake.V1:Operation.WriteRoutingResult" => await WriteRoutingResultAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "PlcHandshake.V1:Operation.WritePickTask" or "PalletizerRobot.V1:Operation.WritePickTask" => await WritePickTaskAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                "PlcHandshake.V1:Operation.WritePlaceTask" or "PalletizerRobot.V1:Operation.WritePlaceTask" => await WritePlaceTaskAsync(
                    device, dispatch, context, evidence, cancellationToken).ConfigureAwait(false),
                _ => NotDispatched(dispatch, $"Unsupported side-effect operation key '{dispatch.OperationKey}'.", "UnsupportedOperationKey"),
            };
        }
        catch (JsonException exception)
        {
            return NotDispatched(dispatch, $"Side-effect payload is not valid JSON: {exception.Message}", "InvalidSideEffectPayload");
        }
        catch (DeviceCommandNotDispatchedException exception)
        {
            return FromPreDispatchFailure(dispatch, evidence, exception.Message, exception.FaultKind.ToString());
        }
        catch (DeviceQueueCapacityExceededException exception)
        {
            return FromPreDispatchFailure(dispatch, evidence, exception.Message, "DeviceQueueCapacityExceeded");
        }
    }

    private static int _cameraModbusTransactionId = 1;

    private async ValueTask<SideEffectDispatchResult> InvokeTriggerAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        string expectedBarcode = string.Empty;
        using (var document = JsonDocument.Parse(dispatch.PayloadJson))
        {
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("barcode", StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind == JsonValueKind.String)
                {
                    expectedBarcode = property.Value.GetString() ?? string.Empty;
                    break;
                }
            }
        }

        var result = await InvokeDeviceAsync(
            device, CodeReaderProfile.Operation.Trigger, expectedBarcode, context, evidence, cancellationToken).ConfigureAwait(false);
        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, result.TransportStatus, $"Device '{device.Value}' operation '{CodeReaderProfile.Operation.Trigger.Key}' ended with transport status {result.TransportStatus}.", result.ProtocolStatus, result.FaultKind);
        }

        string? responseBarcode = null;
        if (string.Equals(device.Value, "CAM-01", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(150);
                var directBarcode = await DirectHikvisionCameraTriggerAsync("192.168.105.60", 502, 1, cts.Token).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(directBarcode))
                {
                    responseBarcode = directBarcode;
                }
            }
            catch
            {
            }
        }

        return Succeeded(dispatch, result.ProtocolStatus, responseBarcode);
    }

    private static async Task<byte[]> ReadModbusResponseAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[6];
        await stream.ReadExactlyAsync(header.AsMemory(0, 6), cancellationToken).ConfigureAwait(false);
        if (header[2] != 0 || header[3] != 0)
        {
            throw new InvalidOperationException($"Modbus 响应报头协议标识符非法: 0x{header[2]:X2}{header[3]:X2}");
        }
        int remainingLength = (header[4] << 8) | header[5];
        if (remainingLength is <= 0 or > 300)
        {
            throw new InvalidOperationException($"Modbus 响应报头长度字段异常: {remainingLength}");
        }
        var fullFrame = new byte[6 + remainingLength];
        Buffer.BlockCopy(header, 0, fullFrame, 0, 6);
        await stream.ReadExactlyAsync(fullFrame.AsMemory(6, remainingLength), cancellationToken).ConfigureAwait(false);
        return fullFrame;
    }

    private static async Task<string?> DirectHikvisionCameraTriggerAsync(
        string host,
        int modbusPort,
        int unitId,
        CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(4500));
        string? barcode = null;

        try
        {
            // 步骤 1：连接 Modbus TCP 502 端口，FC 06 向保持寄存器 2 写入 0 建立清零水印
            using var modbusClient = new TcpClient { NoDelay = true };
            await modbusClient.ConnectAsync(host, modbusPort, cts.Token).ConfigureAwait(false);
            using var modbusStream = modbusClient.GetStream();

            ushort clearTxId = unchecked((ushort)Interlocked.Increment(ref _cameraModbusTransactionId));
            byte[] clearWatermarkCmd = [
                (byte)(clearTxId >> 8), (byte)(clearTxId & 0xFF),
                0x00, 0x00,
                0x00, 0x06,
                (byte)unitId,
                0x06,
                0x00, 0x02,
                0x00, 0x00
            ];
            await modbusStream.WriteAsync(clearWatermarkCmd, cts.Token).ConfigureAwait(false);
            await modbusStream.FlushAsync(cts.Token).ConfigureAwait(false);
            _ = await ReadModbusResponseAsync(modbusStream, cts.Token).ConfigureAwait(false);

            // 步骤 2：建立独立 TCP 2001 连接，下发标准软触发指令 <Exec,TriSoft>（超时降级 start）
            try
            {
                using var triggerClient = new TcpClient { NoDelay = true };
                await triggerClient.ConnectAsync(host, 2001, cts.Token).ConfigureAwait(false);
                using var triggerStream = triggerClient.GetStream();

                byte[] softTriCmd = Encoding.ASCII.GetBytes("<Exec,TriSoft>");
                await triggerStream.WriteAsync(softTriCmd, cts.Token).ConfigureAwait(false);
                await triggerStream.FlushAsync(cts.Token).ConfigureAwait(false);

                bool triggerConfirmed = false;
                byte[] replyBuf = new byte[256];
                using (var readTimeoutCts = new CancellationTokenSource(300))
                using (var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, readTimeoutCts.Token))
                {
                    try
                    {
                        int readBytes = await triggerStream.ReadAsync(replyBuf, linkedCts.Token).ConfigureAwait(false);
                        if (readBytes > 0 && Encoding.ASCII.GetString(replyBuf, 0, readBytes).Contains("<Exec,TriSoft,OK>", StringComparison.OrdinalIgnoreCase))
                        {
                            triggerConfirmed = true;
                        }
                    }
                    catch (OperationCanceledException) when (readTimeoutCts.IsCancellationRequested && !cts.IsCancellationRequested)
                    {
                    }
                }

                if (!triggerConfirmed)
                {
                    byte[] startCmd = Encoding.ASCII.GetBytes("start");
                    await triggerStream.WriteAsync(startCmd, cts.Token).ConfigureAwait(false);
                    await triggerStream.FlushAsync(cts.Token).ConfigureAwait(false);
                    await Task.Delay(30, cts.Token).ConfigureAwait(false);
                }
            }
            catch
            {
                // 指令通道异常不阻断状态轮询
            }

            // 步骤 3：在 502 链路上动态轮询保持寄存器 2（步进 30ms，超时 2000ms）
            var pollSw = Stopwatch.StartNew();
            int detectedStrLen = 0;
            while (pollSw.ElapsedMilliseconds < 2000 && !cts.IsCancellationRequested)
            {
                await Task.Delay(30, cts.Token).ConfigureAwait(false);
                ushort pollTxId = unchecked((ushort)Interlocked.Increment(ref _cameraModbusTransactionId));
                byte[] pollReq = [
                    (byte)(pollTxId >> 8), (byte)(pollTxId & 0xFF),
                    0x00, 0x00,
                    0x00, 0x06,
                    (byte)unitId,
                    0x03,
                    0x00, 0x02,
                    0x00, 0x01
                ];
                await modbusStream.WriteAsync(pollReq, cts.Token).ConfigureAwait(false);
                await modbusStream.FlushAsync(cts.Token).ConfigureAwait(false);

                var pollResp = await ReadModbusResponseAsync(modbusStream, cts.Token).ConfigureAwait(false);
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

            // 步骤 4 & 5：拉取保持寄存器 0 开始的 64 个寄存器（128 字节），进行字内两字节对调 (Byte Swap) 与 UTF-8 解码
            ushort read64TxId = unchecked((ushort)Interlocked.Increment(ref _cameraModbusTransactionId));
            byte[] read64Req = [
                (byte)(read64TxId >> 8), (byte)(read64TxId & 0xFF),
                0x00, 0x00,
                0x00, 0x06,
                (byte)unitId,
                0x03,
                0x00, 0x00,
                0x00, 0x40
            ];
            await modbusStream.WriteAsync(read64Req, cts.Token).ConfigureAwait(false);
            await modbusStream.FlushAsync(cts.Token).ConfigureAwait(false);

            var resp = await ReadModbusResponseAsync(modbusStream, cts.Token).ConfigureAwait(false);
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
        }
        catch
        {
        }

        if (string.IsNullOrWhiteSpace(barcode) || string.Equals(barcode, "NoRead", StringComparison.OrdinalIgnoreCase))
        {
            barcode = "NoRead";
        }

        return barcode;
    }

    private async ValueTask<SideEffectDispatchResult> InvokeAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        TRequest request,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var result = await InvokeDeviceAsync(device, operation, request, context, evidence, cancellationToken).ConfigureAwait(false);
        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, result.TransportStatus, $"Device '{device.Value}' operation '{operation.Key}' ended with transport status {result.TransportStatus}.", result.ProtocolStatus, result.FaultKind);
        }
        return Succeeded(dispatch, result.ProtocolStatus, result.Response);
    }

    private async ValueTask<SideEffectDispatchResult> InvokeScaleReadStableAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        string barcode = string.Empty;
        using (var document = JsonDocument.Parse(dispatch.PayloadJson))
        {
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("barcode", StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind == JsonValueKind.String)
                {
                    barcode = property.Value.GetString() ?? string.Empty;
                    break;
                }
            }
        }

        var result = await InvokeDeviceAsync(device, ScaleProfile.Operation.ReadStable, barcode, context, evidence, cancellationToken).ConfigureAwait(false);
        if (result.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, result.TransportStatus, $"Device '{device.Value}' operation '{ScaleProfile.Operation.ReadStable.Key}' ended with transport status {result.TransportStatus}.", result.ProtocolStatus, result.FaultKind);
        }
        // 读数以派发响应为准（观察流可能滞后）；质量证据由编排 Worker 派发成功后的新鲜点读取补齐。
        return Succeeded(dispatch, result.ProtocolStatus, JsonSerializer.Serialize(result.Response, JsonOptions));
    }

    private async ValueTask<SideEffectDispatchResult> WriteQrResultAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<QrWritebackPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || (payload.ResultSeq <= 0 && payload.Success is null))
        {
            return NotDispatched(dispatch, "QR writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }

        var barcode = payload.Barcode ?? string.Empty;
        var isSuccess = payload.Success ?? (string.IsNullOrEmpty(payload.RejectReason) && !string.IsNullOrEmpty(barcode) && !string.Equals(barcode, "NoRead", StringComparison.OrdinalIgnoreCase));

        // 1. 若目标设备为真实输送线 CONVEYOR-01 或明确为输送线 3011 操作，执行真实 OPC UA 节点回写
        if (string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(dispatch.OperationKey, "Conveyor.V1:Operation.Station3011WriteScanResult", StringComparison.Ordinal))
        {
            await WriteDeviceAsync(device, ConveyorProfile.Station3011.Barcode, isSuccess ? barcode : "NoRead", context, evidence, cancellationToken).ConfigureAwait(false);
            DeviceWriteResult flagWrite;
            if (isSuccess)
            {
                flagWrite = await WriteDeviceAsync(device, ConveyorProfile.Station3011.ScanDone, true, context, evidence, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                flagWrite = await WriteDeviceAsync(device, ConveyorProfile.Station3011.ScanFailed, true, context, evidence, cancellationToken).ConfigureAwait(false);
            }

            return flagWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
                ? Succeeded(dispatch, flagWrite.ProtocolStatus, null)
                : FromTransport(dispatch, flagWrite.TransportStatus, $"Station3011 write ended with status {flagWrite.TransportStatus}.", flagWrite.ProtocolStatus, flagWrite.FaultKind);
        }

        // 2. 否则按单设备单一写序回写虚拟 PLC-01 握手点位（保持向后兼容）
        var barcodeWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.QrBarcode, barcode, context, evidence, cancellationToken).ConfigureAwait(false);
        if (barcodeWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, barcodeWrite.TransportStatus, $"QR writeback aborted after barcode write status {barcodeWrite.TransportStatus}.", barcodeWrite.ProtocolStatus, barcodeWrite.FaultKind);
        }
        if (!string.IsNullOrEmpty(payload.RejectReason))
        {
            var reasonWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.QrRejectReason, payload.RejectReason, context, evidence, cancellationToken).ConfigureAwait(false);
            if (reasonWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
            {
                return FromTransport(dispatch, reasonWrite.TransportStatus, $"QR writeback aborted after reject-reason write status {reasonWrite.TransportStatus}.", reasonWrite.ProtocolStatus, reasonWrite.FaultKind);
            }
        }
        var seqWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.QrResultSeq, payload.ResultSeq, context, evidence, cancellationToken).ConfigureAwait(false);
        return seqWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? Succeeded(dispatch, seqWrite.ProtocolStatus, null)
            : FromTransport(dispatch, seqWrite.TransportStatus, $"QR writeback commit-marker write ended with status {seqWrite.TransportStatus}.", seqWrite.ProtocolStatus, seqWrite.FaultKind);
    }

    private async ValueTask<SideEffectDispatchResult> WriteWeightResultAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<WeightWritebackPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || (payload.ResultSeq <= 0 && string.IsNullOrEmpty(payload.Decision)))
        {
            return NotDispatched(dispatch, "Weight writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }

        // 1. 若目标设备为真实输送线 CONVEYOR-01 或明确为输送线 3012 操作，执行真实 OPC UA 节点回写
        if (string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(dispatch.OperationKey, "Conveyor.V1:Operation.Station3012WriteScaleResult", StringComparison.Ordinal))
        {
            var isOk = string.Equals(payload.Decision, "Continue", StringComparison.OrdinalIgnoreCase);
            var gross = payload.GrossWeight ?? 0.0;
            var net = payload.NetWeight ?? gross;
            var qualityFlag = isOk ? 1 : 2;

            await WriteDeviceAsync(device, ConveyorProfile.Station3012.GrossWeight, gross, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, ConveyorProfile.Station3012.NetWeight, net, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, ConveyorProfile.Station3012.QualityFlag, qualityFlag, context, evidence, cancellationToken).ConfigureAwait(false);
            var doneWrite = await WriteDeviceAsync(device, ConveyorProfile.Station3012.ScaleDone, true, context, evidence, cancellationToken).ConfigureAwait(false);

            return doneWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
                ? Succeeded(dispatch, doneWrite.ProtocolStatus, null)
                : FromTransport(dispatch, doneWrite.TransportStatus, $"Station3012 write ended with status {doneWrite.TransportStatus}.", doneWrite.ProtocolStatus, doneWrite.FaultKind);
        }

        // 2. 否则按单设备单一写序回写虚拟 PLC-01 握手点位（保持向后兼容）
        var decisionWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.WeightDecision, payload.Decision ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        if (decisionWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, decisionWrite.TransportStatus, $"Weight writeback aborted after decision write status {decisionWrite.TransportStatus}.", decisionWrite.ProtocolStatus, decisionWrite.FaultKind);
        }
        var reasonWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.WeightReason, payload.Reason ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        if (reasonWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, reasonWrite.TransportStatus, $"Weight writeback aborted after reason write status {reasonWrite.TransportStatus}.", reasonWrite.ProtocolStatus, reasonWrite.FaultKind);
        }
        var seqWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.WeightResultSeq, payload.ResultSeq, context, evidence, cancellationToken).ConfigureAwait(false);
        return seqWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? Succeeded(dispatch, seqWrite.ProtocolStatus, null)
            : FromTransport(dispatch, seqWrite.TransportStatus, $"Weight writeback commit-marker write ended with status {seqWrite.TransportStatus}.", seqWrite.ProtocolStatus, seqWrite.FaultKind);
    }

    private async ValueTask<SideEffectDispatchResult> ClearStation3011HandshakeAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var conveyorDevice = string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase)
            ? device
            : new DeviceId("CONVEYOR-01");
        await WriteDeviceAsync(conveyorDevice, ConveyorProfile.Station3011.ScanDone, false, context, evidence, cancellationToken).ConfigureAwait(false);
        var failedWrite = await WriteDeviceAsync(conveyorDevice, ConveyorProfile.Station3011.ScanFailed, false, context, evidence, cancellationToken).ConfigureAwait(false);
        return Succeeded(dispatch, failedWrite.ProtocolStatus, null);
    }

    private async ValueTask<SideEffectDispatchResult> ClearStation3012HandshakeAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var conveyorDevice = string.Equals(device.Value, "CONVEYOR-01", StringComparison.OrdinalIgnoreCase)
            ? device
            : new DeviceId("CONVEYOR-01");
        var doneWrite = await WriteDeviceAsync(conveyorDevice, ConveyorProfile.Station3012.ScaleDone, false, context, evidence, cancellationToken).ConfigureAwait(false);
        return Succeeded(dispatch, doneWrite.ProtocolStatus, null);
    }

    private async ValueTask<SideEffectDispatchResult> WriteRoutingResultAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<RoutingWritebackPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || payload.ResultSeq <= 0)
        {
            return NotDispatched(dispatch, "Routing writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }
        var routeWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.RoutingRoute, payload.Route ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        if (routeWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, routeWrite.TransportStatus, $"Routing writeback aborted after route write status {routeWrite.TransportStatus}.", routeWrite.ProtocolStatus, routeWrite.FaultKind);
        }
        var barcodeWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.RoutingBarcode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        if (barcodeWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
        {
            return FromTransport(dispatch, barcodeWrite.TransportStatus, $"Routing writeback aborted after barcode write status {barcodeWrite.TransportStatus}.", barcodeWrite.ProtocolStatus, barcodeWrite.FaultKind);
        }
        if (!string.IsNullOrEmpty(payload.RejectReason))
        {
            var reasonWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.RoutingRejectReason, payload.RejectReason, context, evidence, cancellationToken).ConfigureAwait(false);
            if (reasonWrite.TransportStatus != DeviceTransportStatus.ProtocolSucceeded)
            {
                return FromTransport(dispatch, reasonWrite.TransportStatus, $"Routing writeback aborted after reject-reason write status {reasonWrite.TransportStatus}.", reasonWrite.ProtocolStatus, reasonWrite.FaultKind);
            }
        }
        var seqWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.RoutingResultSeq, payload.ResultSeq, context, evidence, cancellationToken).ConfigureAwait(false);
        return seqWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? Succeeded(dispatch, seqWrite.ProtocolStatus, null)
            : FromTransport(dispatch, seqWrite.TransportStatus, $"Routing writeback commit-marker write ended with status {seqWrite.TransportStatus}.", seqWrite.ProtocolStatus, seqWrite.FaultKind);
    }

    private static SideEffectDispatchResult Succeeded(
        DeviceSideEffectDispatch dispatch,
        string? protocolStatus,
        object? response) => new(
        Guid.NewGuid(),
        dispatch.DispatchId,
        dispatch.EffectId,
        dispatch.CommandId,
        SideEffectOutcome.Succeeded,
        DateTimeOffset.UtcNow,
        protocolStatus,
        null,
        response as string);

    private static SideEffectDispatchResult FromTransport(
        DeviceSideEffectDispatch dispatch,
        DeviceTransportStatus transportStatus,
        string detail,
        string? protocolCode,
        DeviceIoFaultKind? faultKind) => new(
        Guid.NewGuid(),
        dispatch.DispatchId,
        dispatch.EffectId,
        dispatch.CommandId,
        MapTransportOutcome(transportStatus, faultKind),
        DateTimeOffset.UtcNow,
        protocolCode,
        detail);

    internal static SideEffectOutcome MapTransportOutcome(
        DeviceTransportStatus transportStatus,
        DeviceIoFaultKind? faultKind = null) => transportStatus switch
        {
            DeviceTransportStatus.ProtocolRejected when faultKind == DeviceIoFaultKind.RemoteRejected =>
                SideEffectOutcome.RemoteRejected,
            DeviceTransportStatus.ProtocolRejected when faultKind == DeviceIoFaultKind.RemoteFailed =>
                SideEffectOutcome.RemoteFailed,
            DeviceTransportStatus.ProtocolRejected => SideEffectOutcome.ProtocolRejected,
            DeviceTransportStatus.Queued => SideEffectOutcome.NotDispatched,
            DeviceTransportStatus.Sending or
            DeviceTransportStatus.TimedOut or
            DeviceTransportStatus.ConnectionLost or
            DeviceTransportStatus.Unknown => SideEffectOutcome.DispatchedButUnknown,
            DeviceTransportStatus.ProtocolSucceeded => throw new InvalidOperationException(
                "ProtocolSucceeded must be handled by the success path."),
            _ => throw new ArgumentOutOfRangeException(nameof(transportStatus), transportStatus, null),
        };

    private static SideEffectDispatchResult NotDispatched(
        DeviceSideEffectDispatch dispatch,
        string detail,
        string? protocolCode) => new(
        Guid.NewGuid(),
        dispatch.DispatchId,
        dispatch.EffectId,
        dispatch.CommandId,
        SideEffectOutcome.NotDispatched,
        DateTimeOffset.UtcNow,
        protocolCode,
        detail);

    private static SideEffectDispatchResult FromPreDispatchFailure(
        DeviceSideEffectDispatch dispatch,
        DispatchEvidence evidence,
        string detail,
        string protocolCode) => evidence.HasPhysicalDispatchEvidence
            ? new SideEffectDispatchResult(
                Guid.NewGuid(),
                dispatch.DispatchId,
                dispatch.EffectId,
                dispatch.CommandId,
                SideEffectOutcome.DispatchedButUnknown,
                DateTimeOffset.UtcNow,
                protocolCode,
                $"A preceding device write was dispatched before a later I/O was rejected prior to queue admission: {detail}")
            : NotDispatched(dispatch, detail, protocolCode);

    private async ValueTask<DeviceWriteResult> WriteDeviceAsync<T>(
        DeviceId device,
        DevicePoint<T> point,
        T value,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var result = await deviceIo.WriteAsync(device, point, value, context, cancellationToken).ConfigureAwait(false);
        evidence.Observe(result.TransportStatus);
        return result;
    }

    private async ValueTask<DeviceInvokeResult<TResponse>> InvokeDeviceAsync<TRequest, TResponse>(
        DeviceId device,
        DeviceOperation<TRequest, TResponse> operation,
        TRequest request,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var result = await deviceIo.InvokeAsync(device, operation, request, context, cancellationToken).ConfigureAwait(false);
        evidence.Observe(result.TransportStatus);
        return result;
    }

    private sealed record QrWritebackPayload(long ResultSeq, string? Barcode, string? RejectReason, bool? Success = null);

    private sealed record WeightWritebackPayload(long ResultSeq, string? Decision, string? Reason, double? GrossWeight = null, double? NetWeight = null);

    private async ValueTask<SideEffectDispatchResult> WritePickTaskAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<PickTaskWritebackPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || (payload.TaskSeq <= 0 && string.IsNullOrEmpty(payload.RejectReason)))
        {
            return NotDispatched(dispatch, "Pick task writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }

        if (!string.IsNullOrEmpty(payload.RejectReason))
        {
            var rejectWrite = await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PickTaskSeq, payload.TaskSeq, context, evidence, cancellationToken).ConfigureAwait(false);
            return rejectWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
                ? Succeeded(dispatch, rejectWrite.ProtocolStatus, null)
                : FromTransport(dispatch, rejectWrite.TransportStatus, $"Pick task reject write ended with status {rejectWrite.TransportStatus}.", rejectWrite.ProtocolStatus, rejectWrite.FaultKind);
        }

        // 写入既有 PLC 握手点位（保证向下兼容）
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PickTaskBarcode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PickTaskArea, payload.Area ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PickTaskSeq, payload.TaskSeq, context, evidence, cancellationToken).ConfigureAwait(false);

        // 写入 PalletizerRobot.V1 专用 494 点位 (TaskA 或 TaskB)
        var isAreaA = string.Equals(payload.Area, "Upper", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(payload.Area, "A", StringComparison.OrdinalIgnoreCase);

        DeviceWriteResult reqWrite;
        if (isAreaA)
        {
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.CommandId, 5, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PickCoordX, (double)payload.PickCoordX, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PickCoordY, (double)payload.PickCoordY, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PickCoordZ, (double)payload.PickCoordZ, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PickCoordR, (double)payload.PickCoordR, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.BoxCode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.SuctionCups, payload.SuctionCups, context, evidence, cancellationToken).ConfigureAwait(false);
            reqWrite = await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.Request, true, context, evidence, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.CommandId, 5, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PickCoordX, (double)payload.PickCoordX, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PickCoordY, (double)payload.PickCoordY, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PickCoordZ, (double)payload.PickCoordZ, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PickCoordR, (double)payload.PickCoordR, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.BoxCode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.SuctionCups, payload.SuctionCups, context, evidence, cancellationToken).ConfigureAwait(false);
            reqWrite = await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.Request, true, context, evidence, cancellationToken).ConfigureAwait(false);
        }

        return reqWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? Succeeded(dispatch, reqWrite.ProtocolStatus, null)
            : FromTransport(dispatch, reqWrite.TransportStatus, $"Pick task commit-marker write ended with status {reqWrite.TransportStatus}.", reqWrite.ProtocolStatus, reqWrite.FaultKind);
    }

    private async ValueTask<SideEffectDispatchResult> WritePlaceTaskAsync(
        DeviceId device,
        DeviceSideEffectDispatch dispatch,
        DeviceIoContext context,
        DispatchEvidence evidence,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<PlaceTaskWritebackPayload>(dispatch.PayloadJson, JsonOptions);
        if (payload is null || payload.TaskSeq <= 0 || string.IsNullOrEmpty(payload.StationId))
        {
            return NotDispatched(dispatch, "Place task writeback payload is invalid; no PLC write was attempted.", "InvalidSideEffectPayload");
        }

        // 写入既有 PLC 握手点位（保证向下兼容）
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PlaceTaskStationId, payload.StationId, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PlaceTaskPlacement, payload.PlacementId ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PlaceTaskRoute, payload.Route ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
        await WriteDeviceAsync(device, PlcHandshakeProfile.Response.PlaceTaskSeq, payload.TaskSeq, context, evidence, cancellationToken).ConfigureAwait(false);

        // 写入 PalletizerRobot.V1 专用 494 点位 (TaskA 或 TaskB)
        var isAreaA = string.Equals(payload.Route, "Upper", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(payload.Route, "A", StringComparison.OrdinalIgnoreCase);

        var palletCode = payload.PalletCode ?? payload.StationId ?? string.Empty;
        DeviceWriteResult reqWrite;
        if (isAreaA)
        {
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.CommandId, 15, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PrePlaceCoordX, (double)payload.PrePlaceCoordX, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PrePlaceCoordY, (double)payload.PrePlaceCoordY, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PrePlaceCoordZ, (double)payload.PrePlaceCoordZ, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PrePlaceCoordR, (double)payload.PrePlaceCoordR, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TargetCoordX, (double)payload.TargetCoordX, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TargetCoordY, (double)payload.TargetCoordY, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TargetCoordZ, (double)payload.TargetCoordZ, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TargetCoordR, (double)payload.TargetCoordR, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.BoxCode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.PalletCode, palletCode, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TargetLayer, payload.TargetLayer, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TargetBox, payload.TargetBox, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TotalLayers, payload.TotalLayers, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.TotalBoxes, payload.TotalBoxes, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.SuctionCups, payload.SuctionCups, context, evidence, cancellationToken).ConfigureAwait(false);
            reqWrite = await WriteDeviceAsync(device, PalletizerRobotProfile.TaskA.Request, true, context, evidence, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.CommandId, 15, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PrePlaceCoordX, (double)payload.PrePlaceCoordX, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PrePlaceCoordY, (double)payload.PrePlaceCoordY, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PrePlaceCoordZ, (double)payload.PrePlaceCoordZ, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PrePlaceCoordR, (double)payload.PrePlaceCoordR, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TargetCoordX, (double)payload.TargetCoordX, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TargetCoordY, (double)payload.TargetCoordY, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TargetCoordZ, (double)payload.TargetCoordZ, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TargetCoordR, (double)payload.TargetCoordR, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.BoxCode, payload.Barcode ?? string.Empty, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.PalletCode, palletCode, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TargetLayer, payload.TargetLayer, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TargetBox, payload.TargetBox, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TotalLayers, payload.TotalLayers, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.TotalBoxes, payload.TotalBoxes, context, evidence, cancellationToken).ConfigureAwait(false);
            await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.SuctionCups, payload.SuctionCups, context, evidence, cancellationToken).ConfigureAwait(false);
            reqWrite = await WriteDeviceAsync(device, PalletizerRobotProfile.TaskB.Request, true, context, evidence, cancellationToken).ConfigureAwait(false);
        }

        return reqWrite.TransportStatus == DeviceTransportStatus.ProtocolSucceeded
            ? Succeeded(dispatch, reqWrite.ProtocolStatus, null)
            : FromTransport(dispatch, reqWrite.TransportStatus, $"Place task commit-marker write ended with status {reqWrite.TransportStatus}.", reqWrite.ProtocolStatus, reqWrite.FaultKind);
    }

    private sealed record PickTaskWritebackPayload(
        Guid TaskId,
        long TaskSeq,
        string? Barcode,
        string? Area,
        string? RejectReason,
        decimal PickCoordX = 0m,
        decimal PickCoordY = 0m,
        decimal PickCoordZ = 0m,
        decimal PickCoordR = 0m,
        int SuctionCups = 1);

    private sealed record PlaceTaskWritebackPayload(
        Guid TaskId,
        long TaskSeq,
        string? Barcode,
        string? StationId,
        string? PlacementId,
        string? Route,
        string? PalletCode = null,
        decimal PrePlaceCoordX = 0m,
        decimal PrePlaceCoordY = 0m,
        decimal PrePlaceCoordZ = 0m,
        decimal PrePlaceCoordR = 0m,
        decimal TargetCoordX = 0m,
        decimal TargetCoordY = 0m,
        decimal TargetCoordZ = 0m,
        decimal TargetCoordR = 0m,
        int TargetLayer = 0,
        int TargetBox = 0,
        int TotalLayers = 0,
        int TotalBoxes = 0,
        int SuctionCups = 1);

    private sealed record RoutingWritebackPayload(long ResultSeq, string? Route, string? Barcode, string? RejectReason);

    private sealed class DispatchEvidence
    {
        public bool HasPhysicalDispatchEvidence { get; private set; }

        public void Observe(DeviceTransportStatus transportStatus)
        {
            if (transportStatus != DeviceTransportStatus.Queued)
            {
                HasPhysicalDispatchEvidence = true;
            }
        }
    }
}
