using Domec.DPS.Domain.Production;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

[SugarTable("pick_tasks")]
internal sealed class PickTaskEntity
{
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
        ParseNullable(FinishedAt));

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
    [SugarColumn(ColumnName = "placement_id")] public string PlacementId { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "task_seq", IsNullable = true)] public long? TaskSeq { get; set; }
    [SugarColumn(ColumnName = "status")] public string Status { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "version")] public long Version { get; set; }
    [SugarColumn(ColumnName = "failure_detail", IsNullable = true)] public string? FailureDetail { get; set; }
    [SugarColumn(ColumnName = "created_at")] public string CreatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "updated_at")] public string UpdatedAt { get; set; } = string.Empty;
    [SugarColumn(ColumnName = "finished_at", IsNullable = true)] public string? FinishedAt { get; set; }

    public static PlaceTaskEntity FromDomain(PlaceTask task) => new()
    {
        TaskId = task.Id.ToString("D"),
        Barcode = task.Barcode,
        Area = task.Area.ToString(),
        RobotId = task.RobotId,
        PalletStationId = task.PalletStationId,
        GlobalSequence = task.GlobalSequence,
        LayerNumber = task.LayerNumber,
        PlacementId = task.PlacementId.ToString("D"),
        TaskSeq = task.TaskSeq,
        Status = task.Status.ToString(),
        Version = task.Version,
        FailureDetail = task.FailureDetail,
        CreatedAt = task.CreatedAt.ToString("O"),
        UpdatedAt = task.UpdatedAt.ToString("O"),
        FinishedAt = task.FinishedAt?.ToString("O"),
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
        ParseNullable(FinishedAt));

    private static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);

    private static DateTimeOffset? ParseNullable(string? value) =>
        value is null ? null : Parse(value);
}
