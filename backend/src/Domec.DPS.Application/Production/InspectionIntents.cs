using System.Text.Json.Serialization;

namespace Domec.DPS.Application.Production;

/// <summary>
/// S1 检测信号类型。信号由 Inspection 编排 Worker 以系统身份提交，
/// 经 Production Single Writer 串行提交业务事实。
/// </summary>
public static class InspectionSignalKinds
{
    public const string ConveyorReset = "ConveyorReset";
    public const string QrRequest = "QrRequest";
    public const string QrResult = "QrResult";
    public const string ScaleRequest = "ScaleRequest";
    public const string ScaleResult = "ScaleResult";
    public const string CompletionEvidence = "CompletionEvidence";
    public const string RoutingRequest = "RoutingRequest";
    public const string RoutingResult = "RoutingResult";
    public const string RoutingCompletionEvidence = "RoutingCompletionEvidence";
    public const string PickRequest = "PickRequest";
    public const string PickAccepted = "PickAccepted";
    public const string PickDone = "PickDone";
    /// <summary>抓取位数据就绪：记录本轮输送线数据并确认接收。</summary>
    public const string PickArrivalData = "PickArrivalData";
    /// <summary>
    /// 抓取位数据接收确认补写：数据事实已保存，但 DataAck 因重启隔离或写入丢失未落到设备。
    /// 只重新生成确认写入，不重新提交数据事实。
    /// </summary>
    public const string PickArrivalAck = "PickArrivalAck";
    public const string PlaceAccepted = "PlaceAccepted";
    public const string PlaceDone = "PlaceDone";
    /// <summary>
    /// 取料完成已回写输送线：取料握手收尾后，续派已提交的放料任务。
    /// 机械手状态 10 只带任务与区域，放料续派必须以此信号为可恢复的衔接点。
    /// </summary>
    public const string PickWritebackCompleted = "PickWritebackCompleted";
    public const string PickHandshakeFailed = "PickHandshakeFailed";
    /// <summary>MES 异步条码物料富化完成内部信号。</summary>
    public const string MesEnriched = "MesEnriched";

    public static bool IsValid(string kind) => kind is
        ConveyorReset or QrRequest or QrResult or ScaleRequest or ScaleResult or CompletionEvidence or
        RoutingRequest or RoutingResult or RoutingCompletionEvidence or
        PickRequest or PickAccepted or PickDone or PlaceAccepted or PlaceDone or MesEnriched or
        PickArrivalData or PickArrivalAck or PickWritebackCompleted or PickHandshakeFailed;
}

/// <summary>
/// 单一内部信号载荷（CommandType: Inspection.ProcessSignal）。
/// 不同信号使用不同字段组合；无关字段必须为 null，executor 逐信号校验。
/// </summary>
public sealed record InspectionSignalIntent(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("barcode")] string? Barcode = null,
    [property: JsonPropertyName("code")] string? Code = null,
    [property: JsonPropertyName("quality")] string? Quality = null,
    [property: JsonPropertyName("freshness")] string? Freshness = null,
    [property: JsonPropertyName("stable")] bool? Stable = null,
    [property: JsonPropertyName("weightKg")] decimal? WeightKg = null,
    [property: JsonPropertyName("weightUnit")] string? WeightUnit = null,
    [property: JsonPropertyName("decision")] string? Decision = null,
    [property: JsonPropertyName("area")] string? Area = null,
    [property: JsonPropertyName("sourceTimestamp")] DateTimeOffset? SourceTimestamp = null,
    [property: JsonPropertyName("observedAt")] DateTimeOffset? ObservedAt = null,
    [property: JsonPropertyName("recipeVersionId")] Guid? RecipeVersionId = null,
    [property: JsonPropertyName("grossWeightKg")] decimal? GrossWeightKg = null,
    [property: JsonPropertyName("netWeightKg")] decimal? NetWeightKg = null,
    [property: JsonPropertyName("materialCode")] string? MaterialCode = null,
    [property: JsonPropertyName("conveyorPoint"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ConveyorPoint = null,
    [property: JsonPropertyName("robotTaskId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? RobotTaskId = null,
    [property: JsonPropertyName("cycleId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CycleId = null,
    [property: JsonPropertyName("boxLengthMm"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? BoxLengthMm = null,
    [property: JsonPropertyName("boxWidthMm"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? BoxWidthMm = null,
    [property: JsonPropertyName("boxHeightMm"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? BoxHeightMm = null,
    /// <summary>
    /// 同一到位周期的重试序号。
    /// PLC 保持高电平期间订阅循环不会再产生新通知，机械手忙碌或数据后到必须有可区分的重试信号，
    /// 否则命令 ID 与首次一致会被幂等去重。
    /// </summary>
    [property: JsonPropertyName("retryAttempt"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RetryAttempt = null,
    /// <summary>
    /// 同一到位周期内 PLC 取料请求的握手轮次：同箱请求撤销后再次升高属于新的握手轮次，
    /// 必须拥有可区分的命令身份，否则会被命令日志当作首次请求的幂等重放丢弃。
    /// </summary>
    [property: JsonPropertyName("requestRound"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RequestRound = null,
    [property: JsonPropertyName("arrivalQualityFlag"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] short? ArrivalQualityFlag = null,
    /// <summary>
    /// 恢复命令身份：恢复放料的续派信号必须携带本次恢复命令 ID，
    /// 否则会命中历史正常续派命令的幂等记录，机械手将一直持箱。
    /// 同一次恢复重复通知保持同一身份，新的一次合法恢复使用新的命令 ID。
    /// </summary>
    [property: JsonPropertyName("recoveryCommandId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? RecoveryCommandId = null,
    /// <summary>续派信号绑定的放料任务：防止旧回调命中同箱的新任务。</summary>
    [property: JsonPropertyName("placeTaskId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? PlaceTaskId = null,
    /// <summary>
    /// 人工确认重新采集当前抓取位到位数据时被替换的旧阻断周期。
    /// 新周期保存成功后关闭旧阻断周期，避免旧身份冲突阻断持续挂起。
    /// </summary>
    [property: JsonPropertyName("supersedesCycleId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? SupersedesCycleId = null);
