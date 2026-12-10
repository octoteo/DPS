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
            StationPoint = stationPoint.Trim(),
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
    /// PickRequest 上升沿与本轮数据汇合。
    /// 返回 false 表示本轮已被消费过（重复高电平 / 重订阅），调用方不得重复创建取料任务。
    /// </summary>
    public bool TryJoinPickRequest(string? barcode, DateTimeOffset now)
    {
        if (Status is ArrivalCycleStatus.Planning
            or ArrivalCycleStatus.PickDispatched
            or ArrivalCycleStatus.PickDone
            or ArrivalCycleStatus.Closed)
        {
            return false;
        }
        if (Status == ArrivalCycleStatus.Blocked)
        {
            return false;
        }
        if (!string.IsNullOrWhiteSpace(barcode) && !string.IsNullOrWhiteSpace(Barcode) &&
            !string.Equals(barcode.Trim(), Barcode, StringComparison.OrdinalIgnoreCase))
        {
            Block(
                "PickBarcodeMismatch",
                $"抓取位本轮数据条码「{Barcode}」与到位请求条码「{barcode}」不一致，请核对实物箱号与输送线数据后人工处置。",
                now);
            return false;
        }
        PickRequestedAt ??= now;
        Status = ArrivalCycleStatus.Planning;
        UpdatedAt = now;
        Version++;
        return true;
    }

    /// <summary>命令 5 已下发并受理。</summary>
    public void MarkPickDispatched(DateTimeOffset now)
    {
        if (Status == ArrivalCycleStatus.Planning)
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
        if (Status is ArrivalCycleStatus.PickDone or ArrivalCycleStatus.Closed)
        {
            return;
        }
        Status = ArrivalCycleStatus.PickDone;
        PickDoneAt = now;
        UpdatedAt = now;
        Version++;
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
