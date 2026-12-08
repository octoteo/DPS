using System.Text.Json.Serialization;
using Domec.DPS.Contracts.Runtime;

namespace Domec.DPS.Contracts.Devices;

[JsonConverter(typeof(JsonStringEnumConverter<DeviceLedgerCriticality>))]
public enum DeviceLedgerCriticality { Normal, Critical }

/// <summary>设备台账条目投影（文档 #7）：描述现场安装的设备及其当前协议连接。</summary>
public sealed record DeviceLedgerItem(
    string DeviceId,
    string Name,
    string DeviceType,
    string DeviceProfile,
    string Protocol,
    string ConnectionProfile,
    string BindingProfile,
    string TimingProfile,
    bool Enabled,
    DeviceLedgerCriticality Criticality,
    int Revision,
    int? ActiveRevision,
    string? ConfigurationSha256,
    string ActivationPhase,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    string? ObservationSummary = null);

/// <summary>设备台账分页响应。</summary>
public sealed record DeviceLedgerPageResponse(
    IReadOnlyList<DeviceLedgerItem> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>设备健康诊断详情响应（不含前端向操作员暴露的内部技术 Version）。</summary>
public sealed record DeviceDiagnosticsResponse(
    string DeviceId,
    string Name,
    string DeviceType,
    string Protocol,
    int? ActiveRevision,
    string? ConfigurationSha256,
    string RuntimeState,
    DataQuality Quality,
    FreshnessState Freshness,
    bool Connected,
    int ReconnectCount,
    int ConsecutiveFailures,
    DateTimeOffset? LastHeartbeatUtc,
    double LatencyMs,
    string? LastError,
    bool IsSuspended,
    IReadOnlyList<DeviceWriteAuditItem> LatestWriteAudits);

/// <summary>设备写审计摘要条目（限量 50 条按请求时间降序与 audit_id 稳定排序；公开 DTO 属性名无 nodeId 或 payload）。</summary>
public sealed record DeviceWriteAuditItem(
    string AuditId,
    string DeviceId,
    string OperationKind,
    string LogicalKey,
    string ValueSummary,
    string ResultTransportStatus,
    string? ProtocolStatus,
    DateTimeOffset RequestedAtUtc,
    long DurationMs);

/// <summary>系统支持的设备配置 Profile 模板响应。</summary>
public sealed record DeviceProfilesResponse(
    IReadOnlyList<DeviceProfileTemplate> Templates);

/// <summary>设备 Profile 预设模板。</summary>
public sealed record DeviceProfileTemplate(
    string ProfileId,
    string DeviceType,
    string Protocol,
    string DefaultConnectionJson,
    string DefaultBindingJson,
    string? DefaultTimingJson);

/// <summary>码垛机械手吸盘组状态。</summary>
public sealed record DeviceSuctionCupStatus(
    int CupIndex,
    bool SuctionActive,
    bool BreakActive,
    bool VacuumOk);

/// <summary>设备实时遥测数据响应（真实四轴物理坐标、安全连锁与执行器反馈）。</summary>
public sealed record DeviceTelemetryResponse(
    string DeviceId,
    string RobotId,
    double ActualX,
    double ActualY,
    double ActualZ,
    double ActualR,
    double TargetX,
    double TargetY,
    double TargetZ,
    double TargetR,
    bool EmergencyStop,
    bool SafetyDoorInterlock,
    bool ServoEnabled,
    bool FlowReset,
    bool MaterialPresent,
    bool InMotion,
    bool InPosition,
    bool Error,
    int ErrorCode,
    IReadOnlyList<DeviceSuctionCupStatus> SuctionCups,
    DateTimeOffset SampledAtUtc);

/// <summary>点动看门狗安全租约续期响应 (P1-2)。</summary>
public sealed record DeviceJogRenewLeaseResponse(
    bool Success,
    string DeviceId,
    double RemainingMs,
    string Message);

/// <summary>设备通信瞬态连通性测试请求。</summary>
public sealed record DeviceConnectionProbeRequest(
    string Protocol,
    string Host,
    int Port,
    string? EndpointUrl = null,
    int TimeoutMs = 3000);

/// <summary>设备通信瞬态连通性测试响应。</summary>
public sealed record DeviceConnectionProbeResponse(
    bool Success,
    int LatencyMs,
    string Message,
    string? Details = null);

/// <summary>外设单次历史流水记录（扫码/称重）。</summary>
public sealed record PeripheralRecordItem(
    long Sequence,
    string DeviceId,
    DateTimeOffset TimestampUtc,
    string? Barcode,
    double? Weight,
    string? Unit,
    bool? Stable,
    string Quality,
    string Freshness,
    string? Detail);

/// <summary>外设实时可观测性与最新状态响应。</summary>
public sealed record PeripheralLiveResponse(
    string DeviceId,
    string DeviceType,
    string Protocol,
    bool Connected,
    DateTimeOffset SampledAtUtc,
    double? CurrentWeight,
    string? WeightUnit,
    bool? IsStable,
    string? LastBarcode,
    DateTimeOffset? LastScanTimeUtc,
    string Quality,
    IReadOnlyList<PeripheralRecordItem> History,
    int Decimals = 3);

/// <summary>外设历史采样流水分页响应（方案 B 动静分离）。</summary>
public sealed record PeripheralHistoryResponse(
    string DeviceId,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<PeripheralRecordItem> Items);

/// <summary>外设单次手动测试触发请求。</summary>
public sealed record PeripheralTriggerRequest(
    string? Parameter = null);

/// <summary>外设单次手动测试触发响应。</summary>
public sealed record PeripheralTriggerResponse(
    bool Success,
    string Message,
    string? Barcode = null,
    double? Weight = null,
    string? Unit = null,
    bool? Stable = null,
    int LatencyMs = 0,
    int Decimals = 3);

/// <summary>设备通信与交互日志项契约（双向握手与工控交互一等公民）。</summary>
public sealed record DeviceLogItem(
    long LogId,
    string? CorrelationId,
    string DeviceId,
    string? StationId,
    string InteractionType,
    string Direction,
    string Status,
    int DurationMs,
    string? PayloadSummary,
    string? Detail,
    DateTimeOffset OccurredAtUtc,
    string? Barcode = null,
    string? RawData = null);

/// <summary>设备日志分页检索响应。</summary>
public sealed record DeviceLogPageResponse(
    IReadOnlyList<DeviceLogItem> Items,
    int Page,
    int PageSize,
    int TotalCount);

/// <summary>设备日志顶栏关键指标统计。</summary>
public sealed record DeviceLogStatisticsResponse(
    int TodayTotal,
    int AvgScanLatencyMs,
    int AvgScaleLatencyMs,
    int WatchdogRescueCount);

/// <summary>设备重连请求响应。</summary>
public sealed record DeviceReconnectResponse(
    bool Success,
    string DeviceId,
    string Message);


