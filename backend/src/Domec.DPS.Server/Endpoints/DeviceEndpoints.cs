using System.Text.Json;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Runtime.Health;
using Domec.DPS.Communication.Runtime.Ledger;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Devices;
using Domec.DPS.Contracts.Runtime;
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

        return endpoints;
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
            lastHeartbeat = healthEntry.ConnectedSince;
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
            ReconnectCount: 0,
            ConsecutiveFailures: 0,
            LastHeartbeatUtc: lastHeartbeat,
            LatencyMs: 0,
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
        draft.ConnectionProfileJson,
        draft.BindingProfileJson,
        draft.TimingProfileJson ?? string.Empty,
        draft.Enabled,
        string.Equals(draft.Criticality, "Critical", StringComparison.Ordinal)
            ? DeviceLedgerCriticality.Critical
            : DeviceLedgerCriticality.Normal,
        draft.Revision,
        draft.ActiveRevision,
        draft.ConfigurationSha256,
        draft.ActivationPhase,
        draft.CreatedAtUtc,
        draft.UpdatedAtUtc);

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
}
