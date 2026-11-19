namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 码垛机器人 PLC 15 种底层故障代码映射契约。
/// 权威事实源依据《码垛机信号交互V1.2》及 docs/architecture/device-communication.md。
/// </summary>
public static class PalletizerErrorCodes
{
    public const int Success = 0;
    public const int ConflictPicked = 100;
    public const int ConflictPlaced = 110;
    public const int PickCoordInvalid = 120;
    public const int PrePlaceCoordInvalid = 130;
    public const int TargetCoordInvalid = 140;
    public const int PalletStationInvalid = 150;
    public const int LayerIndexOutOfRange = 160;
    public const int BoxIndexInvalid = 170;
    public const int PalletStationOffline = 180;
    public const int PalletSensorMissing = 181;
    public const int DuplicatePickCommand = 190;
    public const int DuplicatePlaceCommand = 200;
    public const int SuctionCupCountInvalid = 210;
    public const int SuctionPressureFault = 230;
    public const int CommandCodeInvalid = 1000;

    /// <summary>硬件急停回路断开或物理急停按钮被按下 (P2-2)。</summary>
    public const int EmergencyStopTripped = 1001;

    /// <summary>
    /// DPS 稳定标准错误代码标识映射表（兼容 E2E 常量定义）。
    /// </summary>
    public static readonly IReadOnlyDictionary<int, string> StandardCodeNames = new Dictionary<int, string>
    {
        [Success] = "SUCCESS",
        [ConflictPicked] = "ROBOT_STATE_CONFLICT_PICKED",
        [ConflictPlaced] = "ROBOT_STATE_CONFLICT_PLACED",
        [PickCoordInvalid] = "PICK_COORDINATE_INVALID",
        [PrePlaceCoordInvalid] = "PRE_PLACE_COORDINATE_INVALID",
        [TargetCoordInvalid] = "TARGET_COORDINATE_INVALID",
        [PalletStationInvalid] = "PALLET_STATION_INVALID",
        [LayerIndexOutOfRange] = "LAYER_INDEX_OUT_OF_RANGE",
        [BoxIndexInvalid] = "BOX_INDEX_INVALID",
        [PalletStationOffline] = "PALLET_STATION_OFFLINE",
        [PalletSensorMissing] = "PALLET_SENSOR_MISSING",
        [DuplicatePickCommand] = "DUPLICATE_PICK_COMMAND",
        [DuplicatePlaceCommand] = "DUPLICATE_PLACE_COMMAND",
        [SuctionCupCountInvalid] = "SUCTION_CUP_COUNT_INVALID",
        [SuctionPressureFault] = "SUCTION_PRESSURE_FAULT",
        [CommandCodeInvalid] = "COMMAND_CODE_INVALID",
        [EmergencyStopTripped] = "EMERGENCY_STOP_TRIPPED",
    };

    /// <summary>
    /// 规范简体中文业务故障说明字典。
    /// </summary>
    public static readonly IReadOnlyDictionary<int, string> Descriptions = new Dictionary<int, string>
    {
        [Success] = "正常无故障",
        [ConflictPicked] = "机械手处于已取料状态，需先执行放料任务",
        [ConflictPlaced] = "机械手处于已放料状态，需先执行取料任务",
        [PickCoordInvalid] = "取料位坐标错误或超出软限位",
        [PrePlaceCoordInvalid] = "预放位坐标错误或超出软限位",
        [TargetCoordInvalid] = "目标位坐标错误或超出软限位",
        [PalletStationInvalid] = "目标垛位编号无效或不存在",
        [LayerIndexOutOfRange] = "目标层号超出配方总层数",
        [BoxIndexInvalid] = "目标箱号超出本层最大箱数",
        [PalletStationOffline] = "目标垛处于换托离线保护状态",
        [PalletSensorMissing] = "物理托盘在位感应未触发",
        [DuplicatePickCommand] = "重复收到取料命令",
        [DuplicatePlaceCommand] = "重复收到放料命令",
        [SuctionCupCountInvalid] = "吸盘开启数量配置无效（需1~3）",
        [SuctionPressureFault] = "真空吸盘气压不足或物料脱落报警",
        [CommandCodeInvalid] = "非法控制命令号（仅支持5取料/15放料）",
        [EmergencyStopTripped] = "硬件急停回路断开或急停按钮被按下",
    };

    /// <summary>
    /// 获取错误代码对应的稳定名称。
    /// </summary>
    public static string GetCodeName(int errorCode)
    {
        if (StandardCodeNames.TryGetValue(errorCode, out var codeName))
        {
            return codeName;
        }

        if (errorCode >= 2000 && errorCode <= 2100)
        {
            return $"STOP_ALARM_BIT_{errorCode - 2000}";
        }

        return $"UNKNOWN_PLC_ERROR_{errorCode}";
    }

    /// <summary>
    /// 获取错误代码对应的规范简体中文说明。
    /// </summary>
    public static string GetDescription(int errorCode)
    {
        if (Descriptions.TryGetValue(errorCode, out var description))
        {
            return description;
        }

        if (errorCode >= 2000 && errorCode <= 2100)
        {
            return $"机械手停机报警 (位 {errorCode - 2000})";
        }

        return $"未知专机故障码 ({errorCode})";
    }

    /// <summary>
    /// 判定错误码是否为正常无故障。
    /// </summary>
    public static bool IsSuccess(int errorCode) => errorCode == Success;
}
