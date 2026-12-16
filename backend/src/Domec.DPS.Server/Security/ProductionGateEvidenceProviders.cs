using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Production;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Domain.Pallets;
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
                var value = await deviceIo.ReadAsync(new DeviceId(deviceId), PalletStationIndexMap.GetPalletStatusesPoint(),
                    new DeviceIoOptions { ReadMode = ReadMode.RequireFresh }, cancellationToken).ConfigureAwait(false);
                if (value is { Quality: DeviceQuality.Good, Freshness: DeviceFreshness.Fresh } &&
                    value.Value is { Length: > 0 } statuses &&
                    statuses.Length > index &&
                    !statuses[index])
                    return CommandTargetGateEvidence.NotRequired;
            }
            catch (Exception exception) when (exception is DeviceCommandNotDispatchedException or TimeoutException)
            {
                // 设备连接或读取不可用时保持清线阻断。
            }
        }
        return new CommandTargetGateEvidence(false, true, "PalletClearDeviceEvidenceUnavailable",
            "暂未从工位垛状态确认托盘已离位，请检查现场托盘与设备通信后重试。", "确认托盘移走且设备在线后重试。");
    }
}

/// <summary>
/// 单据编辑的预检证据。
///
/// 为何必须存在：命令策略声明了 RequiresTargetStateEvidence=true。
/// 若没有对应的证据提供器，门禁会因“无证据”一律拒绝（TargetStateGateNotSatisfied），
/// 表现为「功能已实现但一点就报错」——这是最容易被遗漏的一环。
/// </summary>
internal sealed class PalletUpdateOrderGateEvidenceProvider(
    IProductionRepository production,
    IPalletRepository palletRepository,
    IMaterialRepository materialRepository,
    IInspectionRepository inspectionRepository)
    : ProductionGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.PalletUpdateOrder;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request, CancellationToken cancellationToken)
    {
        var payload = Parse<PalletUpdateOrderIntent>(request.PayloadJson, out var failure);
        if (failure is not null) return failure;
        if (payload is null || payload.PalletCycleId == Guid.Empty)
            return Deny("InvalidProductionPayload", "请选择要编辑的单据。");
        if (request.ExpectedVersion is null)
            return Deny("ExpectedVersionRequired", "单据已变化，请刷新台账后重试。");

        var cycle = await production.FindPalletCycleAsync(payload.PalletCycleId, cancellationToken)
            .ConfigureAwait(false);
        if (cycle is null)
            return Deny("PalletCycleNotFound", "单据不存在，可能已被删除，请刷新台账后重选。");
        if (cycle.Version != request.ExpectedVersion)
            return Deny("PalletCycleVersionConflict", "该单据已被其他操作员修改，请刷新台账后重试。");
        if (cycle.Status == PalletCycleStatus.Deleted)
            return Deny("PalletCycleDeleted", "该单据已被删除，不可编辑。请刷新台账后重选。");

        var wantsPalletChange = payload.PalletId is { } requestedPalletId &&
            requestedPalletId != (cycle.Pallet?.PalletId ?? Guid.Empty);
        var requestedMaterialCode = payload.FinishedMaterialCode?.Trim();
        var wantsMaterialChange = !string.IsNullOrWhiteSpace(requestedMaterialCode) &&
            !string.Equals(requestedMaterialCode, cycle.Material.Code, StringComparison.OrdinalIgnoreCase);

        // 已码放时只允许改备注。这里提前拦截改托盘/成品的请求，
        // 让操作员在弹窗阶段就拿到明确提示，而不是提交后才被拒。
        if (cycle.TotalPlacedCount > 0 && (wantsPalletChange || wantsMaterialChange))
        {
            return Deny("PalletCycleHasPlacements",
                $"该单据已码放 {cycle.TotalPlacedCount} 箱，仅可修改备注。如需变更托盘或成品，请先删除本单并重新开单。");
        }

        if ((wantsPalletChange || wantsMaterialChange) &&
            cycle.Status is not (PalletCycleStatus.Active or PalletCycleStatus.Clearing))
        {
            return Deny("PalletCycleNotEditable",
                $"单据当前状态为「{PalletCycle.DescribeStatus(cycle.Status)}」，不可变更托盘或成品。仅码放中或清线中的单据可编辑。");
        }

        if (wantsMaterialChange || wantsPalletChange)
        {
            try
            {
                await PalletOrderDeletion.EnsureEditableAsync(production, cycle, inspectionRepository,
                    wantsMaterialChange ? requestedMaterialCode : null, cancellationToken).ConfigureAwait(false);
            }
            catch (DomainRuleException exception)
            {
                return Deny(exception.Code, exception.Message);
            }
        }

        // 改绑托盘必须保持路线 A 的「工位即托盘」约束，与执行器同口径预检。
        if (wantsPalletChange && payload.PalletId is { } palletId)
        {
            var station = await production.FindPalletStationAsync(cycle.PalletStationId, cancellationToken)
                .ConfigureAwait(false);
            if (station is null)
                return Deny("PalletStationNotFound",
                    $"未找到单据所属工位「{cycle.PalletStationId}」，请刷新台账后重试。");
            if (station.CurrentCycle?.Id != cycle.Id)
                return Deny("PalletCycleNotEditable",
                    "该单据已不是工位当前承载的托盘周期，不可变更托盘。请刷新台账后重试。");
            var boundPalletId = station.Configuration.PalletId;
            if (boundPalletId is null || boundPalletId == Guid.Empty)
                return Deny("PalletStationPalletBindingRequired",
                    $"工位「{station.Id}」尚未绑定托盘，无法变更单据托盘。请在托盘管理中为工位绑定启用状态的托盘。");
            if (palletId != boundPalletId.Value)
                return Deny("PalletStationPalletBindingMismatch",
                    $"工位「{station.Id}」已绑定托盘，单据只能使用工位当前绑定的托盘，不能改用其他托盘。请刷新工位后重试。");
            var pallet = await palletRepository.FindAsync(palletId, cancellationToken).ConfigureAwait(false);
            if (pallet is null || pallet.Status != PalletStatus.Active)
            {
                return Deny("ActivePalletRequiredForStart",
                    "所选托盘不存在或未启用，请在「托盘管理」中确认后再改绑托盘。");
            }
        }

        if (wantsMaterialChange && requestedMaterialCode is not null)
        {
            var material = await materialRepository.FindByCodeAsync(requestedMaterialCode, cancellationToken)
                .ConfigureAwait(false);
            if (material is null)
                return Deny("FinishedMaterialNotFound", $"未找到成品「{requestedMaterialCode}」，请选择有效物料。");
            if (material.Status == MaterialStatus.Inactive)
                return Deny("FinishedMaterialInactive",
                    $"成品「{requestedMaterialCode}」已停用，无法用于生产单据。请选择状态正常的成品。");
        }

        return CommandTargetGateEvidence.NotRequired;
    }
}

