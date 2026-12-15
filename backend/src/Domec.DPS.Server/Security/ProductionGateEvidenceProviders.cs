using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Domain.Common;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Communication.Abstractions.Io;
using Domec.DPS.Domain.Devices;
using Domec.DPS.Runtime.Commands;
using Domec.DPS.Runtime.Devices;
using Microsoft.Extensions.Options;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Server.Security;

internal abstract class ProductionGateEvidenceProviderBase : ICommandTargetGateEvidenceProvider
{
    protected static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public abstract string CommandType { get; }

    public abstract ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken);

    protected static CommandTargetGateEvidence Deny(string code, string reason) => new(
        true,
        false,
        code,
        reason,
        "请刷新工位信息后重新提交。");

    protected static T? Parse<T>(string payloadJson, out CommandTargetGateEvidence? failure)
    {
        try
        {
            failure = null;
            return JsonSerializer.Deserialize<T>(payloadJson, JsonOptions);
        }
        catch (JsonException)
        {
            failure = Deny("InvalidProductionPayload", "工位表单格式有误，请检查输入后重试。");
            return default;
        }
    }
}

internal sealed class StationGateEvidenceProvider(string commandType, IProductionRepository production)
    : ProductionGateEvidenceProviderBase
{
    public override string CommandType => commandType;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request, CancellationToken cancellationToken)
    {
        var presence = CommandType == CommandTypes.StationSetPalletPresence;
        CommandTargetGateEvidence? failure;
        var stationId = presence
            ? Parse<StationSetPalletPresenceIntent>(request.PayloadJson, out failure)?.PalletStationId
            : Parse<StationConfigIntent>(request.PayloadJson, out failure)?.PalletStationId;
        if (failure is not null) return failure;
        string normalized;
        try
        {
            normalized = PalletStation.NormalizeStationId(stationId ?? string.Empty);
        }
        catch (DomainRuleException exception)
        {
            return Deny(exception.Code, exception.Message);
        }
        if (CommandType == CommandTypes.StationRegister)
        {
            return await production.FindPalletStationAsync(normalized, cancellationToken).ConfigureAwait(false) is null
                ? CommandTargetGateEvidence.NotRequired
                : Deny("StationAlreadyRegistered", $"工位「{normalized}」已登记，请使用其他工位号。");
        }
        return await PalletRequestClearGateEvidenceProvider.ValidateStationAsync(production, normalized,
            request.ExpectedVersion, new HashSet<PalletStationState>([PalletStationState.Empty]), cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class PalletStartCycleGateEvidenceProvider(
    IProductionRepository production) : ProductionGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.PalletStartCycle;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<PalletStartCycleIntent>(request.PayloadJson, out var failure);
        if (failure is not null) return failure;
        if (payload is null) return Deny("InvalidProductionPayload", "请选择工位和成品后开工。");
        if (request.ExpectedVersion is null) return Deny("ExpectedVersionRequired", "工位状态已失效，请刷新后重试。");
        var station = await production.FindPalletStationAsync(payload.PalletStationId, cancellationToken).ConfigureAwait(false);
        if (station is null) return Deny("PalletStationNotFound", "未找到该工位，请刷新工位列表。");
        if (station.StateVersion != request.ExpectedVersion)
            return Deny("PalletStationVersionConflict", "工位状态已变化，请刷新后重试。");
        if (station.State != PalletStationState.Empty) return Deny("EmptyPalletStationRequired", "请先完成当前托盘清线，再为工位开工。");
        if (!station.Configuration.IsEnabled || !station.IsPalletPresent)
            return Deny("PalletStationNotReady", "请启用工位并确认空托盘已放到位后再开工。");
        if (string.IsNullOrWhiteSpace(payload.FinishedMaterialCode))
            return Deny("FinishedMaterialRequired", "请选择要生产的成品。");
        return CommandTargetGateEvidence.NotRequired;
    }
}

internal sealed class PalletRequestClearGateEvidenceProvider(IProductionRepository production)
    : ProductionGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.PalletRequestClear;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<PalletRequestClearIntent>(request.PayloadJson, out var failure);
        if (failure is not null) return failure;
        if (payload is null) return Deny("InvalidProductionPayload", "请选择要清线的工位。");
        return await ValidateStationAsync(production, payload.PalletStationId, request.ExpectedVersion,
            new HashSet<PalletStationState>([PalletStationState.Active, PalletStationState.Full]),
            cancellationToken).ConfigureAwait(false);
    }

    internal static async ValueTask<CommandTargetGateEvidence> ValidateStationAsync(
        IProductionRepository production,
        string stationId,
        long? expectedVersion,
        IReadOnlySet<PalletStationState> states,
        CancellationToken cancellationToken)
    {
        if (expectedVersion is null) return Deny("ExpectedVersionRequired", "工位状态已失效，请刷新后重试。");
        var station = await production.FindPalletStationAsync(stationId, cancellationToken).ConfigureAwait(false);
        if (station is null) return Deny("PalletStationNotFound", "未找到该工位，请刷新工位列表。");
        if (station.StateVersion != expectedVersion)
            return Deny("PalletStationVersionConflict", "工位状态已变化，请刷新后重试。");
        return states.Contains(station.State)
            ? CommandTargetGateEvidence.NotRequired
            : Deny("PalletStationStateNotAllowed", "当前工位状态无法执行此操作，请核对工位信息。");
    }
}

