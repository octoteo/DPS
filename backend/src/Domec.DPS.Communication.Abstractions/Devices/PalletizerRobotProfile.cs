namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 四轴双区码垛机械手专用通信契约（依据《码垛机信号交互V1.2》）。
/// 包含：
/// 1. A/B 双工位对称任务交互区（取料位/预放位/目标位三组空间坐标、箱号、垛号、层箱计数、吸盘数及校验与状态回读）；
/// 2. 上位机读写区（1Hz 在线心跳看门狗与 1~20 号垛台状态矩阵）；
/// 3. PLC 状态与报警区（机械手在线/运行状态、四轴实时坐标、当前码垛进度、A/B区 100 位停机/警告报警位数组、模态弹窗闭环）。
/// </summary>
public static class PalletizerRobotProfile
{
    public const string ProfileId = "PalletizerRobot.V1";

    /// <summary>A区任务交互区（上位机下发与 PLC 回复）。</summary>
    public static class TaskA
    {
        // 上位机发送
        public static readonly DevicePoint<bool> Request =
            new(new DevicePointKey(ProfileId, "Task.A.Request"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<int> CommandId =
            new(new DevicePointKey(ProfileId, "Task.A.CommandId"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PickCoordX =
            new(new DevicePointKey(ProfileId, "Task.A.PickCoordX"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PickCoordY =
            new(new DevicePointKey(ProfileId, "Task.A.PickCoordY"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PickCoordZ =
            new(new DevicePointKey(ProfileId, "Task.A.PickCoordZ"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PickCoordR =
            new(new DevicePointKey(ProfileId, "Task.A.PickCoordR"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PrePlaceCoordX =
            new(new DevicePointKey(ProfileId, "Task.A.PrePlaceCoordX"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PrePlaceCoordY =
            new(new DevicePointKey(ProfileId, "Task.A.PrePlaceCoordY"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PrePlaceCoordZ =
            new(new DevicePointKey(ProfileId, "Task.A.PrePlaceCoordZ"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PrePlaceCoordR =
            new(new DevicePointKey(ProfileId, "Task.A.PrePlaceCoordR"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> TargetCoordX =
            new(new DevicePointKey(ProfileId, "Task.A.TargetCoordX"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> TargetCoordY =
            new(new DevicePointKey(ProfileId, "Task.A.TargetCoordY"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> TargetCoordZ =
            new(new DevicePointKey(ProfileId, "Task.A.TargetCoordZ"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> TargetCoordR =
            new(new DevicePointKey(ProfileId, "Task.A.TargetCoordR"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> BoxCode =
            new(new DevicePointKey(ProfileId, "Task.A.BoxCode"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> PalletCode =
            new(new DevicePointKey(ProfileId, "Task.A.PalletCode"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<int> TargetLayer =
            new(new DevicePointKey(ProfileId, "Task.A.TargetLayer"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<int> TargetBox =
            new(new DevicePointKey(ProfileId, "Task.A.TargetBox"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<int> TotalLayers =
            new(new DevicePointKey(ProfileId, "Task.A.TotalLayers"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<int> TotalBoxes =
            new(new DevicePointKey(ProfileId, "Task.A.TotalBoxes"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<int> SuctionCups =
            new(new DevicePointKey(ProfileId, "Task.A.SuctionCups"), DeviceAccess.WriteOnly);

        // PLC 回复
        public static readonly DevicePoint<bool> ReplyRequest =
            new(new DevicePointKey(ProfileId, "Task.A.ReplyRequest"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> ReplyCommandId =
            new(new DevicePointKey(ProfileId, "Task.A.ReplyCommandId"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPickCoordX =
            new(new DevicePointKey(ProfileId, "Task.A.EchoPickCoordX"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPickCoordY =
            new(new DevicePointKey(ProfileId, "Task.A.EchoPickCoordY"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPickCoordZ =
            new(new DevicePointKey(ProfileId, "Task.A.EchoPickCoordZ"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPickCoordR =
            new(new DevicePointKey(ProfileId, "Task.A.EchoPickCoordR"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPrePlaceCoordX =
            new(new DevicePointKey(ProfileId, "Task.A.EchoPrePlaceCoordX"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPrePlaceCoordY =
            new(new DevicePointKey(ProfileId, "Task.A.EchoPrePlaceCoordY"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPrePlaceCoordZ =
            new(new DevicePointKey(ProfileId, "Task.A.EchoPrePlaceCoordZ"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPrePlaceCoordR =
            new(new DevicePointKey(ProfileId, "Task.A.EchoPrePlaceCoordR"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoTargetCoordX =
            new(new DevicePointKey(ProfileId, "Task.A.EchoTargetCoordX"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoTargetCoordY =
            new(new DevicePointKey(ProfileId, "Task.A.EchoTargetCoordY"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoTargetCoordZ =
            new(new DevicePointKey(ProfileId, "Task.A.EchoTargetCoordZ"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoTargetCoordR =
            new(new DevicePointKey(ProfileId, "Task.A.EchoTargetCoordR"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<string> EchoBoxCode =
            new(new DevicePointKey(ProfileId, "Task.A.EchoBoxCode"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<string> EchoPalletCode =
            new(new DevicePointKey(ProfileId, "Task.A.EchoPalletCode"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> EchoTargetLayer =
            new(new DevicePointKey(ProfileId, "Task.A.EchoTargetLayer"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> EchoTargetBox =
            new(new DevicePointKey(ProfileId, "Task.A.EchoTargetBox"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> EchoTotalLayers =
            new(new DevicePointKey(ProfileId, "Task.A.EchoTotalLayers"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> EchoTotalBoxes =
            new(new DevicePointKey(ProfileId, "Task.A.EchoTotalBoxes"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> EchoSuctionCups =
            new(new DevicePointKey(ProfileId, "Task.A.EchoSuctionCups"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> TaskStatus =
            new(new DevicePointKey(ProfileId, "Task.A.TaskStatus"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> ErrorCode =
            new(new DevicePointKey(ProfileId, "Task.A.ErrorCode"), DeviceAccess.ReadObserve);
    }

    /// <summary>B区任务交互区（上位机下发与 PLC 回复，结构与 A 区完全对称）。</summary>
    public static class TaskB
    {
        // 上位机发送
        public static readonly DevicePoint<bool> Request =
            new(new DevicePointKey(ProfileId, "Task.B.Request"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<int> CommandId =
            new(new DevicePointKey(ProfileId, "Task.B.CommandId"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PickCoordX =
            new(new DevicePointKey(ProfileId, "Task.B.PickCoordX"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PickCoordY =
            new(new DevicePointKey(ProfileId, "Task.B.PickCoordY"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PickCoordZ =
            new(new DevicePointKey(ProfileId, "Task.B.PickCoordZ"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PickCoordR =
            new(new DevicePointKey(ProfileId, "Task.B.PickCoordR"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PrePlaceCoordX =
            new(new DevicePointKey(ProfileId, "Task.B.PrePlaceCoordX"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PrePlaceCoordY =
            new(new DevicePointKey(ProfileId, "Task.B.PrePlaceCoordY"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PrePlaceCoordZ =
            new(new DevicePointKey(ProfileId, "Task.B.PrePlaceCoordZ"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> PrePlaceCoordR =
            new(new DevicePointKey(ProfileId, "Task.B.PrePlaceCoordR"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> TargetCoordX =
            new(new DevicePointKey(ProfileId, "Task.B.TargetCoordX"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> TargetCoordY =
            new(new DevicePointKey(ProfileId, "Task.B.TargetCoordY"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> TargetCoordZ =
            new(new DevicePointKey(ProfileId, "Task.B.TargetCoordZ"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<double> TargetCoordR =
            new(new DevicePointKey(ProfileId, "Task.B.TargetCoordR"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> BoxCode =
            new(new DevicePointKey(ProfileId, "Task.B.BoxCode"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> PalletCode =
            new(new DevicePointKey(ProfileId, "Task.B.PalletCode"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<int> TargetLayer =
            new(new DevicePointKey(ProfileId, "Task.B.TargetLayer"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<int> TargetBox =
            new(new DevicePointKey(ProfileId, "Task.B.TargetBox"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<int> TotalLayers =
            new(new DevicePointKey(ProfileId, "Task.B.TotalLayers"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<int> TotalBoxes =
            new(new DevicePointKey(ProfileId, "Task.B.TotalBoxes"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<int> SuctionCups =
            new(new DevicePointKey(ProfileId, "Task.B.SuctionCups"), DeviceAccess.WriteOnly);

        // PLC 回复
        public static readonly DevicePoint<bool> ReplyRequest =
            new(new DevicePointKey(ProfileId, "Task.B.ReplyRequest"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> ReplyCommandId =
            new(new DevicePointKey(ProfileId, "Task.B.ReplyCommandId"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPickCoordX =
            new(new DevicePointKey(ProfileId, "Task.B.EchoPickCoordX"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPickCoordY =
            new(new DevicePointKey(ProfileId, "Task.B.EchoPickCoordY"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPickCoordZ =
            new(new DevicePointKey(ProfileId, "Task.B.EchoPickCoordZ"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPickCoordR =
            new(new DevicePointKey(ProfileId, "Task.B.EchoPickCoordR"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPrePlaceCoordX =
            new(new DevicePointKey(ProfileId, "Task.B.EchoPrePlaceCoordX"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPrePlaceCoordY =
            new(new DevicePointKey(ProfileId, "Task.B.EchoPrePlaceCoordY"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPrePlaceCoordZ =
            new(new DevicePointKey(ProfileId, "Task.B.EchoPrePlaceCoordZ"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoPrePlaceCoordR =
            new(new DevicePointKey(ProfileId, "Task.B.EchoPrePlaceCoordR"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoTargetCoordX =
            new(new DevicePointKey(ProfileId, "Task.B.EchoTargetCoordX"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoTargetCoordY =
            new(new DevicePointKey(ProfileId, "Task.B.EchoTargetCoordY"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoTargetCoordZ =
            new(new DevicePointKey(ProfileId, "Task.B.EchoTargetCoordZ"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> EchoTargetCoordR =
            new(new DevicePointKey(ProfileId, "Task.B.EchoTargetCoordR"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<string> EchoBoxCode =
            new(new DevicePointKey(ProfileId, "Task.B.EchoBoxCode"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<string> EchoPalletCode =
            new(new DevicePointKey(ProfileId, "Task.B.EchoPalletCode"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> EchoTargetLayer =
            new(new DevicePointKey(ProfileId, "Task.B.EchoTargetLayer"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> EchoTargetBox =
            new(new DevicePointKey(ProfileId, "Task.B.EchoTargetBox"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> EchoTotalLayers =
            new(new DevicePointKey(ProfileId, "Task.B.EchoTotalLayers"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> EchoTotalBoxes =
            new(new DevicePointKey(ProfileId, "Task.B.EchoTotalBoxes"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> EchoSuctionCups =
            new(new DevicePointKey(ProfileId, "Task.B.EchoSuctionCups"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> TaskStatus =
            new(new DevicePointKey(ProfileId, "Task.B.TaskStatus"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<int> ErrorCode =
            new(new DevicePointKey(ProfileId, "Task.B.ErrorCode"), DeviceAccess.ReadObserve);
    }

    /// <summary>上位机读写区（看门狗与 1~20 垛位配方矩阵）。</summary>
    public static class Host
    {
        /// <summary>上位机在线状态（每秒置 1 心跳）。</summary>
        public static readonly DevicePoint<int> Heartbeat =
            new(new DevicePointKey(ProfileId, "Watchdog.Heartbeat"), DeviceAccess.WriteOnly);

        /// <summary>1~20 垛编号数组（1-10:A区，11-20:B区）。</summary>
        public static readonly DevicePoint<string[]> PalletCodes =
            new(new DevicePointKey(ProfileId, "PalletStation.Codes"), DeviceAccess.WriteOnly);

        /// <summary>1~20 垛状态数组。</summary>
        public static readonly DevicePoint<bool[]> PalletStatuses =
            new(new DevicePointKey(ProfileId, "PalletStation.Statuses"), DeviceAccess.WriteOnly);

        /// <summary>1~20 垛总层数数组。</summary>
        public static readonly DevicePoint<int[]> PalletTotalLayers =
            new(new DevicePointKey(ProfileId, "PalletStation.TotalLayers"), DeviceAccess.WriteOnly);

        /// <summary>1~20 垛总箱数数组。</summary>
        public static readonly DevicePoint<int[]> PalletTotalBoxes =
            new(new DevicePointKey(ProfileId, "PalletStation.TotalBoxes"), DeviceAccess.WriteOnly);

        /// <summary>1~20 垛当前层数数组。</summary>
        public static readonly DevicePoint<int[]> PalletCurrentLayers =
            new(new DevicePointKey(ProfileId, "PalletStation.CurrentLayers"), DeviceAccess.WriteOnly);

        /// <summary>1~20 垛当前箱数数组。</summary>
        public static readonly DevicePoint<int[]> PalletCurrentBoxes =
            new(new DevicePointKey(ProfileId, "PalletStation.CurrentBoxes"), DeviceAccess.WriteOnly);
    }

    /// <summary>PLC 状态变量区（遥测、坐标、报警与弹窗）。</summary>
    public static class Status
    {
        /// <summary>机械手在线状态（0:离线 1:在线）。</summary>
        public static readonly DevicePoint<bool> Online =
            new(new DevicePointKey(ProfileId, "Status.Online"), DeviceAccess.ReadObserve);

        /// <summary>机械手运行状态。</summary>
        public static readonly DevicePoint<int> RunState =
            new(new DevicePointKey(ProfileId, "Status.RunState"), DeviceAccess.ReadObserve);

        /// <summary>X轴当前实际坐标。</summary>
        public static readonly DevicePoint<double> ActualX =
            new(new DevicePointKey(ProfileId, "Position.ActualX"), DeviceAccess.ReadObserve);

        /// <summary>Y轴当前实际坐标。</summary>
        public static readonly DevicePoint<double> ActualY =
            new(new DevicePointKey(ProfileId, "Position.ActualY"), DeviceAccess.ReadObserve);

        /// <summary>Z轴当前实际坐标。</summary>
        public static readonly DevicePoint<double> ActualZ =
            new(new DevicePointKey(ProfileId, "Position.ActualZ"), DeviceAccess.ReadObserve);

        /// <summary>R轴当前实际坐标。</summary>
        public static readonly DevicePoint<double> ActualR =
            new(new DevicePointKey(ProfileId, "Position.ActualR"), DeviceAccess.ReadObserve);

        /// <summary>当前工作码垛编号。</summary>
        public static readonly DevicePoint<string> CurrentPalletCode =
            new(new DevicePointKey(ProfileId, "Pallet.CurrentCode"), DeviceAccess.ReadObserve);

        /// <summary>当前垛总层数。</summary>
        public static readonly DevicePoint<int> CurrentTotalLayers =
            new(new DevicePointKey(ProfileId, "Pallet.CurrentTotalLayers"), DeviceAccess.ReadObserve);

        /// <summary>当前垛总箱数。</summary>
        public static readonly DevicePoint<int> CurrentTotalBoxes =
            new(new DevicePointKey(ProfileId, "Pallet.CurrentTotalBoxes"), DeviceAccess.ReadObserve);

        /// <summary>当前已码层数。</summary>
        public static readonly DevicePoint<int> CurrentLayer =
            new(new DevicePointKey(ProfileId, "Pallet.CurrentLayer"), DeviceAccess.ReadObserve);

        /// <summary>当前已码箱数。</summary>
        public static readonly DevicePoint<int> CurrentBox =
            new(new DevicePointKey(ProfileId, "Pallet.CurrentBox"), DeviceAccess.ReadObserve);

        /// <summary>A区停机报警位数组（0..100）。</summary>
        public static readonly DevicePoint<bool[]> AStopAlarms =
            new(new DevicePointKey(ProfileId, "Alarm.A.StopAlarms"), DeviceAccess.ReadObserve);

        /// <summary>A区警告报警位数组（0..100）。</summary>
        public static readonly DevicePoint<bool[]> AWarningAlarms =
            new(new DevicePointKey(ProfileId, "Alarm.A.WarningAlarms"), DeviceAccess.ReadObserve);

        /// <summary>B区停机报警位数组（0..100）。</summary>
        public static readonly DevicePoint<bool[]> BStopAlarms =
            new(new DevicePointKey(ProfileId, "Alarm.B.StopAlarms"), DeviceAccess.ReadObserve);

        /// <summary>B区警告报警位数组（0..100）。</summary>
        public static readonly DevicePoint<bool[]> BWarningAlarms =
            new(new DevicePointKey(ProfileId, "Alarm.B.WarningAlarms"), DeviceAccess.ReadObserve);

        /// <summary>A区模态报警弹窗请求。</summary>
        public static readonly DevicePoint<bool> ADialog =
            new(new DevicePointKey(ProfileId, "Alarm.A.Dialog"), DeviceAccess.ReadObserve);

        /// <summary>A区报警弹窗“是”确认按钮响应。</summary>
        public static readonly DevicePoint<bool> AConfirmBtn =
            new(new DevicePointKey(ProfileId, "Alarm.A.ConfirmBtn"), DeviceAccess.ReadWrite);

        /// <summary>A区报警弹窗“否”取消按钮响应。</summary>
        public static readonly DevicePoint<bool> ACancelBtn =
            new(new DevicePointKey(ProfileId, "Alarm.A.CancelBtn"), DeviceAccess.ReadWrite);

        /// <summary>A区机械手当前抓取箱号。</summary>
        public static readonly DevicePoint<string> ACurrentBoxCode =
            new(new DevicePointKey(ProfileId, "Status.A.CurrentBoxCode"), DeviceAccess.ReadObserve);

        /// <summary>B区模态报警弹窗请求。</summary>
        public static readonly DevicePoint<bool> BDialog =
            new(new DevicePointKey(ProfileId, "Alarm.B.Dialog"), DeviceAccess.ReadObserve);

        /// <summary>B区报警弹窗“是”确认按钮响应。</summary>
        public static readonly DevicePoint<bool> BConfirmBtn =
            new(new DevicePointKey(ProfileId, "Alarm.B.ConfirmBtn"), DeviceAccess.ReadWrite);

        /// <summary>B区报警弹窗“否”取消按钮响应。</summary>
        public static readonly DevicePoint<bool> BCancelBtn =
            new(new DevicePointKey(ProfileId, "Alarm.B.CancelBtn"), DeviceAccess.ReadWrite);

        /// <summary>B区机械手当前抓取箱号。</summary>
        public static readonly DevicePoint<string> BCurrentBoxCode =
            new(new DevicePointKey(ProfileId, "Status.B.CurrentBoxCode"), DeviceAccess.ReadObserve);
    }

    /// <summary>
    /// 标准现场 OPC UA 符号节点字典（对齐《码垛机信号交互V1.2》）。
    /// Key: 逻辑点位名；Value: OPC UA 符号 NodeId。
    /// </summary>
    public static IReadOnlyDictionary<string, string> DefaultOpcUaNodeIds { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // A区任务发送
        ["Task.A.Request"] = "ns=2;s=A区命令发送.PC发送命令请求",
        ["Task.A.CommandId"] = "ns=2;s=A区命令发送.PC发送命令号",
        ["Task.A.PickCoordX"] = "ns=2;s=A区命令发送.发送X轴取料位坐标",
        ["Task.A.PickCoordY"] = "ns=2;s=A区命令发送.发送Y轴取料位坐标",
        ["Task.A.PickCoordZ"] = "ns=2;s=A区命令发送.发送Z轴取料位坐标",
        ["Task.A.PickCoordR"] = "ns=2;s=A区命令发送.发送R轴取料位坐标",
        ["Task.A.PrePlaceCoordX"] = "ns=2;s=A区命令发送.发送X轴预放位坐标",
        ["Task.A.PrePlaceCoordY"] = "ns=2;s=A区命令发送.发送Y轴预放位坐标",
        ["Task.A.PrePlaceCoordZ"] = "ns=2;s=A区命令发送.发送Z轴预放位坐标",
        ["Task.A.PrePlaceCoordR"] = "ns=2;s=A区命令发送.发送R轴预放位坐标",
        ["Task.A.TargetCoordX"] = "ns=2;s=A区命令发送.发送X轴目标位坐标",
        ["Task.A.TargetCoordY"] = "ns=2;s=A区命令发送.发送Y轴目标位坐标",
        ["Task.A.TargetCoordZ"] = "ns=2;s=A区命令发送.发送Z轴目标位坐标",
        ["Task.A.TargetCoordR"] = "ns=2;s=A区命令发送.发送R轴目标位坐标",
        ["Task.A.BoxCode"] = "ns=2;s=A区命令发送.发送箱号",
        ["Task.A.PalletCode"] = "ns=2;s=A区命令发送.发送垛编号",
        ["Task.A.TargetLayer"] = "ns=2;s=A区命令发送.发送目标层数",
        ["Task.A.TargetBox"] = "ns=2;s=A区命令发送.发送目标箱数",
        ["Task.A.TotalLayers"] = "ns=2;s=A区命令发送.发送目标总层数",
        ["Task.A.TotalBoxes"] = "ns=2;s=A区命令发送.发送目标总箱数",
        ["Task.A.SuctionCups"] = "ns=2;s=A区命令发送.发送吸盘数量",

        // A区任务回复
        ["Task.A.ReplyRequest"] = "ns=2;s=A区命令回复.PLC回复命令请求",
        ["Task.A.ReplyCommandId"] = "ns=2;s=A区命令回复.PLC回复命令号",
        ["Task.A.EchoPickCoordX"] = "ns=2;s=A区命令回复.接收X轴取料位坐标",
        ["Task.A.EchoPickCoordY"] = "ns=2;s=A区命令回复.接收Y轴取料位坐标",
        ["Task.A.EchoPickCoordZ"] = "ns=2;s=A区命令回复.接收Z轴取料位坐标",
        ["Task.A.EchoPickCoordR"] = "ns=2;s=A区命令回复.接收R轴取料位坐标",
        ["Task.A.EchoPrePlaceCoordX"] = "ns=2;s=A区命令回复.接收X轴预放位坐标",
        ["Task.A.EchoPrePlaceCoordY"] = "ns=2;s=A区命令回复.接收Y轴预放位坐标",
        ["Task.A.EchoPrePlaceCoordZ"] = "ns=2;s=A区命令回复.接收Z轴预放位坐标",
        ["Task.A.EchoPrePlaceCoordR"] = "ns=2;s=A区命令回复.接收R轴预放位坐标",
        ["Task.A.EchoTargetCoordX"] = "ns=2;s=A区命令回复.接收X轴目标位坐标",
        ["Task.A.EchoTargetCoordY"] = "ns=2;s=A区命令回复.接收Y轴目标位坐标",
        ["Task.A.EchoTargetCoordZ"] = "ns=2;s=A区命令回复.接收Z轴目标位坐标",
        ["Task.A.EchoTargetCoordR"] = "ns=2;s=A区命令回复.接收R轴目标位坐标",
        ["Task.A.EchoBoxCode"] = "ns=2;s=A区命令回复.接收箱号",
        ["Task.A.EchoPalletCode"] = "ns=2;s=A区命令回复.接收垛编号",
        ["Task.A.EchoTargetLayer"] = "ns=2;s=A区命令回复.接收目标层数",
        ["Task.A.EchoTargetBox"] = "ns=2;s=A区命令回复.接收目标箱数",
        ["Task.A.EchoTotalLayers"] = "ns=2;s=A区命令回复.接收目标总层数",
        ["Task.A.EchoTotalBoxes"] = "ns=2;s=A区命令回复.接收目标总箱数",
        ["Task.A.EchoSuctionCups"] = "ns=2;s=A区命令回复.接收吸盘数量",
        ["Task.A.TaskStatus"] = "ns=2;s=A区命令回复.PLC回复任务状态",
        ["Task.A.ErrorCode"] = "ns=2;s=A区命令回复.PLC反馈错误",

        // B区任务发送
        ["Task.B.Request"] = "ns=2;s=B区命令发送.PC发送命令请求",
        ["Task.B.CommandId"] = "ns=2;s=B区命令发送.PC发送命令号",
        ["Task.B.PickCoordX"] = "ns=2;s=B区命令发送.发送X轴取料位坐标",
        ["Task.B.PickCoordY"] = "ns=2;s=B区命令发送.发送Y轴取料位坐标",
        ["Task.B.PickCoordZ"] = "ns=2;s=B区命令发送.发送Z轴取料位坐标",
        ["Task.B.PickCoordR"] = "ns=2;s=B区命令发送.发送R轴取料位坐标",
        ["Task.B.PrePlaceCoordX"] = "ns=2;s=B区命令发送.发送X轴预放位坐标",
        ["Task.B.PrePlaceCoordY"] = "ns=2;s=B区命令发送.发送Y轴预放位坐标",
        ["Task.B.PrePlaceCoordZ"] = "ns=2;s=B区命令发送.发送Z轴预放位坐标",
        ["Task.B.PrePlaceCoordR"] = "ns=2;s=B区命令发送.发送R轴预放位坐标",
        ["Task.B.TargetCoordX"] = "ns=2;s=B区命令发送.发送X轴目标位坐标",
        ["Task.B.TargetCoordY"] = "ns=2;s=B区命令发送.发送Y轴目标位坐标",
        ["Task.B.TargetCoordZ"] = "ns=2;s=B区命令发送.发送Z轴目标位坐标",
        ["Task.B.TargetCoordR"] = "ns=2;s=B区命令发送.发送R轴目标位坐标",
        ["Task.B.BoxCode"] = "ns=2;s=B区命令发送.发送箱号",
        ["Task.B.PalletCode"] = "ns=2;s=B区命令发送.发送垛编号",
        ["Task.B.TargetLayer"] = "ns=2;s=B区命令发送.发送目标层数",
        ["Task.B.TargetBox"] = "ns=2;s=B区命令发送.发送目标箱数",
        ["Task.B.TotalLayers"] = "ns=2;s=B区命令发送.发送目标总层数",
        ["Task.B.TotalBoxes"] = "ns=2;s=B区命令发送.发送目标总箱数",
        ["Task.B.SuctionCups"] = "ns=2;s=B区命令发送.发送吸盘数量",

        // B区任务回复
        ["Task.B.ReplyRequest"] = "ns=2;s=B区命令回复.PLC回复命令请求",
        ["Task.B.ReplyCommandId"] = "ns=2;s=B区命令回复.PLC回复命令号",
        ["Task.B.EchoPickCoordX"] = "ns=2;s=B区命令回复.接收X轴取料位坐标",
        ["Task.B.EchoPickCoordY"] = "ns=2;s=B区命令回复.接收Y轴取料位坐标",
        ["Task.B.EchoPickCoordZ"] = "ns=2;s=B区命令回复.接收Z轴取料位坐标",
        ["Task.B.EchoPickCoordR"] = "ns=2;s=B区命令回复.接收R轴取料位坐标",
        ["Task.B.EchoPrePlaceCoordX"] = "ns=2;s=B区命令回复.接收X轴预放位坐标",
        ["Task.B.EchoPrePlaceCoordY"] = "ns=2;s=B区命令回复.接收Y轴预放位坐标",
        ["Task.B.EchoPrePlaceCoordZ"] = "ns=2;s=B区命令回复.接收Z轴预放位坐标",
        ["Task.B.EchoPrePlaceCoordR"] = "ns=2;s=B区命令回复.接收R轴预放位坐标",
        ["Task.B.EchoTargetCoordX"] = "ns=2;s=B区命令回复.接收X轴目标位坐标",
        ["Task.B.EchoTargetCoordY"] = "ns=2;s=B区命令回复.接收Y轴目标位坐标",
        ["Task.B.EchoTargetCoordZ"] = "ns=2;s=B区命令回复.接收Z轴目标位坐标",
        ["Task.B.EchoTargetCoordR"] = "ns=2;s=B区命令回复.接收R轴目标位坐标",
        ["Task.B.EchoBoxCode"] = "ns=2;s=B区命令回复.接收箱号",
        ["Task.B.EchoPalletCode"] = "ns=2;s=B区命令回复.接收垛编号",
        ["Task.B.EchoTargetLayer"] = "ns=2;s=B区命令回复.接收目标层数",
        ["Task.B.EchoTargetBox"] = "ns=2;s=B区命令回复.接收目标箱数",
        ["Task.B.EchoTotalLayers"] = "ns=2;s=B区命令回复.接收目标总层数",
        ["Task.B.EchoTotalBoxes"] = "ns=2;s=B区命令回复.接收目标总箱数",
        ["Task.B.EchoSuctionCups"] = "ns=2;s=B区命令回复.接收吸盘数量",
        ["Task.B.TaskStatus"] = "ns=2;s=B区命令回复.PLC回复任务状态",
        ["Task.B.ErrorCode"] = "ns=2;s=B区命令回复.PLC反馈错误",

        // 上位机读写变量
        ["Watchdog.Heartbeat"] = "ns=2;s=上位机读写变量.上位机在线状态",
        ["PalletStation.Codes"] = "ns=2;s=上位机读写变量.垛编号",
        ["PalletStation.Statuses"] = "ns=2;s=上位机读写变量.垛状态",
        ["PalletStation.TotalLayers"] = "ns=2;s=上位机读写变量.垛总层数",
        ["PalletStation.TotalBoxes"] = "ns=2;s=上位机读写变量.垛总箱数",
        ["PalletStation.CurrentLayers"] = "ns=2;s=上位机读写变量.垛当前层数",
        ["PalletStation.CurrentBoxes"] = "ns=2;s=上位机读写变量.垛当前箱数",

        // PLC状态变量
        ["Status.Online"] = "ns=2;s=PLC状态变量.机械手在线状态",
        ["Status.RunState"] = "ns=2;s=PLC状态变量.机械手运行状态",
        ["Position.ActualX"] = "ns=2;s=PLC状态变量.X轴当前坐标",
        ["Position.ActualY"] = "ns=2;s=PLC状态变量.Y轴当前坐标",
        ["Position.ActualZ"] = "ns=2;s=PLC状态变量.Z轴当前坐标",
        ["Position.ActualR"] = "ns=2;s=PLC状态变量.R轴当前坐标",
        ["Pallet.CurrentCode"] = "ns=2;s=PLC状态变量.当前码垛编号",
        ["Pallet.CurrentTotalLayers"] = "ns=2;s=PLC状态变量.当前垛总层数",
        ["Pallet.CurrentTotalBoxes"] = "ns=2;s=PLC状态变量.当前垛总箱数",
        ["Pallet.CurrentLayer"] = "ns=2;s=PLC状态变量.当前码层数",
        ["Pallet.CurrentBox"] = "ns=2;s=PLC状态变量.当前码箱数",
        ["Alarm.A.StopAlarms"] = "ns=2;s=PLC状态变量.A区停机报警",
        ["Alarm.A.WarningAlarms"] = "ns=2;s=PLC状态变量.A区警告报警",
        ["Alarm.B.StopAlarms"] = "ns=2;s=PLC状态变量.B区停机报警",
        ["Alarm.B.WarningAlarms"] = "ns=2;s=PLC状态变量.B区警告报警",
        ["Alarm.A.Dialog"] = "ns=2;s=PLC状态变量.A区报警弹窗",
        ["Alarm.A.ConfirmBtn"] = "ns=2;s=PLC状态变量.A区报警弹窗是按钮",
        ["Alarm.A.CancelBtn"] = "ns=2;s=PLC状态变量.A区报警弹窗否按钮",
        ["Status.A.CurrentBoxCode"] = "ns=2;s=PLC状态变量.A区机械手当前箱号",
        ["Alarm.B.Dialog"] = "ns=2;s=PLC状态变量.B区报警弹窗",
        ["Alarm.B.ConfirmBtn"] = "ns=2;s=PLC状态变量.B区报警弹窗是按钮",
        ["Alarm.B.CancelBtn"] = "ns=2;s=PLC状态变量.B区报警弹窗否按钮",
        ["Status.B.CurrentBoxCode"] = "ns=2;s=PLC状态变量.B区机械手当前箱号",
    };

    /// <summary>Profile 描述符（供 Binding 编译校验与点位枚举）。</summary>
    public static DeviceProfileDescriptor Descriptor { get; } = new(
        ProfileId,
        "V1",
        [
            // Task A 发送
            new DevicePointDefinition("Task.A.Request", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Task.A.CommandId", DeviceAccess.WriteOnly, typeof(int)),
            new DevicePointDefinition("Task.A.PickCoordX", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.A.PickCoordY", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.A.PickCoordZ", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.A.PickCoordR", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.A.PrePlaceCoordX", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.A.PrePlaceCoordY", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.A.PrePlaceCoordZ", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.A.PrePlaceCoordR", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.A.TargetCoordX", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.A.TargetCoordY", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.A.TargetCoordZ", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.A.TargetCoordR", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.A.BoxCode", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Task.A.PalletCode", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Task.A.TargetLayer", DeviceAccess.WriteOnly, typeof(int)),
            new DevicePointDefinition("Task.A.TargetBox", DeviceAccess.WriteOnly, typeof(int)),
            new DevicePointDefinition("Task.A.TotalLayers", DeviceAccess.WriteOnly, typeof(int)),
            new DevicePointDefinition("Task.A.TotalBoxes", DeviceAccess.WriteOnly, typeof(int)),
            new DevicePointDefinition("Task.A.SuctionCups", DeviceAccess.WriteOnly, typeof(int)),

            // Task A 回复
            new DevicePointDefinition("Task.A.ReplyRequest", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Task.A.ReplyCommandId", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.A.EchoPickCoordX", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.A.EchoPickCoordY", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.A.EchoPickCoordZ", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.A.EchoPickCoordR", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.A.EchoPrePlaceCoordX", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.A.EchoPrePlaceCoordY", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.A.EchoPrePlaceCoordZ", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.A.EchoPrePlaceCoordR", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.A.EchoTargetCoordX", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.A.EchoTargetCoordY", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.A.EchoTargetCoordZ", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.A.EchoTargetCoordR", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.A.EchoBoxCode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Task.A.EchoPalletCode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Task.A.EchoTargetLayer", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.A.EchoTargetBox", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.A.EchoTotalLayers", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.A.EchoTotalBoxes", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.A.EchoSuctionCups", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.A.TaskStatus", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.A.ErrorCode", DeviceAccess.ReadObserve, typeof(int)),

            // Task B 发送
            new DevicePointDefinition("Task.B.Request", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Task.B.CommandId", DeviceAccess.WriteOnly, typeof(int)),
            new DevicePointDefinition("Task.B.PickCoordX", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.B.PickCoordY", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.B.PickCoordZ", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.B.PickCoordR", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.B.PrePlaceCoordX", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.B.PrePlaceCoordY", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.B.PrePlaceCoordZ", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.B.PrePlaceCoordR", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.B.TargetCoordX", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.B.TargetCoordY", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.B.TargetCoordZ", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.B.TargetCoordR", DeviceAccess.WriteOnly, typeof(double)),
            new DevicePointDefinition("Task.B.BoxCode", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Task.B.PalletCode", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Task.B.TargetLayer", DeviceAccess.WriteOnly, typeof(int)),
            new DevicePointDefinition("Task.B.TargetBox", DeviceAccess.WriteOnly, typeof(int)),
            new DevicePointDefinition("Task.B.TotalLayers", DeviceAccess.WriteOnly, typeof(int)),
            new DevicePointDefinition("Task.B.TotalBoxes", DeviceAccess.WriteOnly, typeof(int)),
            new DevicePointDefinition("Task.B.SuctionCups", DeviceAccess.WriteOnly, typeof(int)),

            // Task B 回复
            new DevicePointDefinition("Task.B.ReplyRequest", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Task.B.ReplyCommandId", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.B.EchoPickCoordX", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.B.EchoPickCoordY", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.B.EchoPickCoordZ", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.B.EchoPickCoordR", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.B.EchoPrePlaceCoordX", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.B.EchoPrePlaceCoordY", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.B.EchoPrePlaceCoordZ", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.B.EchoPrePlaceCoordR", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.B.EchoTargetCoordX", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.B.EchoTargetCoordY", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.B.EchoTargetCoordZ", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.B.EchoTargetCoordR", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Task.B.EchoBoxCode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Task.B.EchoPalletCode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Task.B.EchoTargetLayer", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.B.EchoTargetBox", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.B.EchoTotalLayers", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.B.EchoTotalBoxes", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.B.EchoSuctionCups", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.B.TaskStatus", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Task.B.ErrorCode", DeviceAccess.ReadObserve, typeof(int)),

            // 上位机读写
            new DevicePointDefinition("Watchdog.Heartbeat", DeviceAccess.WriteOnly, typeof(int)),
            new DevicePointDefinition("PalletStation.Codes", DeviceAccess.WriteOnly, typeof(string[])),
            new DevicePointDefinition("PalletStation.Statuses", DeviceAccess.WriteOnly, typeof(bool[])),
            new DevicePointDefinition("PalletStation.TotalLayers", DeviceAccess.WriteOnly, typeof(int[])),
            new DevicePointDefinition("PalletStation.TotalBoxes", DeviceAccess.WriteOnly, typeof(int[])),
            new DevicePointDefinition("PalletStation.CurrentLayers", DeviceAccess.WriteOnly, typeof(int[])),
            new DevicePointDefinition("PalletStation.CurrentBoxes", DeviceAccess.WriteOnly, typeof(int[])),

            // PLC 状态变量
            new DevicePointDefinition("Status.Online", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Status.RunState", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Position.ActualX", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Position.ActualY", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Position.ActualZ", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Position.ActualR", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Pallet.CurrentCode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Pallet.CurrentTotalLayers", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Pallet.CurrentTotalBoxes", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Pallet.CurrentLayer", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Pallet.CurrentBox", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Alarm.A.StopAlarms", DeviceAccess.ReadObserve, typeof(bool[])),
            new DevicePointDefinition("Alarm.A.WarningAlarms", DeviceAccess.ReadObserve, typeof(bool[])),
            new DevicePointDefinition("Alarm.B.StopAlarms", DeviceAccess.ReadObserve, typeof(bool[])),
            new DevicePointDefinition("Alarm.B.WarningAlarms", DeviceAccess.ReadObserve, typeof(bool[])),
            new DevicePointDefinition("Alarm.A.Dialog", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Alarm.A.ConfirmBtn", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Alarm.A.CancelBtn", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Status.A.CurrentBoxCode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Alarm.B.Dialog", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Alarm.B.ConfirmBtn", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Alarm.B.CancelBtn", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Status.B.CurrentBoxCode", DeviceAccess.ReadObserve, typeof(string)),
        ],
        []);
}
