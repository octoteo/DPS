using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Domain.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

[SugarTable("pick_tasks")]
internal sealed class PickTaskEntity
{
    private static readonly JsonSerializerOptions PlanJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [SugarColumn(ColumnName = "task_id", IsPrimaryKey = true)] public string TaskId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "barcode")] public string Barcode { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "area")] public string Area { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "robot_id")] public string RobotId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "pick_req_seq")] public long PickReqSeq { get; set; }
    [SugarColumn(ColumnName = "task_seq", IsNullable = true)] public long? TaskSeq { get; set; }
    [SugarColumn(ColumnName = "status")] public string Status { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "failure_detail", IsNullable = true)] public string? FailureDetail { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "finished_at", IsNullable = true)] public string? FinishedAt { get; set; }

    // 整箱规划快照：进程重启后必须能复算比对，否则机械手镜像校验必然失配。
    [SugarColumn(ColumnName = "pick_coord_x", IsNullable = true)] public double? PickCoordX { get; set; }
    [SugarColumn(ColumnName = "pick_coord_y", IsNullable = true)] public double? PickCoordY { get; set; }
    [SugarColumn(ColumnName = "pick_coord_z", IsNullable = true)] public double? PickCoordZ { get; set; }
    [SugarColumn(ColumnName = "pick_coord_r", IsNullable = true)] public double? PickCoordR { get; set; }
    [SugarColumn(ColumnName = "suction_cups", IsNullable = true)] public int? SuctionCups { get; set; }
    [SugarColumn(ColumnName = "box_length_mm", IsNullable = true)] public double? BoxLengthMm { get; set; }
    [SugarColumn(ColumnName = "box_width_mm", IsNullable = true)] public double? BoxWidthMm { get; set; }
    [SugarColumn(ColumnName = "box_height_mm", IsNullable = true)] public double? BoxHeightMm { get; set; }
    [SugarColumn(ColumnName = "station_id", IsNullable = true)] public string? StationId { get; set; }

    // 抓取位到位关联：机械手状态 10 的信号不带周期，取料完成回写必须能从任务恢复。
    [SugarColumn(ColumnName = "arrival_station_point", IsNullable = true)] public string? ArrivalStationPoint { get; set; }
    [SugarColumn(ColumnName = "arrival_cycle_id", IsNullable = true)] public string? ArrivalCycleId { get; set; }

    // 命令 5 前锁定的整箱放料规划（JSON）：重启后命令 15 必须能按同一规划下发。
    [SugarColumn(ColumnName = "planned_place_json", IsNullable = true)] public string? PlannedPlaceJson { get; set; }

    public static PickTaskEntity FromDomain(PickTask task) => new()
    {
        TaskId = task.Id.ToString("D"),
        Barcode = task.Barcode,
        Area = task.Area.ToString(),
        RobotId = task.RobotId,
        PickReqSeq = task.PickReqSeq,
        TaskSeq = task.TaskSeq,
        Status = task.Status.ToString(),
        Version = task.Version,
        FailureDetail = task.FailureDetail,
        CreatedAt = task.CreatedAt.ToString("O"),
        UpdatedAt = task.UpdatedAt.ToString("O"),
        FinishedAt = task.FinishedAt?.ToString("O"),
        PickCoordX = (double)task.PickCoordX,
        PickCoordY = (double)task.PickCoordY,
        PickCoordZ = (double)task.PickCoordZ,
        PickCoordR = (double)task.PickCoordR,
        SuctionCups = task.SuctionCups,
        BoxLengthMm = task.BoxLengthMm is { } length ? (double)length : null,
        BoxWidthMm = task.BoxWidthMm is { } width ? (double)width : null,
        BoxHeightMm = task.BoxHeightMm is { } height ? (double)height : null,
        StationId = task.StationId,
        ArrivalStationPoint = task.ArrivalStationPoint,
        ArrivalCycleId = task.ArrivalCycleId?.ToString("D"),
        PlannedPlaceJson = task.PlacePlan is null ? null : JsonSerializer.Serialize(task.PlacePlan, PlanJsonOptions),
    };

    public PickTask ToDomain() => PickTask.Rehydrate(
        Guid.Parse(TaskId),
        Barcode,
        Enum.Parse<PalletRoute>(Area, ignoreCase: false),
        RobotId,
        PickReqSeq,
        TaskSeq ?? 0,
        Enum.Parse<RobotTaskStatus>(Status, ignoreCase: false),
        Version,
        FailureDetail,
        Parse(CreatedAt),
        Parse(UpdatedAt),
        ParseNullable(FinishedAt),
        (decimal)(PickCoordX ?? 0d),
        (decimal)(PickCoordY ?? 0d),
        (decimal)(PickCoordZ ?? 0d),
        (decimal)(PickCoordR ?? 0d),
        SuctionCups ?? 1,
        BoxLengthMm is { } length ? (decimal)length : null,
        BoxWidthMm is { } width ? (decimal)width : null,
        BoxHeightMm is { } height ? (decimal)height : null,
        StationId,
        ArrivalStationPoint,
        string.IsNullOrWhiteSpace(ArrivalCycleId) ? null : Guid.Parse(ArrivalCycleId),
        string.IsNullOrWhiteSpace(PlannedPlaceJson) ? null : JsonSerializer.Deserialize<PlacePlan>(PlannedPlaceJson, PlanJsonOptions));

    private static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);

    private static DateTimeOffset? ParseNullable(string? value) =>
        value is null ? null : Parse(value);
}

