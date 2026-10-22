namespace Domec.DPS.Tests.E2E.Infrastructure;

/// <summary>
/// 码垛机器人四轴双工区（PalletizerRobot.V1）端到端黑盒测试核心契约与常量规范。
/// 权威依据源自《码垛机信号交互V1.2.xlsx》及 HMI-MANUAL-STATION-SPEC.md。
/// </summary>
public static class PalletizerE2EConstants
{
    // A/B 双工区 20 托盘工位
    public static readonly string[] StationsZoneA =
    [
        "A101", "A102", "A103", "A104", "A105",
        "A106", "A107", "A108", "A109", "A110"
    ];

    public static readonly string[] StationsZoneB =
    [
        "B101", "B102", "B103", "B104", "B105",
        "B106", "B107", "B108", "B109", "B110"
    ];

    public static readonly string[] All20Stations = [.. StationsZoneA, .. StationsZoneB];

    // 工区与机器人标识
    public const string AreaZoneA = "Upper";
    public const string AreaZoneB = "Lower";
    public const string Robot1Id = "Robot1";
    public const string Robot2Id = "Robot2";

    // 受控设备控制命令与标定命令类型
    public static class Commands
    {
        public const string CalibrationSave = "Calibration.Save";
        public const string DeviceStartJog = "Device.StartJog";
        public const string DeviceStopJog = "Device.StopJog";
        public const string DeviceSetSuction = "Device.SetSuction";
        public const string DeviceManualPosition = "Device.ManualPosition";
        public const string DeviceHome = "Device.Home";
        public const string DevicePark = "Device.Park";
        public const string DeviceCalibrate = "Device.Calibrate";
        public const string AcknowledgePlcDialog = "Device.AcknowledgePlcDialog";
    }

    // OPC UA 调度任务指令号
    public static class TaskCommands
    {
        public const int CmdPick = 5;       // 取料任务
        public const int CmdPlace = 15;     // 放料任务
        public const int CmdError = 25;     // 指令错误拒绝
    }

    // PLC 任务推进状态
    public static class TaskStatuses
    {
        public const int PickDone = 10;     // 取料完成 -> HeldByRobot
        public const int PlaceDone = 20;    // 放料完成 -> Placed
        public const int PickFailed = 30;   // 取料失败
    }

    // PLC 15 种底层错误码映射（依据《码垛机信号交互V1.2.xlsx》）
    public static class ErrorCodes
    {
        public const int Success = 0;
        public const int PickedNeedPlace = 100;
        public const int PlacedNeedPick = 110;
        public const int PickCoordInvalid = 120;
        public const int PrePlaceCoordInvalid = 130;
        public const int TargetCoordInvalid = 140;
        public const int PalletStationInvalid = 150;
        public const int TargetLayerError = 160;
        public const int TargetBoxError = 170;
        public const int PalletStationOffline = 180;
        public const int DuplicatePickCommand = 190;
        public const int DuplicatePlaceCommand = 200;
        public const int SuctionCupCountInvalid = 210;
        public const int SuctionPressureFault = 230;
        public const int CommandCodeInvalid = 1000;
    }

    // 运动学与安全标定基准极限
    public static class Kinematics
    {
        public const decimal MinSafeDeltaZ = 150.0m; // 预放位安全抬升高度下限 mm
        public const decimal DefaultSafeDeltaZ = 200.0m;
        public const decimal MinRotationDeg = -180.0m;
        public const decimal MaxRotationDeg = 180.0m;

        // 默认进料抓取点基准绝对坐标
        public const decimal ZoneAPickX = 1200.0m;
        public const decimal ZoneAPickY = 300.0m;
        public const decimal ZoneAPickZ = 850.0m;
        public const decimal ZoneAPickR = 0.0m;

        public const decimal ZoneBPickX = 1200.0m;
        public const decimal ZoneBPickY = -300.0m;
        public const decimal ZoneBPickZ = 850.0m;
        public const decimal ZoneBPickR = 0.0m;
    }
}
