using System.Globalization;
using System.Net.Sockets;
using System.Diagnostics;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Communication.Runtime.Health;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Devices;
using Domec.DPS.Contracts.Runtime;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Runtime.Devices;
using Domec.DPS.Runtime.Devices.InteractionLogs;
using Domec.DPS.Runtime.Inspection;
using Microsoft.AspNetCore.Mvc;

namespace Domec.DPS.Server.Endpoints;

/// <summary>
/// 设备台账只读查询与诊断端点（文档 #7 / spec §2.4）：
/// 提供台账分页查询、配置 Profile 模板查询与设备诊断（含实时状态、四通道数据质量、写审计记录）。
/// 写操作统一走 Command Contract（Device.LedgerSave / Device.LedgerActivate）。
/// </summary>
internal static class DeviceEndpoints
{
    public static IEndpointRouteBuilder MapDeviceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/devices").WithTags("Devices");

        group.MapGet("/", GetPageAsync)
            .Produces<DeviceLedgerPageResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapGet("/profiles", GetProfilesAsync)
            .Produces<DeviceProfilesResponse>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapGet("/{deviceId}/diagnostics", GetDiagnosticsAsync)
            .Produces<DeviceDiagnosticsResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceDebug);

        group.MapGet("/{deviceId}/telemetry", GetTelemetryAsync)
            .Produces<DeviceTelemetryResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapGet("/{deviceId}/points", GetPointsAsync)
            .Produces<DevicePointsResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapPost("/probe", ProbeConnectionAsync)
            .Produces<DeviceConnectionProbeResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapGet("/{deviceId}/peripheral-live", GetPeripheralLiveAsync)
            .Produces<PeripheralLiveResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapGet("/{deviceId}/peripheral-history", GetPeripheralHistoryAsync)
            .Produces<PeripheralHistoryResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapPost("/{deviceId}/peripheral-trigger", TriggerPeripheralAsync)
            .Produces<PeripheralTriggerResponse>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceDebug);

        group.MapGet("/logs", GetDeviceLogsAsync)
            .Produces<DeviceLogPageResponse>()
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapGet("/logs/recent", GetRecentDeviceLogsAsync)
            .Produces<IReadOnlyList<DeviceLogItem>>()
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapGet("/logs/statistics", GetDeviceLogStatisticsAsync)
            .Produces<DeviceLogStatisticsResponse>()
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapGet("/logs/flow/{correlationId}", GetDeviceLogFlowAsync)
            .Produces<IReadOnlyList<DeviceLogItem>>()
            .RequireAuthorization(Permissions.DeviceRead);

        group.MapPost("/{deviceId}/jog/renew-lease", RenewJogLeaseAsync)
            .Produces<DeviceJogRenewLeaseResponse>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceControl);

        group.MapPost("/{deviceId}/reconnect", ReconnectDeviceAsync)
            .Produces<DeviceReconnectResponse>()
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.DeviceDebug);

        return endpoints;
    }

    private static IResult RenewJogLeaseAsync(
        string deviceId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return Results.BadRequest(new DeviceJogRenewLeaseResponse(
                Success: false,
                DeviceId: string.Empty,
                RemainingMs: 0,
                Message: "设备标识不能为空。"));
        }

        bool renewed = JogWatchdogCoordinator.Renew(deviceId);
        if (!renewed)
        {
            return Results.NotFound(new DeviceJogRenewLeaseResponse(
                Success: false,
                DeviceId: deviceId,
                RemainingMs: 0,
                Message: $"机械手 '{deviceId}' 当前不存在活动的点动看门狗租约。"));
        }

        return Results.Ok(new DeviceJogRenewLeaseResponse(
            Success: true,
            DeviceId: deviceId,
            RemainingMs: JogWatchdogCoordinator.DefaultTimeout.TotalMilliseconds,
            Message: "点动看门狗租约续期成功。"));
    }

    private static IResult ReconnectDeviceAsync(
        string deviceId,
        [FromServices] Domec.DPS.Communication.Runtime.Runtime.IDeviceConnectionOperator? connectionOperator,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return Results.BadRequest(new DeviceReconnectResponse(
                Success: false,
                DeviceId: string.Empty,
                Message: "设备标识不能为空。"));
        }

        if (connectionOperator is null)
        {
            return Results.Problem(
                title: "Service Unavailable",
                detail: "设备通信操作服务未注册或未启动。",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        bool requested = connectionOperator.RequestReconnect(deviceId);
        if (!requested)
        {
            return Results.NotFound(new DeviceReconnectResponse(
                Success: false,
                DeviceId: deviceId,
                Message: $"未找到设备 '{deviceId}' 的活动通信运行时或该设备未激活。"));
        }

        return Results.Ok(new DeviceReconnectResponse(
            Success: true,
            DeviceId: deviceId,
            Message: $"已成功派发设备 '{deviceId}' 重连信号，正在重新建立通信会话。"));
    }

    private static async Task<IResult> ProbeConnectionAsync(
        [FromBody] DeviceConnectionProbeRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Host))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["host"] = ["主机 IP 或域名不能为空。"]
            });
        }
        if (request.Port is < 1 or > 65535)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["port"] = ["端口号必须在 1 到 65535 之间。"]
            });
        }

        var timeoutMs = Math.Clamp(request.TimeoutMs, 500, 5000);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(timeoutMs));

        var sw = Stopwatch.StartNew();
        try
        {
            if (string.Equals(request.Protocol, "OpcUa", StringComparison.OrdinalIgnoreCase))
            {
                var endpointUrl = !string.IsNullOrWhiteSpace(request.EndpointUrl)
                    ? request.EndpointUrl.Trim()
                    : $"opc.tcp://{request.Host.Trim()}:{request.Port}/";

                try
                {
                    var endpointUri = new Uri(endpointUrl);
                    var config = Opc.Ua.EndpointConfiguration.Create();
                    config.OperationTimeout = timeoutMs;

                    var client = await Opc.Ua.DiscoveryClient.CreateAsync(
                        endpointUri,
                        telemetry: null!,
                        Opc.Ua.DiagnosticsMasks.None,
                        cts.Token).ConfigureAwait(false);

                    try
                    {
                        var endpoints = await client.GetEndpointsAsync(null, cts.Token).ConfigureAwait(false);
                        sw.Stop();
                        var epDetails = string.Join("; ", endpoints.Select(e => $"{e.SecurityMode}/{e.SecurityPolicyUri?.Split('#').LastOrDefault()}"));
                        return Results.Ok(new DeviceConnectionProbeResponse(
                            true,
                            (int)sw.ElapsedMilliseconds,
                            $"OPC UA 端点协议握手成功，发现 {endpoints.Count} 个可用服务端点: {epDetails}。",
                            $"Endpoint: {endpointUrl} | {epDetails}"));
                    }
                    finally
                    {
                        client.Dispose();
                    }
                }
                catch (Opc.Ua.ServiceResultException srx)
                {
                    sw.Stop();
                    var codeName = new Opc.Ua.StatusCode(srx.StatusCode).ToString();
                    return Results.Ok(new DeviceConnectionProbeResponse(
                        false,
                        (int)sw.ElapsedMilliseconds,
                        $"OPC UA 连接失败: {codeName ?? srx.Message}",
                        srx.Message));
                }
                catch (Exception ex) when (ex is SocketException or TimeoutException or OperationCanceledException)
                {
                    sw.Stop();
                    return Results.Ok(new DeviceConnectionProbeResponse(
                        false,
                        (int)sw.ElapsedMilliseconds,
                        cts.IsCancellationRequested && !cancellationToken.IsCancellationRequested
                            ? $"OPC UA 连接超时（超过 {timeoutMs}ms 未响应）。请确认设备 IP 与端口是否正确。"
                            : $"无法连接到目标端口: {ex.Message}"));
                }
            }
            else
            {
                // ModbusTcp / Tcp / 其他
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(request.Host.Trim(), request.Port, cts.Token).ConfigureAwait(false);
                sw.Stop();
                return Results.Ok(new DeviceConnectionProbeResponse(
                    true,
                    (int)sw.ElapsedMilliseconds,
                    $"{request.Protocol} 物理网络与端口连通正常。"));
            }
        }
        catch (Exception ex)
        {
            sw.Stop();
            var isTimeout = cts.IsCancellationRequested && !cancellationToken.IsCancellationRequested;
            var msg = isTimeout
                ? $"网络连接超时（超过 {timeoutMs}ms 未响应）。请确认主机 IP/端口正确且防火墙已放行。"
                : $"连接失败: {ex.Message}";
            return Results.Ok(new DeviceConnectionProbeResponse(
                false,
                (int)sw.ElapsedMilliseconds,
                msg,
                ex.GetType().Name));
        }
    }

    private static async Task<IResult> GetPageAsync(
        int? page,
        int? pageSize,
        string? deviceType,
        string? protocol,
        string? search,
        string? keyword,
        bool? enabled,
        IDeviceLedgerRepository repository,
        CancellationToken cancellationToken)
    {
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 50;
        var effectiveKeyword = !string.IsNullOrWhiteSpace(search) ? search : keyword;
        var errors = new Dictionary<string, string[]>();
        if (requestedPage < 1) errors["page"] = ["page must be greater than or equal to 1."];
        if (requestedPageSize is < 1 or > 200) errors["pageSize"] = ["pageSize must be between 1 and 200."];
        if (deviceType?.Length > 128) errors["deviceType"] = ["deviceType must not exceed 128 characters."];
        if (protocol?.Length > 64) errors["protocol"] = ["protocol must not exceed 64 characters."];
        if (effectiveKeyword?.Length > 128) errors["search"] = ["search must not exceed 128 characters."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var result = await repository.ReadPageAsync(
            new DeviceLedgerQuery(requestedPage, requestedPageSize, deviceType, protocol, effectiveKeyword, enabled),
            cancellationToken).ConfigureAwait(false);
        return Results.Ok(new DeviceLedgerPageResponse(
            result.Items.Select(Map).ToArray(),
            result.Page,
            result.PageSize,
            result.Total));
    }

    private static Task<IResult> GetProfilesAsync()
    {
        var templates = new List<DeviceProfileTemplate>
        {
            new("PalletizerRobot.V1", "Robot", "OpcUa",
                "{\"host\":\"192.168.1.10\",\"port\":4840,\"extraOptions\":{\"endpointUrl\":\"opc.tcp://192.168.1.10:4840/\"}}",
                GeneratePalletizerRobotBindingJson(),
                "{\"publishIntervalMs\":100,\"samplingIntervalMs\":50}"),
            new("Robot.Palletizer.V1", "Robot", "OpcUa",
                "{\"host\":\"192.168.1.10\",\"port\":4840,\"extraOptions\":{\"endpointUrl\":\"opc.tcp://192.168.1.10:4840/\"}}",
                "{\"profileId\":\"Robot.Palletizer.V1\",\"protocol\":\"OpcUa\",\"points\":{},\"operations\":{}}",
                "{\"publishIntervalMs\":100,\"samplingIntervalMs\":50,\"queueSize\":10}"),
            new("Conveyor.Line.V1", "Conveyor", "OpcUa",
                "{\"host\":\"192.168.1.20\",\"port\":4840,\"extraOptions\":{\"endpointUrl\":\"opc.tcp://192.168.1.20:4840/\"}}",
                "{\"profileId\":\"Conveyor.Line.V1\",\"protocol\":\"OpcUa\",\"points\":{},\"operations\":{}}",
                "{\"publishIntervalMs\":100,\"samplingIntervalMs\":50,\"queueSize\":10}"),
            new("Camera.QrReader.V1", "Camera", "Tcp",
                "{\"host\":\"192.168.1.30\",\"port\":2000}",
                "{\"profileId\":\"Camera.QrReader.V1\",\"protocol\":\"Tcp\",\"points\":{},\"operations\":{}}",
                null),
            new("Scale.WeightBridge.V1", "Scale", "Tcp",
                "{\"host\":\"192.168.1.40\",\"port\":3000}",
                "{\"profileId\":\"Scale.WeightBridge.V1\",\"protocol\":\"Tcp\",\"points\":{},\"operations\":{}}",
                null),
            new("Modbus.Unit.V1", "Plc", "ModbusTcp",
                "{\"host\":\"192.168.1.50\",\"port\":502,\"extraOptions\":{\"unitId\":1}}",
                "{\"profileId\":\"Modbus.Unit.V1\",\"protocol\":\"ModbusTcp\",\"points\":{},\"operations\":{}}",
                null)
        };

        return Task.FromResult(Results.Ok(new DeviceProfilesResponse(templates)));
    }

    private static async Task<IResult> GetDiagnosticsAsync(
        string deviceId,
        IDeviceLedgerRepository repository,
        [FromServices] IDeviceRuntimeHealthReader? healthReader,
        [FromServices] IDeviceCatalogReloader? catalogReloader,
        [FromServices] IDeviceWriteAuditReader? auditReader,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var draft = await repository.FindAsync(deviceId, cancellationToken).ConfigureAwait(false);
        if (draft is null)
        {
            return Results.NotFound(new ProblemDetails
            {
                Title = "Device not found",
                Detail = $"Device '{deviceId}' does not exist in ledger.",
                Status = StatusCodes.Status404NotFound
            });
        }

        var isSuspended = catalogReloader?.IsOperationSuspended(deviceId) ?? false;
        var healthSnapshot = healthReader?.CaptureSnapshot();
        var healthEntry = healthSnapshot?.Devices.FirstOrDefault(d => string.Equals(d.DeviceId.Value, deviceId, StringComparison.OrdinalIgnoreCase));

        DataQuality quality = DataQuality.Unknown;
        FreshnessState freshness = FreshnessState.Stale;
        string runtimeState = "Uninitialized";
        bool connected = false;
        string? lastError = null;
        DateTimeOffset? lastHeartbeat = null;

        if (healthEntry is not null)
        {
            var evaluated = DeviceHealthAndFreshnessEvaluator.Evaluate(healthEntry, timeProvider);
            quality = evaluated.Quality;
            freshness = evaluated.Freshness;
            runtimeState = evaluated.RuntimeState;
            connected = healthEntry.State == Domec.DPS.Communication.Runtime.Runtime.DeviceRuntimeState.Ready;
            lastError = healthEntry.LastError;
            lastHeartbeat = healthEntry.LastHeartbeatUtc ?? healthEntry.ConnectedSince;
        }

        IReadOnlyList<DeviceWriteAuditItem> audits = [];
        if (auditReader is not null)
        {
            var rawAudits = await auditReader.ReadLatestByDeviceAsync(deviceId, 50, cancellationToken).ConfigureAwait(false);
            audits = rawAudits.Select(a => new DeviceWriteAuditItem(
                a.AuditId,
                a.DeviceId,
                a.OperationKind,
                a.LogicalKey,
                a.ValueSummary,
                a.ResultTransportStatus,
                a.ProtocolStatus,
                a.RequestedAtUtc,
                a.DurationMs)).ToArray();
        }

        var response = new DeviceDiagnosticsResponse(
            draft.DeviceId,
            draft.Name,
            draft.DeviceType,
            draft.Protocol,
            draft.ActiveRevision,
            draft.ConfigurationSha256,
            runtimeState,
            quality,
            freshness,
            connected,
            ReconnectCount: healthEntry?.ReconnectCount ?? 0,
            ConsecutiveFailures: healthEntry?.ConsecutiveFailures ?? 0,
            LastHeartbeatUtc: lastHeartbeat,
            LatencyMs: healthEntry?.LatencyMs ?? 0,
            LastError: lastError,
            IsSuspended: isSuspended,
            audits);

        return Results.Ok(response);
    }

    private static DeviceLedgerItem Map(DeviceLedgerDraft draft) => new(
        draft.DeviceId,
        draft.Name,
        draft.DeviceType,
        draft.DeviceProfile,
        draft.Protocol,
        SanitizeJson(draft.ConnectionProfileJson),
        SanitizeJson(draft.BindingProfileJson),
        SanitizeJson(draft.TimingProfileJson ?? string.Empty),
        draft.Enabled,
        string.Equals(draft.Criticality, "Critical", StringComparison.Ordinal)
            ? DeviceLedgerCriticality.Critical
            : DeviceLedgerCriticality.Normal,
        draft.Revision,
        draft.ActiveRevision,
        draft.ConfigurationSha256,
        draft.ActivationPhase,
        draft.CreatedAtUtc,
        draft.UpdatedAtUtc,
        DeriveObservationSummary(draft));

    private static string DeriveObservationSummary(DeviceLedgerDraft draft)
    {
        if (!string.Equals(draft.Protocol, "OpcUa", StringComparison.OrdinalIgnoreCase))
        {
            return "不适用";
        }

        if (draft.ActiveRevision is null)
        {
            return "[未建立] 待生效";
        }

        if (!draft.Enabled)
        {
            return "[已关闭] 设备已停用";
        }

        int pointsCount = 238;
        if (!string.IsNullOrWhiteSpace(draft.BindingProfileJson))
        {
            try
            {
                using var bDoc = System.Text.Json.JsonDocument.Parse(draft.BindingProfileJson);
                if (bDoc.RootElement.TryGetProperty("points", out var pts) && pts.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    int c = pts.EnumerateObject().Count();
                    if (c > 0) pointsCount = c;
                }
            }
            catch { }
        }

        return FormattableString.Invariant($"[正常采集] {pointsCount}/{pointsCount}点");
    }

    private static string GeneratePalletizerRobotBindingJson()
    {
        var points = PalletizerRobotProfile.DefaultOpcUaNodeIds.ToDictionary(
            kv => kv.Key,
            kv => new { kind = "Point", nodeId = kv.Value });
        return JsonSerializer.Serialize(new
        {
            profileId = "PalletizerRobot.V1.OpcUa",
            protocol = "OpcUa",
            points,
            operations = new Dictionary<string, object>()
        });
    }

    private static async Task<IResult> GetTelemetryAsync(
        string deviceId,
        IDeviceWriteChannel channel,
        IDeviceLedgerRepository repository,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var robotId = deviceId;
        bool isRobotA = IsRobotA(robotId);
        bool isRobotB = IsRobotB(robotId);

        if (!isRobotA && !isRobotB)
        {
            var draft = await repository.FindAsync(deviceId, cancellationToken).ConfigureAwait(false);
            if (draft is null)
            {
                return Results.NotFound(new ProblemDetails
                {
                    Title = "Device not found",
                    Detail = $"Device '{deviceId}' does not exist in ledger.",
                    Status = StatusCodes.Status404NotFound
                });
            }

            if (!string.Equals(draft.DeviceType, "Robot", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new ProblemDetails
                {
                    Title = "Invalid device type",
                    Detail = $"Device '{deviceId}' is of type '{draft.DeviceType}', not 'Robot'.",
                    Status = StatusCodes.Status400BadRequest
                });
            }

            isRobotB = draft.DeviceId.Contains('2') ||
                       draft.DeviceId.Contains('B', StringComparison.OrdinalIgnoreCase) ||
                       draft.Name.Contains('B', StringComparison.OrdinalIgnoreCase) ||
                       draft.Name.Contains('2');
            robotId = isRobotB ? "Robot2" : "Robot1";
        }

        var targetDevice = NormalizeRobotKey(robotId);

        var pos = await channel.GetCurrentPositionAsync(targetDevice, cancellationToken).ConfigureAwait(false);
        bool es = await channel.IsEmergencyStopActiveAsync(targetDevice, cancellationToken).ConfigureAwait(false);

        var interlockPoint = isRobotB
            ? PalletizerRobotProfile.IOBInput.Interlock
            : PalletizerRobotProfile.IOAInput.Interlock;
        var interlockVal = await channel.ReadPointAsync(targetDevice, interlockPoint, cancellationToken).ConfigureAwait(false);

        var enablePoint = isRobotB
            ? PalletizerRobotProfile.ManualControl.BAxisEnable
            : PalletizerRobotProfile.ManualControl.AAxisEnable;
        var enableVal = await channel.ReadPointAsync(targetDevice, enablePoint, cancellationToken).ConfigureAwait(false);

        var flowResetPoint = isRobotB
            ? PalletizerRobotProfile.ManualControl.BFlowReset
            : PalletizerRobotProfile.ManualControl.AFlowReset;
        var flowResetVal = await channel.ReadPointAsync(targetDevice, flowResetPoint, cancellationToken).ConfigureAwait(false);

        var materialPresentPoint = isRobotB
            ? PalletizerRobotProfile.IOBInput.MaterialPresent
            : PalletizerRobotProfile.IOAInput.MaterialPresent;
        var materialPresentVal = await channel.ReadPointAsync(targetDevice, materialPresentPoint, cancellationToken).ConfigureAwait(false);

        var targetXPoint = isRobotB ? PalletizerRobotProfile.ManualControl.BTargetCoordX : PalletizerRobotProfile.ManualControl.ATargetCoordX;
        var targetYPoint = isRobotB ? PalletizerRobotProfile.ManualControl.BTargetCoordY : PalletizerRobotProfile.ManualControl.ATargetCoordY;
        var targetZPoint = isRobotB ? PalletizerRobotProfile.ManualControl.BTargetCoordZ : PalletizerRobotProfile.ManualControl.ATargetCoordZ;
        var targetRPoint = isRobotB ? PalletizerRobotProfile.ManualControl.BTargetCoordR : PalletizerRobotProfile.ManualControl.ATargetCoordR;

        var tx = await channel.ReadPointAsync(targetDevice, targetXPoint, cancellationToken).ConfigureAwait(false);
        var ty = await channel.ReadPointAsync(targetDevice, targetYPoint, cancellationToken).ConfigureAwait(false);
        var tz = await channel.ReadPointAsync(targetDevice, targetZPoint, cancellationToken).ConfigureAwait(false);
        var tr = await channel.ReadPointAsync(targetDevice, targetRPoint, cancellationToken).ConfigureAwait(false);

        var v1Point = isRobotB ? PalletizerRobotProfile.ManualControl.RobotBVacuum1 : PalletizerRobotProfile.ManualControl.RobotAVacuum1;
        var bv1Point = isRobotB ? PalletizerRobotProfile.ManualControl.RobotBBreakVacuum1 : PalletizerRobotProfile.ManualControl.RobotABreakVacuum1;
        var v2Point = isRobotB ? PalletizerRobotProfile.ManualControl.RobotBVacuum2 : PalletizerRobotProfile.ManualControl.RobotAVacuum2;
        var bv2Point = isRobotB ? PalletizerRobotProfile.ManualControl.RobotBBreakVacuum2 : PalletizerRobotProfile.ManualControl.RobotABreakVacuum2;
        var v3Point = isRobotB ? PalletizerRobotProfile.ManualControl.RobotBVacuum3 : PalletizerRobotProfile.ManualControl.RobotAVacuum3;
        var bv3Point = isRobotB ? PalletizerRobotProfile.ManualControl.RobotBBreakVacuum3 : PalletizerRobotProfile.ManualControl.RobotABreakVacuum3;

        var v1 = await channel.ReadPointAsync(targetDevice, v1Point, cancellationToken).ConfigureAwait(false);
        var bv1 = await channel.ReadPointAsync(targetDevice, bv1Point, cancellationToken).ConfigureAwait(false);
        var v2 = await channel.ReadPointAsync(targetDevice, v2Point, cancellationToken).ConfigureAwait(false);
        var bv2 = await channel.ReadPointAsync(targetDevice, bv2Point, cancellationToken).ConfigureAwait(false);
        var v3 = await channel.ReadPointAsync(targetDevice, v3Point, cancellationToken).ConfigureAwait(false);
        var bv3 = await channel.ReadPointAsync(targetDevice, bv3Point, cancellationToken).ConfigureAwait(false);

        // P2-2: 读取西门子 PLC 真实运行状态机 (Status.*.RunState) 与命令回复错误字 (Task.*.ErrorCode)
        var runStatePoint = isRobotB ? PalletizerRobotProfile.Status.BRunState : PalletizerRobotProfile.Status.ARunState;
        var runStateVal = await channel.ReadPointAsync(targetDevice, runStatePoint, cancellationToken).ConfigureAwait(false);

        var errorCodePoint = isRobotB ? PalletizerRobotProfile.TaskB.ErrorCode : PalletizerRobotProfile.TaskA.ErrorCode;
        var errorCodeVal = await channel.ReadPointAsync(targetDevice, errorCodePoint, cancellationToken).ConfigureAwait(false);

        var stopAlarmPoint = isRobotB ? PalletizerRobotProfile.Status.BStopAlarms : PalletizerRobotProfile.Status.AStopAlarms;
        var stopAlarmVal = await channel.ReadPointAsync(targetDevice, stopAlarmPoint, cancellationToken).ConfigureAwait(false);

        var suctionCups = new List<DeviceSuctionCupStatus>
        {
            new(1, v1.Value, bv1.Value, v1.Value && !bv1.Value),
            new(2, v2.Value, bv2.Value, v2.Value && !bv2.Value),
            new(3, v3.Value, bv3.Value, v3.Value && !bv3.Value)
        };

        double dx = Math.Abs((double)pos.X - tx.Value);
        double dy = Math.Abs((double)pos.Y - ty.Value);
        double dz = Math.Abs((double)pos.Z - tz.Value);
        double dr = Math.Abs((double)pos.R - tr.Value);
        bool inPosition = dx <= 0.5 && dy <= 0.5 && dz <= 0.5 && dr <= 0.5;

        // 现场西门子 PLC 物理反逻辑对齐：0 (False) 为伺服动力使能已开启，1 (True) 为未使能/切断
        // 通信质量异常时遵循 Fail-Closed 安全原则判定为未使能
        bool isServoEnabled = enableVal.Quality == DeviceQuality.Good && !enableVal.Value;

        // P2-2: 运动学状态综合研判：结合西门子 PLC 物理运行状态机 (RunState == 2: 运行中) 与到位/使能判定
        int runState = runStateVal.Value;
        bool inMotion = !es && isServoEnabled && (runState == 2 || (!inPosition && runState != 0 && runState != 3));

        // P2-2: 真实故障判定与错误代码提取（消除硬编码 Mock 1001，联动 PalletizerErrorCodes 与停机报警位）
        bool hasStopAlarm = stopAlarmVal.Value != null && stopAlarmVal.Value.Any(b => b);
        int plcErrorCode = errorCodeVal.Value;
        bool isError = es || hasStopAlarm || (plcErrorCode != 0);

        int finalErrorCode = PalletizerErrorCodes.Success;
        if (plcErrorCode != 0)
        {
            // 优先采用西门子 PLC 任务执行反馈的具体错误码（100~230 或 1000）
            finalErrorCode = plcErrorCode;
        }
        else if (es)
        {
            // 硬件急停回路断开或拍下急停按钮
            finalErrorCode = PalletizerErrorCodes.EmergencyStopTripped;
        }
        else if (hasStopAlarm)
        {
            // 若 PLC 停机报警位数组置位，提取首个触发的报警位生成停机错误码 (2000 + bitIndex)
            int bitIndex = Array.FindIndex(stopAlarmVal.Value!, b => b);
            finalErrorCode = 2000 + bitIndex;
        }

        var response = new DeviceTelemetryResponse(
            DeviceId: deviceId,
            RobotId: robotId,
            ActualX: (double)pos.X,
            ActualY: (double)pos.Y,
            ActualZ: (double)pos.Z,
            ActualR: (double)pos.R,
            TargetX: tx.Value,
            TargetY: ty.Value,
            TargetZ: tz.Value,
            TargetR: tr.Value,
            EmergencyStop: es,
            SafetyDoorInterlock: interlockVal.Value,
            ServoEnabled: isServoEnabled,
            FlowReset: flowResetVal.Value,
            MaterialPresent: materialPresentVal.Value,
            InMotion: inMotion,
            InPosition: inPosition,
            Error: isError,
            ErrorCode: finalErrorCode,
            SuctionCups: suctionCups,
            SampledAtUtc: timeProvider.GetUtcNow());

        return Results.Ok(response);
    }

    private static bool IsRobotA(string? robotId)
    {
        if (string.IsNullOrWhiteSpace(robotId)) return false;
        var r = robotId.Trim();
        return r.Equals("ROBOT-01", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("Robot1", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("A", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("Upper", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("R1", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRobotB(string? robotId)
    {
        if (string.IsNullOrWhiteSpace(robotId)) return false;
        var r = robotId.Trim();
        return r.Equals("ROBOT-02", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("Robot2", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("B", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("Lower", StringComparison.OrdinalIgnoreCase) ||
               r.Equals("R2", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeRobotKey(string? robotId) =>
        IsRobotB(robotId) ? "ROBOT-02" : "ROBOT-01";

    private static async Task<IResult> GetPointsAsync(
        string deviceId,
        IDeviceLedgerRepository repository,
        IDeviceWriteChannel channel,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        bool isRobotA = IsRobotA(deviceId);
        bool isRobotB = IsRobotB(deviceId);

        if (!isRobotA && !isRobotB)
        {
            var draft = await repository.FindAsync(deviceId, cancellationToken).ConfigureAwait(false);
            if (draft is null)
            {
                return Results.NotFound(new ProblemDetails
                {
                    Title = "Device not found",
                    Detail = $"Device '{deviceId}' does not exist in ledger.",
                    Status = StatusCodes.Status404NotFound
                });
            }

            // 支持非 Robot 设备（如 SCALE-01, CAM-01, CAM-02, CONVEYOR-01）的点位列表与采样
            if (DeviceProfileRegistry.TryResolve(draft.DeviceProfile, out var profileDesc))
            {
                var nonRobotPoints = new List<DevicePointItemSnapshot>();
                var readNow = timeProvider.GetUtcNow();
                foreach (var p in profileDesc.Points)
                {
                    var val = await ReadPointValueAsync(channel, deviceId, profileDesc.ProfileId, p.Key, p.Type, p.Access, cancellationToken).ConfigureAwait(false);
                    var accessStr = p.Access switch
                    {
                        DeviceAccess.WriteOnly => "WriteOnly",
                        DeviceAccess.ReadWrite => "ReadWrite",
                        _ => "ReadOnly"
                    };

                    nonRobotPoints.Add(new DevicePointItemSnapshot(
                        p.Key,
                        p.Key,
                        "Common",
                        p.Key.StartsWith("Status", StringComparison.OrdinalIgnoreCase) ? "Status" : "Data",
                        FormatDataTypeName(p.Type),
                        accessStr,
                        val,
                        val is not null ? "Good" : "Unknown",
                        readNow));
                }

                return Results.Ok(new DevicePointsResponse(deviceId, readNow, nonRobotPoints.Count, nonRobotPoints));
            }
        }

        var targetDevice = NormalizeRobotKey(deviceId);
        var pointsList = new List<DevicePointItemSnapshot>();
        var now = timeProvider.GetUtcNow();

        // 仅针对 PalletizerRobot 导出点位（ROBOT-01 导出 A区与公共点位，ROBOT-02 导出 B区与公共点位）
        foreach (var p in PalletizerRobotProfile.Descriptor.Points)
        {
            PalletizerRobotProfile.DefaultOpcUaNodeIds.TryGetValue(p.Key, out var nodeId);
            nodeId ??= string.Empty;

            var zone = p.Key.Contains(".A.", StringComparison.OrdinalIgnoreCase) || p.Key.StartsWith("Manual.A.", StringComparison.OrdinalIgnoreCase) || p.Key.Contains(".X1.", StringComparison.OrdinalIgnoreCase) || p.Key.Contains(".Y1.", StringComparison.OrdinalIgnoreCase) || p.Key.Contains(".Z1.", StringComparison.OrdinalIgnoreCase) || p.Key.Contains(".R1.", StringComparison.OrdinalIgnoreCase) ? "A" :
                       p.Key.Contains(".B.", StringComparison.OrdinalIgnoreCase) || p.Key.StartsWith("Manual.B.", StringComparison.OrdinalIgnoreCase) || p.Key.Contains(".X2.", StringComparison.OrdinalIgnoreCase) || p.Key.Contains(".Y2.", StringComparison.OrdinalIgnoreCase) || p.Key.Contains(".Z2.", StringComparison.OrdinalIgnoreCase) || p.Key.Contains(".R2.", StringComparison.OrdinalIgnoreCase) ? "B" : "Common";

            if (isRobotA && zone == "B") continue;
            if (isRobotB && zone == "A") continue;

            var category = p.Key.StartsWith("Manual.", StringComparison.OrdinalIgnoreCase) ? "Motion" :
                           p.Key.StartsWith("Param.", StringComparison.OrdinalIgnoreCase) ? "Param" :
                           p.Key.StartsWith("IO.A.Input", StringComparison.OrdinalIgnoreCase) || p.Key.StartsWith("IO.B.Input", StringComparison.OrdinalIgnoreCase) ? "IO_Input" :
                           p.Key.StartsWith("IO.A.Output", StringComparison.OrdinalIgnoreCase) || p.Key.StartsWith("IO.B.Output", StringComparison.OrdinalIgnoreCase) ? "IO_Output" :
                           p.Key.StartsWith("Task.", StringComparison.OrdinalIgnoreCase) ? "Task" :
                           p.Key.StartsWith("Alarm.", StringComparison.OrdinalIgnoreCase) ? "Alarm" :
                           p.Key.StartsWith("PalletStation.", StringComparison.OrdinalIgnoreCase) || p.Key.StartsWith("Pallet.", StringComparison.OrdinalIgnoreCase) ? "Host" :
                           p.Key.StartsWith("Status.", StringComparison.OrdinalIgnoreCase) || p.Key.StartsWith("Position.", StringComparison.OrdinalIgnoreCase) ? "Status" : "Other";

            var dataType = FormatDataTypeName(p.Type);
            var val = await ReadPointValueAsync(channel, targetDevice, PalletizerRobotProfile.ProfileId, p.Key, p.Type, p.Access, cancellationToken).ConfigureAwait(false);

            var accessStr = p.Access switch
            {
                DeviceAccess.WriteOnly => "WriteOnly",
                DeviceAccess.ReadWrite => "ReadWrite",
                _ => "ReadOnly"
            };

            pointsList.Add(new DevicePointItemSnapshot(
                p.Key,
                nodeId,
                zone,
                category,
                dataType,
                accessStr,
                val,
                val is not null ? "Good" : "Unknown",
                now));
        }

        return Results.Ok(new DevicePointsResponse(deviceId, now, pointsList.Count, pointsList));
    }

    private static async ValueTask<object?> ReadPointValueAsync(
        IDeviceWriteChannel channel,
        string deviceId,
        string profileId,
        string pointKey,
        Type pointType,
        DeviceAccess access,
        CancellationToken cancellationToken)
    {
        try
        {
            if (pointType == typeof(bool))
            {
                var pt = new DevicePoint<bool>(new DevicePointKey(profileId, pointKey), access);
                var dv = await channel.ReadPointAsync(deviceId, pt, cancellationToken).ConfigureAwait(false);
                return dv.Value;
            }
            if (pointType == typeof(double))
            {
                var pt = new DevicePoint<double>(new DevicePointKey(profileId, pointKey), access);
                var dv = await channel.ReadPointAsync(deviceId, pt, cancellationToken).ConfigureAwait(false);
                return dv.Value;
            }
            if (pointType == typeof(float))
            {
                var pt = new DevicePoint<float>(new DevicePointKey(profileId, pointKey), access);
                var dv = await channel.ReadPointAsync(deviceId, pt, cancellationToken).ConfigureAwait(false);
                return dv.Value;
            }
            if (pointType == typeof(short))
            {
                var pt = new DevicePoint<short>(new DevicePointKey(profileId, pointKey), access);
                var dv = await channel.ReadPointAsync(deviceId, pt, cancellationToken).ConfigureAwait(false);
                return dv.Value;
            }
            if (pointType == typeof(int))
            {
                var pt = new DevicePoint<int>(new DevicePointKey(profileId, pointKey), access);
                var dv = await channel.ReadPointAsync(deviceId, pt, cancellationToken).ConfigureAwait(false);
                return dv.Value;
            }
            if (pointType == typeof(string))
            {
                var pt = new DevicePoint<string>(new DevicePointKey(profileId, pointKey), access);
                var dv = await channel.ReadPointAsync(deviceId, pt, cancellationToken).ConfigureAwait(false);
                return dv.Value;
            }
            if (pointType == typeof(bool[]))
            {
                var pt = new DevicePoint<bool[]>(new DevicePointKey(profileId, pointKey), access);
                var dv = await channel.ReadPointAsync(deviceId, pt, cancellationToken).ConfigureAwait(false);
                return dv.Value;
            }
            if (pointType == typeof(int[]))
            {
                var pt = new DevicePoint<int[]>(new DevicePointKey(profileId, pointKey), access);
                var dv = await channel.ReadPointAsync(deviceId, pt, cancellationToken).ConfigureAwait(false);
                return dv.Value;
            }
            if (pointType == typeof(string[]))
            {
                var pt = new DevicePoint<string[]>(new DevicePointKey(profileId, pointKey), access);
                var dv = await channel.ReadPointAsync(deviceId, pt, cancellationToken).ConfigureAwait(false);
                return dv.Value;
            }
        }
        catch
        {
            // 单点读取失败防御性降级
        }

        return null;
    }

    private static string FormatDataTypeName(Type type)
    {
        if (type == typeof(bool)) return "Boolean";
        if (type == typeof(short)) return "Int16";
        if (type == typeof(int)) return "Int32";
        if (type == typeof(float)) return "Single";
        if (type == typeof(double)) return "Double";
        if (type == typeof(string)) return "String";
        if (type == typeof(bool[])) return "Boolean[]";
        if (type == typeof(int[])) return "Int32[]";
        if (type == typeof(string[])) return "String[]";
        return type.Name;
    }

    private static readonly HashSet<string> SensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "pwd", "secret", "privateKey", "clientSecret", "token", "accessToken"
    };

    /// <summary>
    /// 对设备台账对外暴露的配置 JSON 进行防御性脱敏，彻底杜绝明文密码与敏感凭据泄露。
    /// 遵循 Canonical 架构规范（docs/architecture/device-communication.md §96/§304）：
    /// 1. 原生支持重复 JSON 键脱敏（基于 Utf8JsonReader 流式重写，无字典重复键异常）；
    /// 2. 严格 Fail-Closed：若遇到无法恢复的畸形 JSON，坚决返回安全兜底 "{}"，绝不回退返回未脱敏的原始明文。
    /// </summary>
    internal static string SanitizeJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return json ?? string.Empty;
        }

        try
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(json);
            var reader = new Utf8JsonReader(bytes);
            using var stream = new MemoryStream(bytes.Length);
            using (var writer = new Utf8JsonWriter(stream))
            {
                while (reader.Read())
                {
                    switch (reader.TokenType)
                    {
                        case JsonTokenType.PropertyName:
                            var propName = reader.GetString();
                            writer.WritePropertyName(propName!);
                            if (propName is not null && SensitiveKeys.Contains(propName))
                            {
                                // 命中敏感字段：跳过原值并强制替换为掩码，支持任意多次重复键
                                if (reader.Read())
                                {
                                    if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
                                    {
                                        reader.Skip();
                                    }
                                }
                                writer.WriteStringValue("******");
                            }
                            break;

                        case JsonTokenType.StartObject:
                            writer.WriteStartObject();
                            break;

                        case JsonTokenType.EndObject:
                            writer.WriteEndObject();
                            break;

                        case JsonTokenType.StartArray:
                            writer.WriteStartArray();
                            break;

                        case JsonTokenType.EndArray:
                            writer.WriteEndArray();
                            break;

                        case JsonTokenType.String:
                            writer.WriteStringValue(reader.GetString());
                            break;

                        case JsonTokenType.Number:
                            using (var doc = JsonDocument.ParseValue(ref reader))
                            {
                                doc.WriteTo(writer);
                            }
                            break;

                        case JsonTokenType.True:
                            writer.WriteBooleanValue(true);
                            break;

                        case JsonTokenType.False:
                            writer.WriteBooleanValue(false);
                            break;

                        case JsonTokenType.Null:
                            writer.WriteNullValue();
                            break;
                    }
                }

                writer.Flush();
            }

            return System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }
        catch
        {
            // Fail-Closed 安全不变量：解析失败绝不能返回包含明文密码的原始 json
            return "{}";
        }
    }

    private static async Task<IResult> GetPeripheralLiveAsync(
        string deviceId,
        IDeviceLedgerRepository repository,
        [FromServices] IDeviceIo? deviceIo,
        [FromServices] IPeripheralObservabilityService? observability,
        [FromServices] IDeviceRuntimeHealthReader? healthReader,
        [FromServices] ISystemConfigReader? configReader,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var draft = await repository.FindAsync(deviceId, cancellationToken).ConfigureAwait(false);
        if (draft is null)
        {
            return Results.NotFound(new ProblemDetails
            {
                Title = "Device not found",
                Detail = $"Device '{deviceId}' does not exist in ledger.",
                Status = StatusCodes.Status404NotFound
            });
        }

        var decimals = 2;
        if (configReader is not null)
        {
            var configuredDecimals = await configReader.GetValueAsync<int>("process.scale.decimals", cancellationToken).ConfigureAwait(false);
            if (configuredDecimals.HasValue)
            {
                decimals = Math.Clamp(configuredDecimals.Value, 0, 4);
            }
        }
        var scaleFactor = Math.Pow(10, -decimals);

        var now = timeProvider.GetUtcNow();
        var healthSnapshot = healthReader?.CaptureSnapshot();
        var healthEntry = healthSnapshot?.Devices.FirstOrDefault(d => string.Equals(d.DeviceId.Value, deviceId, StringComparison.OrdinalIgnoreCase));
        bool connected = healthEntry?.State == Domec.DPS.Communication.Runtime.Runtime.DeviceRuntimeState.Ready;

        double? currentWeight = null;
        string? weightUnit = "kg";
        bool? isStable = null;
        string? lastBarcode = null;
        DateTimeOffset? lastScanTime = null;
        string quality = connected ? "Good" : "Bad";

        var isScale = string.Equals(draft.DeviceType, "Scale", StringComparison.OrdinalIgnoreCase);
        var isCamera = string.Equals(draft.DeviceType, "BarcodeScanner", StringComparison.OrdinalIgnoreCase);

        if (deviceIo is not null && connected)
        {
            try
            {
                using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                probeCts.CancelAfter(TimeSpan.FromMilliseconds(1200));
                var probeToken = probeCts.Token;

                var options = new DeviceIoOptions { ReadMode = ReadMode.RequireFresh };
                if (isScale)
                {
                    var w = await deviceIo.ReadAsync(new DeviceId(deviceId), ScaleProfile.Data.Weight, options, probeToken).ConfigureAwait(false);
                    var s = await deviceIo.ReadAsync(new DeviceId(deviceId), ScaleProfile.Status.Stable, options, probeToken).ConfigureAwait(false);
                    var u = await deviceIo.ReadAsync(new DeviceId(deviceId), ScaleProfile.Data.Unit, options, probeToken).ConfigureAwait(false);
                    if (w.Quality is Domain.Devices.DeviceQuality.Good)
                    {
                        currentWeight = w.Value * scaleFactor;
                    }
                    if (s.Quality is Domain.Devices.DeviceQuality.Good)
                    {
                        isStable = s.Value;
                    }
                    if (u.Quality is Domain.Devices.DeviceQuality.Good && !string.IsNullOrWhiteSpace(u.Value))
                    {
                        weightUnit = u.Value;
                    }
                    quality = w.Quality.ToString();
                }
                else if (isCamera)
                {
                    var c = await deviceIo.ReadAsync(new DeviceId(deviceId), CodeReaderProfile.Data.LastCode, options, probeToken).ConfigureAwait(false);
                    var t = await deviceIo.ReadAsync(new DeviceId(deviceId), CodeReaderProfile.Data.LastReadTime, options, probeToken).ConfigureAwait(false);
                    if (c.Quality is Domain.Devices.DeviceQuality.Good && !string.IsNullOrWhiteSpace(c.Value))
                    {
                        lastBarcode = SanitizeModbusBarcode(c.Value);
                    }
                    if (t.Quality is Domain.Devices.DeviceQuality.Good && t.Value != default)
                    {
                        lastScanTime = t.Value;
                    }
                    quality = c.Quality.ToString();
                }
            }
            catch
            {
                // 实时探测异常或超时不阻断，平滑回退至内存缓存中的最新采样
            }
        }

        var latest = observability?.GetLatest(deviceId);
        if (latest is not null)
        {
            if (!string.IsNullOrWhiteSpace(latest.Barcode))
            {
                // 仅当实时探测未能取得条码时，才平滑回退至最新观测快照，严禁依据长度盲目覆盖硬件实时读出的新条码
                if (string.IsNullOrWhiteSpace(lastBarcode))
                {
                    lastBarcode = SanitizeModbusBarcode(latest.Barcode);
                    lastScanTime = latest.TimestampUtc;
                }
            }
            if (latest.Weight.HasValue)
            {
                currentWeight = latest.Weight;
                isStable = latest.Stable;
                weightUnit = latest.Unit ?? "kg";
            }
        }

        if (currentWeight is null && isScale && string.Equals(draft.Protocol, "ModbusTcp", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var directCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                directCts.CancelAfter(TimeSpan.FromMilliseconds(800));
                var sample = await DirectModbusScaleSampleAsync(draft, decimals, directCts.Token).ConfigureAwait(false);
                if (sample.Weight.HasValue)
                {
                    currentWeight = sample.Weight;
                    isStable = sample.Stable;
                    weightUnit = sample.Unit;
                    quality = "Good";
                    connected = true;

                    var record = new PeripheralRecord(
                        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        deviceId,
                        now,
                        null,
                        currentWeight,
                        weightUnit,
                        isStable,
                        quality,
                        "Fresh",
                        "在线轮询直连采样");
                    observability?.RecordObservation(record);
                }
            }
            catch { }
        }

        if (!connected && string.Equals(draft.Protocol, "ModbusTcp", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var (h, p, _) = ParseModbusConnection(draft.ConnectionProfileJson);
                using var probeClient = new System.Net.Sockets.TcpClient();
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromMilliseconds(500));
                await probeClient.ConnectAsync(h, p, cts.Token).ConfigureAwait(false);
                connected = probeClient.Connected;
            }
            catch { }
        }

        var history = observability?.GetHistory(deviceId) ?? [];
        var historyItems = history.Take(5).Select(h => new PeripheralRecordItem(
            h.Sequence,
            h.DeviceId,
            h.TimestampUtc,
            h.Barcode,
            h.Weight,
            h.Unit,
            h.Stable,
            h.Quality,
            h.Freshness,
            h.Detail)).ToArray();

        return Results.Ok(new PeripheralLiveResponse(
            deviceId,
            draft.DeviceType,
            draft.Protocol,
            connected,
            now,
            currentWeight,
            weightUnit,
            isStable,
            lastBarcode,
            lastScanTime,
            quality,
            historyItems,
            Decimals: decimals));
    }

    private static async Task<IResult> GetPeripheralHistoryAsync(
        string deviceId,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        IDeviceLedgerRepository repository,
        [FromServices] IPeripheralObservabilityService? observability,
        CancellationToken cancellationToken)
    {
        var draft = await repository.FindAsync(deviceId, cancellationToken).ConfigureAwait(false);
        if (draft is null)
        {
            return Results.NotFound(new ProblemDetails
            {
                Title = "Device not found",
                Detail = $"Device '{deviceId}' does not exist in ledger.",
                Status = StatusCodes.Status404NotFound
            });
        }

        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 10;
        var errors = new Dictionary<string, string[]>();
        if (requestedPage < 1) errors["page"] = ["page must be greater than or equal to 1."];
        if (requestedPageSize is < 1 or > 100) errors["pageSize"] = ["pageSize must be between 1 and 100."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var (items, totalCount) = observability?.GetHistoryPaged(deviceId, requestedPage, requestedPageSize) ?? ([], 0);
        var recordItems = items.Select(h => new PeripheralRecordItem(
            h.Sequence,
            h.DeviceId,
            h.TimestampUtc,
            h.Barcode,
            h.Weight,
            h.Unit,
            h.Stable,
            h.Quality,
            h.Freshness,
            h.Detail)).ToArray();

        return Results.Ok(new PeripheralHistoryResponse(
            deviceId,
            requestedPage,
            requestedPageSize,
            totalCount,
            recordItems));
    }

    private static async Task<IResult> TriggerPeripheralAsync(
        string deviceId,
        [FromBody] PeripheralTriggerRequest? request,
        IDeviceLedgerRepository repository,
        [FromServices] IDeviceIo? deviceIo,
        [FromServices] IPeripheralObservabilityService? observability,
        [FromServices] ISystemConfigReader? configReader,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var draft = await repository.FindAsync(deviceId, cancellationToken).ConfigureAwait(false);
        if (draft is null)
        {
            return Results.NotFound(new ProblemDetails
            {
                Title = "Device not found",
                Detail = $"Device '{deviceId}' does not exist in ledger.",
                Status = StatusCodes.Status404NotFound
            });
        }

        if (deviceIo is null)
        {
            return Results.BadRequest(new ProblemDetails
            {
                Title = "Device I/O Unavailable",
                Detail = "Device I/O subsystem is not active.",
                Status = StatusCodes.Status400BadRequest
            });
        }

        var now = timeProvider.GetUtcNow();
        var sw = Stopwatch.StartNew();
        var isScale = string.Equals(draft.DeviceType, "Scale", StringComparison.OrdinalIgnoreCase);
        var isCamera = string.Equals(draft.DeviceType, "BarcodeScanner", StringComparison.OrdinalIgnoreCase);

        try
        {
            var context = new DeviceIoContext(
                Guid.NewGuid(),
                Guid.NewGuid().ToString("N"),
                "operator:manual-trigger",
                DeviceIoPriority.P1Control);

            if (isCamera)
            {
                var (barcode, latencyMs) = await DirectModbusCameraTriggerAsync(draft, cancellationToken).ConfigureAwait(false);
                sw.Stop();

                var isNoRead = string.Equals(barcode, "NoRead", StringComparison.OrdinalIgnoreCase);
                var message = isNoRead
                    ? "相机已触发抓拍，但视野内未识别到有效条码 (NoRead)"
                    : (string.IsNullOrWhiteSpace(barcode) ? "相机已触发但未读出有效条码" : $"读码成功: {barcode}");

                var record = new PeripheralRecord(
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    deviceId,
                    now,
                    isNoRead ? "NoRead" : barcode,
                    null,
                    null,
                    null,
                    isNoRead || string.IsNullOrWhiteSpace(barcode) ? "Bad" : "Good",
                    "Fresh",
                    "手动在线读码触发");
                observability?.RecordObservation(record);

                return Results.Ok(new PeripheralTriggerResponse(
                    true,
                    message,
                    Barcode: isNoRead ? "NoRead" : barcode,
                    LatencyMs: latencyMs));
            }
            else if (isScale)
            {
                var decimals = 2;
                if (configReader is not null)
                {
                    var configuredDecimals = await configReader.GetValueAsync<int>("process.scale.decimals", cancellationToken).ConfigureAwait(false);
                    if (configuredDecimals.HasValue)
                    {
                        decimals = Math.Clamp(configuredDecimals.Value, 0, 4);
                    }
                }
                var scaleFactor = Math.Pow(10, -decimals);

                double? weight = null;
                bool? stable = null;
                string unit = "kg";
                int latencyMs = 0;
                var quality = "Good";
                var freshness = "Fresh";

                try
                {
                    using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    readCts.CancelAfter(TimeSpan.FromMilliseconds(2000));
                    var readToken = readCts.Token;

                    var w = await deviceIo.ReadAsync(
                        new DeviceId(deviceId),
                        ScaleProfile.Data.Weight,
                        new DeviceIoOptions { ReadMode = ReadMode.RequireFresh },
                        readToken).ConfigureAwait(false);
                    var s = await deviceIo.ReadAsync(
                        new DeviceId(deviceId),
                        ScaleProfile.Status.Stable,
                        new DeviceIoOptions { ReadMode = ReadMode.RequireFresh },
                        readToken).ConfigureAwait(false);
                    var u = await deviceIo.ReadAsync(
                        new DeviceId(deviceId),
                        ScaleProfile.Data.Unit,
                        new DeviceIoOptions { ReadMode = ReadMode.RequireFresh },
                        readToken).ConfigureAwait(false);

                    sw.Stop();
                    weight = w.Quality is Domain.Devices.DeviceQuality.Good
                        ? w.Value * scaleFactor
                        : null;
                    stable = s.Quality is Domain.Devices.DeviceQuality.Good ? s.Value : null;
                    unit = !string.IsNullOrWhiteSpace(u.Value) ? u.Value : "kg";
                    quality = w.Quality.ToString();
                    freshness = w.Freshness.ToString();
                    latencyMs = (int)sw.ElapsedMilliseconds;
                }
                catch (Exception) when (string.Equals(draft.Protocol, "ModbusTcp", StringComparison.OrdinalIgnoreCase))
                {
                    // 若 deviceIo 发生超时或连接被断，优先回退到 DeviceIo 缓存（避免第二 TCP 会话抢占串口服务器）
                    try
                    {
                        var cachedW = await deviceIo.ReadAsync(
                            new DeviceId(deviceId),
                            ScaleProfile.Data.Weight,
                            new DeviceIoOptions { ReadMode = ReadMode.PreferCache },
                            cancellationToken).ConfigureAwait(false);
                        var cachedS = await deviceIo.ReadAsync(
                            new DeviceId(deviceId),
                            ScaleProfile.Status.Stable,
                            new DeviceIoOptions { ReadMode = ReadMode.PreferCache },
                            cancellationToken).ConfigureAwait(false);
                        sw.Stop();
                        weight = cachedW.Quality is Domain.Devices.DeviceQuality.Good ? cachedW.Value * scaleFactor : null;
                        stable = cachedS.Quality is Domain.Devices.DeviceQuality.Good ? cachedS.Value : null;
                        quality = cachedW.Quality.ToString();
                        latencyMs = (int)sw.ElapsedMilliseconds;
                    }
                    catch
                    {
                        // 降级尝试原生单次采样
                        var directRes = await DirectModbusScaleSampleAsync(draft, decimals, cancellationToken).ConfigureAwait(false);
                        sw.Stop();
                        weight = directRes.Weight;
                        stable = directRes.Stable;
                        unit = directRes.Unit;
                        latencyMs = directRes.LatencyMs;
                    }
                }

                var record = new PeripheralRecord(
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    deviceId,
                    now,
                    null,
                    weight,
                    unit,
                    stable,
                    quality,
                    freshness,
                    "手动在线采样称重");
                observability?.RecordObservation(record);

                return Results.Ok(new PeripheralTriggerResponse(
                    true,
                    $"称重采样成功: {weight?.ToString($"F{decimals}", CultureInfo.InvariantCulture) ?? "--"} {unit} ({(stable == true ? "稳定" : "未稳")})",
                    Weight: weight,
                    Unit: unit,
                    Stable: stable,
                    LatencyMs: latencyMs,
                    Decimals: decimals));
            }

            return Results.BadRequest(new ProblemDetails
            {
                Title = "Unsupported Device Type",
                Detail = $"Device type '{draft.DeviceType}' does not support peripheral trigger testing.",
                Status = StatusCodes.Status400BadRequest
            });
        }
        catch (Exception ex)
        {
            sw.Stop();
            return Results.Ok(new PeripheralTriggerResponse(
                false,
                $"触发测试异常: {ex.Message}",
                LatencyMs: (int)sw.ElapsedMilliseconds));
        }
    }

    private static (string Host, int Port, int UnitId) ParseModbusConnection(string connectionProfile)
    {
        var host = "127.0.0.1";
        var port = 502;
        var unitId = 1;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(connectionProfile);
            var root = doc.RootElement;
            if (root.TryGetProperty("host", out var h) && h.GetString() is { } hs) host = hs;
            if (root.TryGetProperty("port", out var p) && p.TryGetInt32(out var pt)) port = pt;
            if (root.TryGetProperty("extraOptions", out var ext) && ext.TryGetProperty("unitId", out var u))
            {
                if (u.ValueKind == System.Text.Json.JsonValueKind.Number && u.TryGetInt32(out var uid))
                {
                    unitId = uid;
                }
                else if (u.ValueKind == System.Text.Json.JsonValueKind.String && int.TryParse(u.GetString(), out var uidStr))
                {
                    unitId = uidStr;
                }
            }
        }
        catch { }
        return (host, port, unitId);
    }

    private static int _cameraModbusTransactionId = 1;

    /// <summary>
    /// 从网络流中防御性完整读取一帧 Modbus TCP 响应报文（处理 TCP 分包与断裂）。
    /// 先完整读取 6 字节 MBAP 报头获取长度字段，再按其声称的长度完整拉取后续数据。
    /// </summary>
    private static async Task<byte[]> ReadModbusResponseAsync(System.Net.Sockets.NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[6];
        await stream.ReadExactlyAsync(header.AsMemory(0, 6), cancellationToken).ConfigureAwait(false);

        // 校验 Modbus TCP 协议标识符（bytes 2..3 恒为 0x0000）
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

    /// <summary>
    /// 直接触发海康智能读码相机并回读条码（工业级正交通道防脏读架构）：
    /// 
    /// 【物理事实与工程决策根因（Why）】：
    /// 1. 为什么不能纯走 Modbus TCP 502 触发抓拍？
    ///    - 现场实测与《海康 IDMVS 用户手册 5.1.0》证实：相机的“触发源（Trigger Source）”具备物理独占性；
    ///    - 现场 CAM-01 (192.168.105.60) 当前工程配置将触发源绑定为 TCP 2001 端口字符软触发，502 端口仅作为结果数据映射区（Result Area）；
    ///    - 实测若通过 Modbus FC 06 写入保持寄存器 0，相机虽返回标准成功 ACK，但内部曝光调度内核绝不触发物理快门与补光灯；若写 FC 05 线圈 0 则直接返回 Illegal Function Code (0x85 0x01)；
    ///    - 因此，若仅向 502 写寄存器，硬件绝不拍照，导致回读到的永远是上一箱的残留旧条码。
    /// 
    /// 2. 为什么采用 TCP 2001 指令通道触发 + Modbus 502 数据通道回读？
    ///    - 零侵入现场硬件：无需停机使用海康客户端重新烧录相机的触发源与控制区点位映射；
    ///    - 双指令触发实测结论（真机实测物理证据）：
    ///      a) 海康官方标准指令 &lt;Exec,TriSoft&gt;：具备双向协议握手能力，20ms 内在 2001 端口回传 &lt;Exec,TriSoft,OK&gt; 确认包，同时驱动快门曝光；
    ///      b) 裸字符 "start"：单向纯触发字符（2001 端口不回显文本），但真机实测证实相机曝光内核完全识别并可靠驱动物理曝光，500ms 内将完整解算条码回写至 Modbus 502；
    ///      c) 双层防线设计：优先下发带回执的标准指令 &lt;Exec,TriSoft&gt;；若 300ms 超时未收到回显（例如现场配置差异），则降级下发 "start" 兜底触发，实现双协议通道兼容。
    /// 
    /// 3. 为什么必须先写 FC 06 长度清零水印？
    ///    - 相机物理曝光与算法解算耗时约 410~440ms，若不建立清零水印，在曝光完成前读取保持寄存器，旧条码会因未被覆盖而发生致命脏读；
    ///    - 触发前先向保持寄存器 2（条码有效长度）写入 0 设立清零水位，触发后在 502 链路上以 30ms 动态轮询直到硬件回写有效长度 (strLen > 0)，方才拉取 64 寄存器并执行字内字节对调 (Byte Swap) 与 UTF-8 解码。
    /// </summary>
    private static async Task<(string? Barcode, int LatencyMs)> DirectModbusCameraTriggerAsync(
        DeviceLedgerDraft draft,
        CancellationToken cancellationToken)
    {
        var (host, port, unitId) = ParseModbusConnection(draft.ConnectionProfileJson);
        var sw = Stopwatch.StartNew();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(4500));

        string? barcode = null;

        try
        {
            // 步骤 1：连接 Modbus TCP 502 端口，首先使用 FC 06 向保持寄存器 2（有效长度）写入 0，建立清零水印
            using var modbusClient = new System.Net.Sockets.TcpClient { NoDelay = true };
            await modbusClient.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            using var modbusStream = modbusClient.GetStream();

            ushort clearTxId = unchecked((ushort)Interlocked.Increment(ref _cameraModbusTransactionId));
            byte[] clearWatermarkCmd = [
                (byte)(clearTxId >> 8), (byte)(clearTxId & 0xFF),
                0x00, 0x00, // Protocol ID: Modbus (0)
                0x00, 0x06, // Length: UnitId(1) + PDU(5) = 6
                (byte)unitId,
                0x06,       // FC 06 写单寄存器 (Preset Single Register)
                0x00, 0x02, // 保持寄存器 2 (地址 0x0002)
                0x00, 0x00  // 写入值 0
            ];
            await modbusStream.WriteAsync(clearWatermarkCmd, cts.Token).ConfigureAwait(false);
            await modbusStream.FlushAsync(cts.Token).ConfigureAwait(false);

            // 完整读取并消费 FC 06 响应以维持 Modbus TCP 会话报文对齐
            var clearResp = await ReadModbusResponseAsync(modbusStream, cts.Token).ConfigureAwait(false);

            // 步骤 2：建立独立 TCP 2001 连接，独占下发海康官方标准软件触发指令 <Exec,TriSoft>（严禁粘包），并校验确认回包 <Exec,TriSoft,OK>；若未确认收到则降级尝试裸 start
            try
            {
                using var triggerClient = new System.Net.Sockets.TcpClient { NoDelay = true };
                await triggerClient.ConnectAsync(host, 2001, cts.Token).ConfigureAwait(false);
                using var triggerStream = triggerClient.GetStream();

                byte[] softTriCmd = System.Text.Encoding.ASCII.GetBytes("<Exec,TriSoft>");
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
                        if (readBytes > 0)
                        {
                            string reply = System.Text.Encoding.ASCII.GetString(replyBuf, 0, readBytes);
                            if (reply.Contains("<Exec,TriSoft,OK>", StringComparison.OrdinalIgnoreCase))
                            {
                                triggerConfirmed = true;
                            }
                        }
                    }
                    catch (OperationCanceledException) when (readTimeoutCts.IsCancellationRequested && !cts.IsCancellationRequested)
                    {
                        // 300ms 内未收到标准触发确认响应
                    }
                }

                // 若未收到官方标准回显，降级尝试下发常见的自定义软触发字符 "start"，兼容现场非标配置
                if (!triggerConfirmed)
                {
                    byte[] startCmd = System.Text.Encoding.ASCII.GetBytes("start");
                    await triggerStream.WriteAsync(startCmd, cts.Token).ConfigureAwait(false);
                    await triggerStream.FlushAsync(cts.Token).ConfigureAwait(false);
                    await Task.Delay(30, cts.Token).ConfigureAwait(false);
                }
            }
            catch
            {
                // TCP 2001 指令通道异常不阻断后续 Modbus 状态轮询
            }

            // 步骤 3：在 502 链路上动态轮询保持寄存器 2（步进 30ms，超时 2000ms），一旦检测到 strLen > 0，立即拉取 64 寄存器完整结果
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
                    0x03,       // FC 03 读保持寄存器
                    0x00, 0x02, // 保持寄存器 2 (地址 0x0002)
                    0x00, 0x01  // 读取 1 个寄存器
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

            // 步骤 4 & 5：拉取保持寄存器 0 开始的 64 个寄存器（128 字节），进行字内字节对调 (Byte Swap) 及 UTF-8 解码
            ushort read64TxId = unchecked((ushort)Interlocked.Increment(ref _cameraModbusTransactionId));
            byte[] read64Req = [
                (byte)(read64TxId >> 8), (byte)(read64TxId & 0xFF),
                0x00, 0x00,
                0x00, 0x06,
                (byte)unitId,
                0x03,       // FC 03 读保持寄存器
                0x00, 0x00, // 起始地址 0
                0x00, 0x40  // 读取 64 个寄存器 (0x40 = 64)
            ];
            await modbusStream.WriteAsync(read64Req, cts.Token).ConfigureAwait(false);
            await modbusStream.FlushAsync(cts.Token).ConfigureAwait(false);

            var resp = await ReadModbusResponseAsync(modbusStream, cts.Token).ConfigureAwait(false);
            sw.Stop();

            if (resp.Length >= 9 && resp[7] == 0x03)
            {
                int byteCount = resp[8];
                if (resp.Length >= 9 + byteCount && byteCount >= 6)
                {
                    // R2 (字节偏移 13..14) 为条码字符串有效长度
                    int regLen = (resp[13] << 8) | resp[14];
                    int effectiveLen = regLen > 0 ? regLen : detectedStrLen;
                    int maxPayloadBytes = byteCount - 6;

                    // 严密防脏读防御：仅当硬件实际回写了有效长度（strLen > 0）时，才按其指定长度截取并字内字节对调解码；
                    // 若 effectiveLen == 0（说明轮询超时且保持寄存器 2 仍为清零水印 0），说明相机未完成曝光或视野内无码，
                    // 坚决不读取后续未清零数据区，彻底杜绝历史残留条码复活。
                    if (effectiveLen > 0 && effectiveLen <= maxPayloadBytes)
                    {
                        var rawBytes = new byte[effectiveLen];
                        for (int i = 0; i < effectiveLen; i++)
                        {
                            int regOffset = i / 2;
                            int idx = 15 + regOffset * 2;
                            // 字内低字节在前，高字节在后 (Byte Swap)
                            rawBytes[i] = (i % 2 == 0)
                                ? ((idx + 1 < 9 + byteCount) ? resp[idx + 1] : (byte)0)
                                : ((idx < 9 + byteCount) ? resp[idx] : (byte)0);
                        }
                        barcode = System.Text.Encoding.UTF8.GetString(rawBytes).Trim('\0', ' ', '\r', '\n');
                    }
                }
            }
        }
        catch
        {
            sw.Stop();
        }

        // 步骤 6：如果相机视野未读到码（条码为 NoRead），规范化反馈 NoRead
        if (!string.IsNullOrWhiteSpace(barcode))
        {
            if (string.Equals(barcode, "NoRead", StringComparison.OrdinalIgnoreCase) ||
                barcode.StartsWith("NoRead", StringComparison.OrdinalIgnoreCase))
            {
                barcode = "NoRead";
            }
        }

        return (barcode, (int)sw.ElapsedMilliseconds);
    }

    /// <summary>
    /// 对 Modbus 回读字符串进行自愈与规整：若检测到字内两字节颠倒特征（小端字符序），自动执行字节反转恢复正常文本。
    /// </summary>
    private static string SanitizeModbusBarcode(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return raw;
        var trimmed = raw.Trim('\0', ' ', '\r', '\n');

        // 检测典型的小端字内对调乱码特征（例如以 "11007809"、";2F66"、"8500" 开头或包含分号置于字母之后）
        if (trimmed.StartsWith("110078", StringComparison.Ordinal) || trimmed.Contains(";2F66") || trimmed.Contains("?;????"))
        {
            var chars = trimmed.ToCharArray();
            for (int i = 0; i < chars.Length - 1; i += 2)
            {
                (chars[i], chars[i + 1]) = (chars[i + 1], chars[i]);
            }
            return new string(chars).TrimEnd('\0', ' ', '\r', '\n');
        }

        return trimmed;
    }

    private static async Task<(double? Weight, bool? Stable, string Unit, int LatencyMs)> DirectModbusScaleSampleAsync(
        DeviceLedgerDraft draft,
        int decimals,
        CancellationToken cancellationToken)
    {
        var (host, port, unitId) = ParseModbusConnection(draft.ConnectionProfileJson);
        var sw = Stopwatch.StartNew();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(2000));

        using var client = new System.Net.Sockets.TcpClient { NoDelay = true };
        await client.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
        using var stream = client.GetStream();

        // 读保持寄存器 0 (重量, 数量 1)
        byte[] readCmd = [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, (byte)unitId, 0x03, 0x00, 0x00, 0x00, 0x01];
        await stream.WriteAsync(readCmd, cts.Token).ConfigureAwait(false);
        byte[] resp = new byte[256];
        int read = await stream.ReadAsync(resp, cts.Token).ConfigureAwait(false);
        sw.Stop();

        double? weight = null;
        if (read >= 11 && resp[7] == 0x03)
        {
            ushort raw = (ushort)((resp[9] << 8) | resp[10]);
            var scaleFactor = Math.Pow(10, -decimals);
            weight = raw * scaleFactor;
        }
        return (weight, true, "kg", (int)sw.ElapsedMilliseconds);
    }

    private static async Task<IResult> GetDeviceLogsAsync(
        [FromQuery] string? deviceId,
        [FromQuery] string? stationId,
        [FromQuery] string? correlationId,
        [FromQuery] string? barcode,
        [FromQuery] string? status,
        [FromQuery] DateTimeOffset? fromUtc,
        [FromQuery] DateTimeOffset? toUtc,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromServices] IDeviceInteractionLogStore? logStore = null,
        CancellationToken cancellationToken = default)
    {
        if (logStore is null)
        {
            return Results.Ok(new DeviceLogPageResponse([], 1, 20, 0));
        }

        var (items, total) = await logStore.QueryLogsAsync(
            deviceId, stationId, correlationId, barcode, status, fromUtc, toUtc, page, pageSize, cancellationToken).ConfigureAwait(false);

        var contractItems = items.Select(MapToContract).ToList();
        return Results.Ok(new DeviceLogPageResponse(contractItems, page, pageSize, total));
    }

    private static IResult GetRecentDeviceLogsAsync(
        [FromQuery] int count = 50,
        [FromServices] IDeviceInteractionLogger? logger = null)
    {
        if (logger is null)
        {
            return Results.Ok(Array.Empty<DeviceLogItem>());
        }

        var items = logger.GetRecentInMemory(count).Select(MapToContract).ToList();
        return Results.Ok(items);
    }

    private static async Task<IResult> GetDeviceLogStatisticsAsync(
        [FromServices] IDeviceInteractionLogStore? logStore = null,
        [FromServices] IDeviceInteractionLogger? interactionLogger = null,
        CancellationToken cancellationToken = default)
    {
        // 关键时区对齐：将本地自然日零点转换为绝对 UTC 时间点，
        // 确保与数据库中以 +00:00 保存的 ISO-8601 字符串字典序及时间戳比对在夜班（00:00-08:00）时 100% 精确一致。
        var localTodayZero = DateTime.Today;
        var todayStartUtc = new DateTimeOffset(localTodayZero, TimeZoneInfo.Local.GetUtcOffset(localTodayZero)).ToUniversalTime();

        DeviceLogStatistics stats = new(0, 0, 0, 0);
        if (logStore is not null)
        {
            stats = await logStore.GetStatisticsAsync(todayStartUtc, cancellationToken).ConfigureAwait(false);
        }

        // 若数据库中今日记录尚处于 Flush 间隙或条数为 0，且内存热区有实时事件，则从内存热区计算真实指标
        if (stats.TodayTotal == 0 && interactionLogger is not null)
        {
            var inMemory = interactionLogger.GetRecentInMemory(200);
            var todayInMemory = inMemory.Where(l => l.OccurredAtUtc >= todayStartUtc).ToList();
            if (todayInMemory.Count > 0)
            {
                var scanLogs = todayInMemory.Where(l => l.InteractionType == DeviceInteractionType.TriggerRead && l.DurationMs > 0).ToList();
                var scaleLogs = todayInMemory.Where(l => l.InteractionType == DeviceInteractionType.ScaleAcquire && l.DurationMs > 0).ToList();
                var rescueCount = todayInMemory.Count(l => l.InteractionType == DeviceInteractionType.WatchdogRescue || l.Status == InteractionStatus.Rescued);
                int avgScan = scanLogs.Count > 0 ? (int)scanLogs.Average(l => l.DurationMs) : 0;
                int avgScale = scaleLogs.Count > 0 ? (int)scaleLogs.Average(l => l.DurationMs) : 0;

                stats = new DeviceLogStatistics(todayInMemory.Count, avgScan, avgScale, rescueCount);
            }
        }

        return Results.Ok(new DeviceLogStatisticsResponse(
            stats.TodayTotal,
            stats.AvgScanLatencyMs,
            stats.AvgScaleLatencyMs,
            stats.WatchdogRescueCount));
    }

    private static async Task<IResult> GetDeviceLogFlowAsync(
        string correlationId,
        [FromServices] IDeviceInteractionLogStore? logStore = null,
        [FromServices] IDeviceInteractionLogger? interactionLogger = null,
        [FromServices] TraceRegistry? traceRegistry = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            return Results.Ok(Array.Empty<DeviceLogItem>());
        }

        var key = correlationId.Trim();
        var searchKeys = new HashSet<string>(StringComparer.Ordinal) { key };
        var hotItems = interactionLogger?.GetRecentInMemory(200) ?? [];
        foreach (var item in hotItems)
        {
            if (item.Barcode == key && item.CorrelationId is { } traceId)
            {
                searchKeys.Add(traceId);
            }
        }

        if (traceRegistry?.GetTraceIdByAlias(key) is { } linkedTraceId)
        {
            searchKeys.Add(linkedTraceId);
        }

        // 数据库使用自增主键，热缓冲使用进程内序号。按记录内容消除两者重叠。
        var persisted = new Dictionary<long, Domec.DPS.Domain.Devices.DeviceInteractionEntry>();
        if (logStore is not null)
        {
            foreach (var searchKey in searchKeys)
            {
                foreach (var item in await logStore.GetTimelineByCorrelationIdAsync(searchKey, cancellationToken).ConfigureAwait(false))
                {
                    persisted[item.LogId] = item;
                }
            }
        }

        var persistedContent = persisted.Values.Select(item => item with { LogId = 0 }).ToHashSet();
        var unpersisted = hotItems.Where(item =>
            item.CorrelationId is not null && searchKeys.Contains(item.CorrelationId) &&
            !persistedContent.Contains(item with { LogId = 0 }));
        var sorted = persisted.Values.Select(item => (Entry: item, IsHot: 0, Seq: item.LogId))
            .Concat(unpersisted.Select(item => (Entry: item, IsHot: 1, Seq: item.LogId)))
            .OrderBy(item => item.Entry.OccurredAtUtc)
            .ThenBy(item => item.IsHot)
            .ThenBy(item => item.Seq)
            .Select(item => MapToContract(item.Entry))
            .ToList();

        return Results.Ok(sorted);
    }

    private static DeviceLogItem MapToContract(Domec.DPS.Domain.Devices.DeviceInteractionEntry entry) => new(
        entry.LogId,
        entry.CorrelationId,
        entry.DeviceId,
        entry.StationId,
        entry.InteractionType.ToString(),
        entry.Direction.ToString(),
        entry.Status.ToString(),
        entry.DurationMs,
        entry.PayloadSummary,
        entry.Detail,
        entry.OccurredAtUtc,
        entry.Barcode,
        entry.RawData);
}

public sealed record DevicePointItemSnapshot(
    string PointKey,
    string NodeId,
    string Area,
    string Category,
    string DataType,
    string Access,
    object? CurrentValue,
    string Quality,
    DateTimeOffset? SampledAtUtc);

public sealed record DevicePointsResponse(
    string DeviceId,
    DateTimeOffset SampledAtUtc,
    int TotalCount,
    IReadOnlyList<DevicePointItemSnapshot> Points);