[SugarTable("place_tasks")]
internal sealed class PlaceTaskEntity
{
    [SugarColumn(ColumnName = "task_id", IsPrimaryKey = true)] public string TaskId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "barcode")] public string Barcode { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "area")] public string Area { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "robot_id")] public string RobotId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "pallet_station_id")] public string PalletStationId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "global_sequence")] public int GlobalSequence { get; set; }
    [SugarColumn(ColumnName = "layer_number")] public int LayerNumber { get; set; }
    // 层内箱序：TargetBox 的权威来源，缺列会让重启后回显值退化为全托序号。
    [SugarColumn(ColumnName = "layer_sequence", IsNullable = true)] public int? LayerSequence { get; set; }
    [SugarColumn(ColumnName = "placement_id")] public string PlacementId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "task_seq", IsNullable = true)] public long? TaskSeq { get; set; }
    [SugarColumn(ColumnName = "status")] public string Status { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "failure_detail", IsNullable = true)] public string? FailureDetail { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "finished_at", IsNullable = true)] public string? FinishedAt { get; set; }

    // 整箱规划快照：重启后必须能复算比对，避免镜像校验假失配。
    [SugarColumn(ColumnName = "pre_place_coord_x", IsNullable = true)] public double? PrePlaceCoordX { get; set; }
    [SugarColumn(ColumnName = "pre_place_coord_y", IsNullable = true)] public double? PrePlaceCoordY { get; set; }
    [SugarColumn(ColumnName = "pre_place_coord_z", IsNullable = true)] public double? PrePlaceCoordZ { get; set; }
    [SugarColumn(ColumnName = "pre_place_coord_r", IsNullable = true)] public double? PrePlaceCoordR { get; set; }
    [SugarColumn(ColumnName = "target_coord_x", IsNullable = true)] public double? TargetCoordX { get; set; }
    [SugarColumn(ColumnName = "target_coord_y", IsNullable = true)] public double? TargetCoordY { get; set; }
    [SugarColumn(ColumnName = "target_coord_z", IsNullable = true)] public double? TargetCoordZ { get; set; }
    [SugarColumn(ColumnName = "target_coord_r", IsNullable = true)] public double? TargetCoordR { get; set; }
    [SugarColumn(ColumnName = "suction_cups", IsNullable = true)] public int? SuctionCups { get; set; }
    [SugarColumn(ColumnName = "pallet_code", IsNullable = true)] public string? PalletCode { get; set; }
    [SugarColumn(ColumnName = "total_layers", IsNullable = true)] public int? TotalLayers { get; set; }
    [SugarColumn(ColumnName = "total_boxes", IsNullable = true)] public int? TotalBoxes { get; set; }
    [SugarColumn(ColumnName = "pallet_cycle_id", IsNullable = true)] public string? PalletCycleId { get; set; }

    public static PlaceTaskEntity FromDomain(PlaceTask task) => new()
    {
        TaskId = task.Id.ToString("D"),
        Barcode = task.Barcode,
        Area = task.Area.ToString(),
        RobotId = task.RobotId,
        PalletStationId = task.PalletStationId,
        GlobalSequence = task.GlobalSequence,
        LayerNumber = task.LayerNumber,
        LayerSequence = task.LayerSequence,
        PlacementId = task.PlacementId.ToString("D"),
        TaskSeq = task.TaskSeq,
        Status = task.Status.ToString(),
        Version = task.Version,
        FailureDetail = task.FailureDetail,
        CreatedAt = task.CreatedAt.ToString("O"),
        UpdatedAt = task.UpdatedAt.ToString("O"),
        FinishedAt = task.FinishedAt?.ToString("O"),
        PrePlaceCoordX = (double)task.PrePlaceCoordX,
        PrePlaceCoordY = (double)task.PrePlaceCoordY,
        PrePlaceCoordZ = (double)task.PrePlaceCoordZ,
        PrePlaceCoordR = (double)task.PrePlaceCoordR,
        TargetCoordX = (double)task.TargetCoordX,
        TargetCoordY = (double)task.TargetCoordY,
        TargetCoordZ = (double)task.TargetCoordZ,
        TargetCoordR = (double)task.TargetCoordR,
        SuctionCups = task.SuctionCups,
        PalletCode = task.PalletCode,
        TotalLayers = task.TotalLayers,
        TotalBoxes = task.TotalBoxes,
        PalletCycleId = task.PalletCycleId?.ToString("D"),
    };

    public PlaceTask ToDomain() => PlaceTask.Rehydrate(
        Guid.Parse(TaskId),
        Barcode,
        Enum.Parse<PalletRoute>(Area, ignoreCase: false),
        RobotId,
        PalletStationId,
        GlobalSequence,
        LayerNumber,
        Guid.Parse(PlacementId),
        TaskSeq ?? 0,
        Enum.Parse<RobotTaskStatus>(Status, ignoreCase: false),
        Version,
        FailureDetail,
        Parse(CreatedAt),
        Parse(UpdatedAt),
        ParseNullable(FinishedAt),
        (decimal)(PrePlaceCoordX ?? 0d),
        (decimal)(PrePlaceCoordY ?? 0d),
        (decimal)(PrePlaceCoordZ ?? 0d),
        (decimal)(PrePlaceCoordR ?? 0d),
        (decimal)(TargetCoordX ?? 0d),
        (decimal)(TargetCoordY ?? 0d),
        (decimal)(TargetCoordZ ?? 0d),
        (decimal)(TargetCoordR ?? 0d),
        SuctionCups ?? 1,
        PalletCode,
        TotalLayers ?? 0,
        TotalBoxes ?? 0,
        string.IsNullOrWhiteSpace(PalletCycleId) ? null : Guid.Parse(PalletCycleId),
        LayerSequence ?? 0);

    private static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);

    private static DateTimeOffset? ParseNullable(string? value) =>
        value is null ? null : Parse(value);
}