internal sealed class RecollectPickArrivalGateEvidenceProvider(
    IInspectionRepository? inspection = null) : ProductionGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.InspectionRecollectPickArrival;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var payload = Parse<Domec.DPS.Contracts.Production.RecollectPickArrivalPayload>(request.PayloadJson, out var failure);
        if (failure is not null) return failure;
        if (payload is null) return Deny("InvalidProductionPayload", "请选择需要重新采集的纸箱并确认现场实物。");
        if (string.IsNullOrWhiteSpace(payload.Barcode))
            return Deny("InvalidProductionPayload", "请选择需要重新采集的纸箱标签。");
        if (payload.Area is not (Domec.DPS.Contracts.Production.PalletRoute.Upper or Domec.DPS.Contracts.Production.PalletRoute.Lower))
            return Deny("InvalidProductionPayload", "重新采集仅支持上层或下层抓取位。");
        if (!payload.PhysicalBoxConfirmed)
            return Deny("PickArrivalPhysicalConfirmationRequired", "请先核对现场实物纸箱并勾选确认后再重新采集。");
        if (inspection is not null)
        {
            var barcode = payload.Barcode.Trim();
            var cycle = await inspection.FindCurrentArrivalCycleByBarcodeAsync(barcode, cancellationToken)
                .ConfigureAwait(false);
            if (cycle is null)
                return Deny("PickArrivalCycleNotFound", $"纸箱「{barcode}」当前没有可重新采集的抓取位到位周期，请刷新过站记录后确认现场状态。");
            if (cycle.Status != Domec.DPS.Domain.Production.ArrivalCycleStatus.Blocked ||
                !string.Equals(cycle.BlockedReason, "PickArrivalIdentityConflict", StringComparison.Ordinal))
                return Deny("PickArrivalNotIdentityConflict",
                    $"纸箱「{barcode}」当前抓取位阻断不是身份冲突，无需重新采集；请核对现场状态后按页面提示处置。");
            var expectedArea = payload.Area == Domec.DPS.Contracts.Production.PalletRoute.Upper
                ? Domec.DPS.Domain.Production.PalletRoute.Upper
                : Domec.DPS.Domain.Production.PalletRoute.Lower;
            if (cycle.Area != expectedArea)
            {
                static string AreaLabel(Domec.DPS.Domain.Production.PalletRoute route) =>
                    route == Domec.DPS.Domain.Production.PalletRoute.Upper ? "上层" : "下层";
                return Deny("PickArrivalAreaMismatch",
                    $"纸箱「{barcode}」的抓取位身份冲突发生在{AreaLabel(cycle.Area)}区，与提交的{AreaLabel(expectedArea)}区不一致，请刷新页面后重试。");
            }
            var active = await inspection.FindOpenArrivalCycleAsync(cycle.StationPoint, cancellationToken).ConfigureAwait(false);
            if (active is not null)
                return Deny("PickArrivalCycleAlreadyActive",
                    $"抓取位「{cycle.StationId}」当前已有活动到位周期，请刷新页面后按最新状态处置，无需重复重新采集。");
        }
        return CommandTargetGateEvidence.NotRequired;
    }
}

internal sealed class PalletConfirmClearedGateEvidenceProvider(
    IProductionRepository production,
    IOptions<InspectionRuntimeOptions> options,
    IDeviceIo? deviceIo = null)
    : ProductionGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.PalletConfirmCleared;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        var payload = Parse<PalletConfirmClearedIntent>(request.PayloadJson, out var failure);
        if (failure is not null) return failure;
        if (payload is null) return Deny("InvalidProductionPayload", "请选择要确认清线的工位。");
        if (!payload.PhysicalPalletAbsentConfirmed)
            return Deny("PhysicalPalletConfirmationRequired", "请核对原托盘已移走后再确认。 ");
        if (string.IsNullOrWhiteSpace(payload.PlcResult))
            return Deny("InvalidPalletClearDeviceResult", "请填写托盘离位确认结果。");
        var stationEvidence = await PalletRequestClearGateEvidenceProvider.ValidateStationAsync(
            production,
            payload.PalletStationId,
            request.ExpectedVersion,
            new HashSet<PalletStationState>([PalletStationState.Clearing]),
            cancellationToken).ConfigureAwait(false);
        if (!stationEvidence.TargetStateEvidence) return stationEvidence;
        var station = await production.FindPalletStationAsync(payload.PalletStationId, cancellationToken).ConfigureAwait(false);
        if (station?.Configuration.PlcIndex is null) return CommandTargetGateEvidence.NotRequired;
        if (deviceIo is not null && PalletStationIndexMap.TryGetIndex(station.Id, out var index) &&
            station.Configuration.PlcIndex == index)
        {
            var deviceId = station.Configuration.RouteDomain == PalletRouteDomain.Upper
                ? options.Value.RobotDeviceId : options.Value.Robot2DeviceId;
            try
            {
                var value = await deviceIo.ReadAsync(new DeviceId(deviceId), PalletStationIndexMap.GetPalletPresentPoint(station.Id),
                    new DeviceIoOptions { ReadMode = ReadMode.RequireFresh }, cancellationToken).ConfigureAwait(false);
                if (value is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh, Value: false })
                    return CommandTargetGateEvidence.NotRequired;
            }
            catch (Exception exception) when (exception is DeviceCommandNotDispatchedException or TimeoutException)
            {
                // 设备连接或读取不可用时保持清线阻断。
            }
        }
        return new CommandTargetGateEvidence(false, true, "PalletClearDeviceEvidenceUnavailable",
            "暂未收到托盘已离位的有效信号，请检查托盘和在位传感器。", "确认托盘移走且设备在线后重试。");
    }
}
