using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Production;

/// <summary>
/// 抓取位单箱到位周期状态。
/// </summary>
public enum ArrivalCycleStatus
{
    /// <summary>已收到 DataReady 数据，等待 PickRequest。</summary>
    AwaitingPick = 1,

    /// <summary>数据与到位请求已汇合，正在规划整箱坐标。</summary>
    Planning = 2,

    /// <summary>命令 5 已下发，等待机械手取料完成。</summary>
    PickDispatched = 3,

    /// <summary>取料完成且持箱事实已提交，已回写输送线 PickDone。</summary>
    PickDone = 4,

    /// <summary>本轮已结案，可接受下一箱。</summary>
    Closed = 5,

    /// <summary>本轮阻断，需人工处置。</summary>
    Blocked = 6,

    /// <summary>先收到取料请求，等待 DataReady 数据补齐。</summary>
    AwaitingData = 7,

    /// <summary>
    /// 取料完成回写已确认且机械手通道已复位：允许续派命令 15。
    /// 与 <see cref="PickDone"/> 的区别是：PickDone 只证明持箱事实已提交，
    /// 本状态才证明输送线回写与机械手请求撤销/回复低电平均已确认。
    /// </summary>
    PickChannelReleased = 8,
}

/// <summary>
/// 抓取位到位周期的权威点位键工具。
/// <para>
/// 同一工位的 DataReady 与 PickRequest 必须共用一个工位级键：
/// 若分别按各自信号点位建立周期，数据点位与取料点位永远无法配对。
/// </para>
/// </summary>
public static class ArrivalPointKeys
{
    /// <summary>把任一抓取位信号点位（DataReady / PickRequest）归一为该工位的到位周期键。</summary>
    public static string For(string? pickStationPoint)
    {
        if (string.IsNullOrWhiteSpace(pickStationPoint))
        {
            throw new DomainRuleException(
                "ArrivalStationRequired",
                "抓取位到位周期必须绑定抓取位点位，请检查设备台账配置。");
        }
        var trimmed = pickStationPoint.Trim();
        const string prefix = "Station";
        var separator = trimmed.IndexOf('.');
        if (!trimmed.StartsWith(prefix, StringComparison.Ordinal) || separator <= prefix.Length ||
            !PalletStationCalibration.TryParsePickStationArea(trimmed[prefix.Length..separator], out _))
        {
            throw new DomainRuleException(
                "UnknownPickStation",
                $"抓取位点位「{pickStationPoint}」不在支持的抓取位（3028 / 3032）范围内，请核对设备台账配置。");
        }
        return trimmed[..separator] + ".Arrival";
    }
}

/// <summary>
/// 输送线抓取位「到位周期」聚合根。
/// <para>
/// DataReady 与 PickRequest 按同工位、同到位周期汇合：任一先到都可等待另一项。
/// 同轮高电平、重复通知与重订阅只产生一个取料任务；下一箱必须关联新的到位周期。
/// </para>
/// </summary>
public sealed class ConveyorArrivalCycle
{
    private ConveyorArrivalCycle() { }

    public Guid Id { get; private set; }
    public string DeviceId { get; private set; } = string.Empty;

    /// <summary>本站请求点位键，如 Station3028.PickRequest。</summary>
    public string StationPoint { get; private set; } = string.Empty;
    public string StationId { get; private set; } = string.Empty;
    public PalletRoute Area { get; private set; }

    /// <summary>订阅侧生成的到位周期标识，同一轮高低电平共用。</summary>
    public Guid CycleId { get; private set; }

    public string? Barcode { get; private set; }
    public decimal? GrossWeightKg { get; private set; }
    public decimal? NetWeightKg { get; private set; }
    public decimal? BoxLengthMm { get; private set; }
    public decimal? BoxWidthMm { get; private set; }
    public decimal? BoxHeightMm { get; private set; }
    public short? QualityFlag { get; private set; }

    public ArrivalCycleStatus Status { get; private set; }
    public string? BlockedReason { get; private set; }
    public string? BlockDetail { get; private set; }

    public long Version { get; private set; }
    public DateTimeOffset DataReadyAt { get; private set; }
    public DateTimeOffset? DataAckedAt { get; private set; }
    public DateTimeOffset? PickRequestedAt { get; private set; }
    public DateTimeOffset? PickAcknowledgedAt { get; private set; }
    public DateTimeOffset? PickDoneAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public bool HasData => DataReadyAt != default;