/// <summary>
/// 单据删除（单条）的预检证据。
/// </summary>
internal sealed class PalletDeleteOrderGateEvidenceProvider(
    IProductionRepository production,
    IInspectionRepository inspectionRepository)
    : ProductionGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.PalletDeleteOrder;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request, CancellationToken cancellationToken)
    {
        var payload = Parse<PalletDeleteOrderIntent>(request.PayloadJson, out var failure);
        if (failure is not null) return failure;
        if (payload is null || payload.PalletCycleId == Guid.Empty)
            return Deny("InvalidProductionPayload", "请选择要删除的单据。");
        return await ValidateOrderAsync(
            production,
            payload.PalletCycleId,
            request.ExpectedVersion,
            payload.PhysicalDelete,
            false,
            inspectionRepository,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 单据删除的公共预检。单条与批量共用，避免两条路径出现行为分叉。
    /// </summary>
    internal static async ValueTask<CommandTargetGateEvidence> ValidateOrderAsync(
        IProductionRepository production,
        Guid palletCycleId,
        long? expectedVersion,
        bool physicalDelete,
        bool batch,
        IInspectionRepository inspectionRepository,
        CancellationToken cancellationToken)
    {
        if (expectedVersion is null)
            return Deny("ExpectedVersionRequired", "单据已变化，请刷新台账后重试。");
        var cycle = await production.FindPalletCycleAsync(palletCycleId, cancellationToken).ConfigureAwait(false);
        if (cycle is null)
            return Deny("PalletCycleNotFound", "单据不存在，可能已被删除，请刷新台账后重选。");
        if (cycle.Version != expectedVersion)
            return Deny("PalletCycleVersionConflict", "该单据已被其他操作员修改，请刷新台账后重试。");
        if (!physicalDelete && cycle.Status == PalletCycleStatus.Deleted)
            return Deny("PalletCycleAlreadyDeleted",
                PalletOrderDeletion.AlreadyDeletedMessage(cycle, batch));

        try
        {
            await PalletOrderDeletion.EnsureDeletableAsync(
                production, cycle, inspectionRepository, cancellationToken).ConfigureAwait(false);
        }
        catch (DomainRuleException exception)
        {
            return Deny(exception.Code, exception.Message);
        }
        return CommandTargetGateEvidence.NotRequired;
    }
}

/// <summary>
/// 单据批量删除的预检证据。
/// 注意：批量命令的 RequiresExpectedVersion=false，版本逐条内嵌在载荷里。
/// </summary>
internal sealed class PalletBatchDeleteOrdersGateEvidenceProvider(
    IProductionRepository production,
    IInspectionRepository inspectionRepository)
    : ProductionGateEvidenceProviderBase
{
    public override string CommandType => CommandTypes.PalletBatchDeleteOrders;

    public override async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request, CancellationToken cancellationToken)
    {
        var payload = Parse<PalletBatchDeleteOrdersIntent>(request.PayloadJson, out var failure);
        if (failure is not null) return failure;
        if (payload is null) return Deny("InvalidProductionPayload", "批量删除请求载荷不能为空。");

        // 与执行器同一去重口径：同一单据被勾选多次时以首条为准，
        // 否则门禁可能因后续重复条目的陈旧版本拒绝，而执行器却按首条成功。
        var entries = (payload.Orders ?? [])
            .Where(e => e.PalletCycleId != Guid.Empty)
            .GroupBy(e => e.PalletCycleId)
            .Select(group => group.First())
            .ToArray();
        if (entries.Length == 0)
            return Deny("EmptyPalletCycleSelection", "请至少选择一条有效的生产单据。");

        // 逐条校验：任一版本过期、已删除或在途任务未结就整批拒绝，与执行器的原子语义保持一致。
        foreach (var entry in entries)
        {
            var evidence = await PalletDeleteOrderGateEvidenceProvider.ValidateOrderAsync(
                production,
                entry.PalletCycleId,
                entry.ExpectedVersion,
                payload.PhysicalDelete,
                true,
                inspectionRepository,
                cancellationToken).ConfigureAwait(false);
            if (!evidence.TargetStateEvidence) return evidence;
        }

        return CommandTargetGateEvidence.NotRequired;
    }
}