    public BoxDimensions? Box => BoxDimensions.TryCreate(BoxLengthMm, BoxWidthMm, BoxHeightMm);

    /// <summary>
    /// DataReady 上升沿：记录本轮输送线数据。
    /// 重复通知与重订阅保持幂等，只刷新数据不改变周期身份。
    /// </summary>
    public static ConveyorArrivalCycle RecordDataReady(
        Guid id,
        string deviceId,
        string stationPoint,
        string stationId,
        PalletRoute area,
        Guid cycleId,
        string? barcode,
        decimal? grossWeightKg,
        decimal? netWeightKg,
        decimal? boxLengthMm,
        decimal? boxWidthMm,
        decimal? boxHeightMm,
        short? qualityFlag,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(stationPoint) || string.IsNullOrWhiteSpace(stationId))
        {
            throw new DomainRuleException("ArrivalStationRequired", "抓取位到位周期必须绑定工位点位与工位号，请检查设备台账配置。");
        }
        return new ConveyorArrivalCycle
        {
            Id = id,
            DeviceId = deviceId,
            StationPoint = ArrivalPointKeys.For(stationPoint),
            StationId = stationId.Trim().ToUpperInvariant(),
            Area = area,
            CycleId = cycleId,
            Barcode = string.IsNullOrWhiteSpace(barcode) ? null : barcode.Trim(),
            GrossWeightKg = grossWeightKg,
            NetWeightKg = netWeightKg,
            BoxLengthMm = boxLengthMm,
            BoxWidthMm = boxWidthMm,
            BoxHeightMm = boxHeightMm,
            QualityFlag = qualityFlag,
            Status = ArrivalCycleStatus.AwaitingPick,
            Version = 1,
            DataReadyAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>DataAck 写出成功：确认本轮数据已被 DPS 接收。</summary>
    public void ConfirmDataAcknowledged(DateTimeOffset now)
    {
        DataAckedAt ??= now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 先收到 PickRequest 时建立占位周期，等待 DataReady 数据补齐。
    /// 输送线可能先请求取料再发送数据，此时不得丢弃本轮请求。
    /// </summary>
    public static ConveyorArrivalCycle RecordPickRequestFirst(
        Guid id,
        string deviceId,
        string stationPoint,
        string stationId,
        PalletRoute area,
        Guid cycleId,
        string? barcode,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(stationPoint) || string.IsNullOrWhiteSpace(stationId))
        {
            throw new DomainRuleException("ArrivalStationRequired", "抓取位到位周期必须绑定工位点位与工位号，请检查设备台账配置。");
        }
        return new ConveyorArrivalCycle
        {
            Id = id,
            DeviceId = deviceId,
            StationPoint = ArrivalPointKeys.For(stationPoint),
            StationId = stationId.Trim().ToUpperInvariant(),
            Area = area,
            CycleId = cycleId,
            Barcode = string.IsNullOrWhiteSpace(barcode) ? null : barcode.Trim(),
            Status = ArrivalCycleStatus.AwaitingData,
            Version = 1,
            PickRequestedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>本轮是否有尚未汇合的取料请求（等待数据补齐）。</summary>
    public bool HasPendingPickRequest =>
        Status == ArrivalCycleStatus.AwaitingData && PickRequestedAt.HasValue;

    /// <summary>
    /// 把 DataReady 数据补齐到已存在的周期（先到请求、后到数据）。
    /// 返回 true 表示本轮因此具备了继续取料的条件。
    /// </summary>
    public bool FillDataReady(
        string? barcode,
        decimal? grossWeightKg,
        decimal? netWeightKg,
        decimal? boxLengthMm,
        decimal? boxWidthMm,
        decimal? boxHeightMm,
        short? qualityFlag,
        DateTimeOffset now)
    {
        if (Status is ArrivalCycleStatus.Blocked or ArrivalCycleStatus.Closed)
        {
            return false;
        }
        if (HasData)
        {
            return false;
        }
        if (!string.IsNullOrWhiteSpace(Barcode) && !string.IsNullOrWhiteSpace(barcode) &&
            !string.Equals(Barcode, barcode.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            Block("PickBarcodeMismatch",
                $"抓取位本轮到位请求条码「{Barcode}」与到料数据条码「{barcode.Trim()}」不一致，请核对实物箱号与输送线数据后人工处置。",
                now);
            return true;
        }
        Barcode = string.IsNullOrWhiteSpace(barcode) ? null : barcode.Trim();
        GrossWeightKg = grossWeightKg;
        NetWeightKg = netWeightKg;
        BoxLengthMm = boxLengthMm;
        BoxWidthMm = boxWidthMm;
        BoxHeightMm = boxHeightMm;
        QualityFlag = qualityFlag;
        DataReadyAt = now;
        if (Status == ArrivalCycleStatus.AwaitingData)
        {
            Status = ArrivalCycleStatus.AwaitingPick;
        }
        UpdatedAt = now;
        Version++;
        return true;
    }

    /// <summary>
    /// 校验本次取料请求与本轮到料数据是否可汇合。
    /// 仅做校验：不改变周期状态。本轮请求必须在取料任务提交成功后才被消费，
    /// 否则机械手忙碌被拒后，重放会把请求视为已消费，导致本箱永远无法继续。
    /// 返回 false 表示必须阻断（周期已消费或条码不一致），调用方不得再建任务。
    /// </summary>
    public bool ValidatePickRequest(string? barcode, DateTimeOffset now)
    {
        if (Status is ArrivalCycleStatus.PickDispatched
            or ArrivalCycleStatus.PickDone
            or ArrivalCycleStatus.PickChannelReleased
            or ArrivalCycleStatus.Closed)
        {
            return false;
        }
        if (Status == ArrivalCycleStatus.Blocked)
        {
            return false;
        }
        // 数据尚未到位：请求只能继续等待，不能据空数据规划取料。
        if (!HasData)
        {
            return false;
        }
        if (string.IsNullOrWhiteSpace(barcode) || string.IsNullOrWhiteSpace(Barcode) ||
            !string.Equals(barcode.Trim(), Barcode, StringComparison.OrdinalIgnoreCase))
        {
            Block(
                "PickBarcodeMismatch",
                $"抓取位本轮数据条码「{Barcode}」与到位请求条码「{barcode}」不一致，请核对实物箱号与输送线数据后人工处置。",
                now);
            return false;
        }
        return true;
    }

    /// <summary>
    /// 取料任务已提交成功：消费本轮请求并进入派发态。
    /// 只有任务确实落库后才调用，保证「已消费」语义与业务事实一致。
    /// </summary>
    public void MarkPickRequestConsumed(DateTimeOffset now)
    {
        if (Status is ArrivalCycleStatus.PickDispatched
            or ArrivalCycleStatus.PickDone
            or ArrivalCycleStatus.PickChannelReleased
            or ArrivalCycleStatus.Closed)
        {
            return;
        }
        PickRequestedAt ??= now;
        Status = ArrivalCycleStatus.PickDispatched;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 人工确认纸箱仍在抓取位：撤销本轮已消费的取料请求，允许同一到位周期重新规划取料。
    /// 仅允许从已消费但未提交持箱事实的 Planning/PickDispatched 回退；
    /// 已提交持箱事实或已关闭的周期不得回退，必须核对现场后另行处置。
    /// </summary>
    public void ReopenForPickRequest(DateTimeOffset now)
    {
        if (Status is ArrivalCycleStatus.Planning or ArrivalCycleStatus.PickDispatched)
        {
            Status = ArrivalCycleStatus.AwaitingPick;
            PickAcknowledgedAt = null;
            UpdatedAt = now;
            Version++;
            return;
        }
        if (Status is ArrivalCycleStatus.AwaitingPick or ArrivalCycleStatus.AwaitingData)
        {
            // 已处于等待取料：重复通知保持幂等。
            return;
        }
        throw new DomainRuleException(
            "PickArrivalCycleNotReopenable",
            $"抓取位到位周期「{StationId}」当前状态为「{Status}」，不能按「仍在抓取位」重新等待取料。请核对纸箱实际位置与持箱状态后重新处置。");
    }

    /// <summary>命令 5 已下发并受理。</summary>
    public void MarkPickDispatched(DateTimeOffset now)
    {
        if (Status == ArrivalCycleStatus.AwaitingPick)
        {
            Status = ArrivalCycleStatus.PickDispatched;
        }
        PickAcknowledgedAt ??= now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>机械手取料完成且持箱事实已提交，允许回写输送线 PickDone。</summary>
    public void MarkPickCompleted(DateTimeOffset now)
    {
        if (Status is ArrivalCycleStatus.PickDone or ArrivalCycleStatus.PickChannelReleased or ArrivalCycleStatus.Closed)
        {
            return;
        }
        Status = ArrivalCycleStatus.PickDone;
        PickDoneAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 取料通道准入已完成：输送线 PickDone 已回写/已确认，机械手请求已撤销且回复低电平已核实。
    /// 只允许从 PickDone 推进；重复通知保持幂等。
    /// </summary>
    public void MarkPickChannelReleased(DateTimeOffset now)
    {
        if (Status is ArrivalCycleStatus.PickChannelReleased or ArrivalCycleStatus.Closed)
        {
            return;
        }
        if (Status != ArrivalCycleStatus.PickDone)
        {
            throw new DomainRuleException(
                "PickChannelReleaseRequiresPickDone",
                $"抓取位到位周期「{StationId}」尚未提交持箱事实，不能标记通道已释放。");
        }
        Status = ArrivalCycleStatus.PickChannelReleased;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// 取料侧握手收尾结案：只允许在「已完成取料」之后结案。
    /// <para>
    /// 为什么需要它：<see cref="Close"/> 无条件结案，任何收到 PickRequest 撤销的一方都能关掉
    /// 一个仍在等待取料的周期——PLC 先送数据、请求尚未到来（或请求被机械手忙拒后撤销），
    /// 周期就会被提前关闭，随后真正的取料请求只能查到一个已关闭的周期，纸箱永久卡在抓取位。
    /// </para>
    /// 返回 false 表示当前阶段不足以结案，调用方只做物理复位、保留周期。
    /// </summary>
    public bool TryCloseAfterPickHandshake(DateTimeOffset now)
    {
        if (Status == ArrivalCycleStatus.Closed)
        {
            return true;
        }
        if (Status is not (ArrivalCycleStatus.PickDone or ArrivalCycleStatus.PickChannelReleased))
        {
            return false;
        }
        Close(now);
        return true;
    }

    /// <summary>本轮结案；下一箱必须关联新的到位周期。</summary>
    public void Close(DateTimeOffset now)
    {
        if (Status == ArrivalCycleStatus.Closed)
        {
            return;
        }
        Status = ArrivalCycleStatus.Closed;
        UpdatedAt = now;
        Version++;
    }

    public void Block(string reason, string detail, DateTimeOffset now)
    {
        Status = ArrivalCycleStatus.Blocked;
        BlockedReason = Required(reason, "ArrivalBlockedReason", 128);
        BlockDetail = Required(detail, "ArrivalBlockedDetail", 1024);
        UpdatedAt = now;
        Version++;
    }

    private static string Required(string value, string field, int maximumLength)
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (normalized.Length is 0 || normalized.Length > maximumLength)
        {
            throw new DomainRuleException($"Invalid{field}", $"到位周期{field}缺失或超过 {maximumLength} 个字符，请核对输入。");
        }
        return normalized;
    }

    public static ConveyorArrivalCycle Rehydrate(
        Guid id,
        string deviceId,
        string stationPoint,
        string stationId,
        PalletRoute area,
        Guid cycleId,
        string? barcode,
        decimal? grossWeightKg,
        decimal? netWeightKg,
        decimal? boxLengthMm,
        decimal? boxWidthMm,
        decimal? boxHeightMm,
        short? qualityFlag,
        ArrivalCycleStatus status,
        string? blockedReason,
        string? blockDetail,
        long version,
        DateTimeOffset dataReadyAt,
        DateTimeOffset? dataAckedAt,
        DateTimeOffset? pickRequestedAt,
        DateTimeOffset? pickAcknowledgedAt,
        DateTimeOffset? pickDoneAt,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt) => new()
    {
        Id = id,
        DeviceId = deviceId,
        StationPoint = stationPoint,
        StationId = stationId,
        Area = area,
        CycleId = cycleId,
        Barcode = barcode,
        GrossWeightKg = grossWeightKg,
        NetWeightKg = netWeightKg,
        BoxLengthMm = boxLengthMm,
        BoxWidthMm = boxWidthMm,
        BoxHeightMm = boxHeightMm,
        QualityFlag = qualityFlag,
        Status = status,
        BlockedReason = blockedReason,
        BlockDetail = blockDetail,
        Version = version,
        DataReadyAt = dataReadyAt,
        DataAckedAt = dataAckedAt,
        PickRequestedAt = pickRequestedAt,
        PickAcknowledgedAt = pickAcknowledgedAt,
        PickDoneAt = pickDoneAt,
        CreatedAt = createdAt,
        UpdatedAt = updatedAt,
    };
}
