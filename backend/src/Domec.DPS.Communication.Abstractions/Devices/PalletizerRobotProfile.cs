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
        // A区专属状态与坐标 (正交体系，读取A区变量)
        public static readonly DevicePoint<bool> AOnline =
            new(new DevicePointKey(ProfileId, "Status.A.Online"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<int> ARunState =
            new(new DevicePointKey(ProfileId, "Status.A.RunState"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<double> AActualX =
            new(new DevicePointKey(ProfileId, "Position.A.ActualX"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<double> AActualY =
            new(new DevicePointKey(ProfileId, "Position.A.ActualY"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<double> AActualZ =
            new(new DevicePointKey(ProfileId, "Position.A.ActualZ"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<double> AActualR =
            new(new DevicePointKey(ProfileId, "Position.A.ActualR"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<string> ACurrentPalletCode =
            new(new DevicePointKey(ProfileId, "Pallet.A.CurrentCode"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<int> ACurrentTotalLayers =
            new(new DevicePointKey(ProfileId, "Pallet.A.CurrentTotalLayers"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<int> ACurrentTotalBoxes =
            new(new DevicePointKey(ProfileId, "Pallet.A.CurrentTotalBoxes"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<int> ACurrentLayer =
            new(new DevicePointKey(ProfileId, "Pallet.A.CurrentLayer"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<int> ACurrentBox =
            new(new DevicePointKey(ProfileId, "Pallet.A.CurrentBox"), DeviceAccess.ReadObserve);

        // B区专属状态与坐标 (正交体系，读取B区变量)
        public static readonly DevicePoint<bool> BOnline =
            new(new DevicePointKey(ProfileId, "Status.B.Online"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<int> BRunState =
            new(new DevicePointKey(ProfileId, "Status.B.RunState"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<double> BActualX =
            new(new DevicePointKey(ProfileId, "Position.B.ActualX"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<double> BActualY =
            new(new DevicePointKey(ProfileId, "Position.B.ActualY"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<double> BActualZ =
            new(new DevicePointKey(ProfileId, "Position.B.ActualZ"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<double> BActualR =
            new(new DevicePointKey(ProfileId, "Position.B.ActualR"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<string> BCurrentPalletCode =
            new(new DevicePointKey(ProfileId, "Pallet.B.CurrentCode"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<int> BCurrentTotalLayers =
            new(new DevicePointKey(ProfileId, "Pallet.B.CurrentTotalLayers"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<int> BCurrentTotalBoxes =
            new(new DevicePointKey(ProfileId, "Pallet.B.CurrentTotalBoxes"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<int> BCurrentLayer =
            new(new DevicePointKey(ProfileId, "Pallet.B.CurrentLayer"), DeviceAccess.ReadObserve);
        public static readonly DevicePoint<int> BCurrentBox =
            new(new DevicePointKey(ProfileId, "Pallet.B.CurrentBox"), DeviceAccess.ReadObserve);

        // 设备上下文兼容别名 (向后兼容已有运行时读取通道)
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

    /// <summary>A区输入IO（%I0.0 ~ %I7.7，现场电气开关与感应检测）。</summary>
    public static class IOAInput
    {
        /// <summary>A区启动按钮 (%I0.0)。</summary>
        public static readonly DevicePoint<bool> Start =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Start"), DeviceAccess.ReadObserve);

        /// <summary>A区停止按钮 (%I0.1)。</summary>
        public static readonly DevicePoint<bool> Stop =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Stop"), DeviceAccess.ReadObserve);

        /// <summary>A区急停按钮 (%I0.2)。</summary>
        public static readonly DevicePoint<bool> EmergencyStop =
            new(new DevicePointKey(ProfileId, "IO.A.Input.EmergencyStop"), DeviceAccess.ReadObserve);

        /// <summary>A区报警复位 (%I0.3)。</summary>
        public static readonly DevicePoint<bool> AlarmReset =
            new(new DevicePointKey(ProfileId, "IO.A.Input.AlarmReset"), DeviceAccess.ReadObserve);

        /// <summary>A区连锁输入 (%I0.4)。</summary>
        public static readonly DevicePoint<bool> Interlock =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Interlock"), DeviceAccess.ReadObserve);

        /// <summary>A区相机检测报警 (%I0.5)。</summary>
        public static readonly DevicePoint<bool> CameraAlarm =
            new(new DevicePointKey(ProfileId, "IO.A.Input.CameraAlarm"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用1 (%I0.6)。</summary>
        public static readonly DevicePoint<bool> Spare1 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare1"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用2 (%I0.7)。</summary>
        public static readonly DevicePoint<bool> Spare2 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare2"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用3 (%I1.0)。</summary>
        public static readonly DevicePoint<bool> Spare3 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare3"), DeviceAccess.ReadObserve);

        /// <summary>A区取料感应 (%I1.1)。</summary>
        public static readonly DevicePoint<bool> MaterialPresent =
            new(new DevicePointKey(ProfileId, "IO.A.Input.MaterialPresent"), DeviceAccess.ReadObserve);

        /// <summary>A区取料下压感应1 (%I1.2)。</summary>
        public static readonly DevicePoint<bool> MaterialPress1 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.MaterialPress1"), DeviceAccess.ReadObserve);

        /// <summary>A区取料下压感应2 (%I1.3)。</summary>
        public static readonly DevicePoint<bool> MaterialPress2 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.MaterialPress2"), DeviceAccess.ReadObserve);

        /// <summary>A101确认按钮 (%I1.4)。</summary>
        public static readonly DevicePoint<bool> A101Confirm =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A101.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>A101清托按钮 (%I1.5)。</summary>
        public static readonly DevicePoint<bool> A101ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A101.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>A101托盘感应 (%I1.6)。</summary>
        public static readonly DevicePoint<bool> A101PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A101.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用4 (%I1.7)。</summary>
        public static readonly DevicePoint<bool> Spare4 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare4"), DeviceAccess.ReadObserve);

        /// <summary>A102确认按钮 (%I2.0)。</summary>
        public static readonly DevicePoint<bool> A102Confirm =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A102.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>A102清托按钮 (%I2.1)。</summary>
        public static readonly DevicePoint<bool> A102ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A102.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>A102托盘感应 (%I2.2)。</summary>
        public static readonly DevicePoint<bool> A102PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A102.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用5 (%I2.3)。</summary>
        public static readonly DevicePoint<bool> Spare5 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare5"), DeviceAccess.ReadObserve);

        /// <summary>A103确认按钮 (%I2.4)。</summary>
        public static readonly DevicePoint<bool> A103Confirm =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A103.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>A103清托按钮 (%I2.5)。</summary>
        public static readonly DevicePoint<bool> A103ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A103.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>A103托盘感应 (%I2.6)。</summary>
        public static readonly DevicePoint<bool> A103PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A103.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用6 (%I2.7)。</summary>
        public static readonly DevicePoint<bool> Spare6 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare6"), DeviceAccess.ReadObserve);

        /// <summary>A104确认按钮 (%I3.0)。</summary>
        public static readonly DevicePoint<bool> A104Confirm =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A104.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>A104清托按钮 (%I3.1)。</summary>
        public static readonly DevicePoint<bool> A104ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A104.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>A104托盘感应 (%I3.2)。</summary>
        public static readonly DevicePoint<bool> A104PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A104.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用7 (%I3.3)。</summary>
        public static readonly DevicePoint<bool> Spare7 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare7"), DeviceAccess.ReadObserve);

        /// <summary>A105确认按钮 (%I3.4)。</summary>
        public static readonly DevicePoint<bool> A105Confirm =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A105.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>A105清托按钮 (%I3.5)。</summary>
        public static readonly DevicePoint<bool> A105ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A105.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>A105托盘感应 (%I3.6)。</summary>
        public static readonly DevicePoint<bool> A105PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A105.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用8 (%I3.7)。</summary>
        public static readonly DevicePoint<bool> Spare8 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare8"), DeviceAccess.ReadObserve);

        /// <summary>A106确认按钮 (%I4.0)。</summary>
        public static readonly DevicePoint<bool> A106Confirm =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A106.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>A106清托按钮 (%I4.1)。</summary>
        public static readonly DevicePoint<bool> A106ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A106.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>A106托盘感应 (%I4.2)。</summary>
        public static readonly DevicePoint<bool> A106PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A106.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用9 (%I4.3)。</summary>
        public static readonly DevicePoint<bool> Spare9 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare9"), DeviceAccess.ReadObserve);

        /// <summary>A107确认按钮 (%I4.4)。</summary>
        public static readonly DevicePoint<bool> A107Confirm =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A107.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>A107清托按钮 (%I4.5)。</summary>
        public static readonly DevicePoint<bool> A107ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A107.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>A107托盘感应 (%I4.6)。</summary>
        public static readonly DevicePoint<bool> A107PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A107.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用10 (%I4.7)。</summary>
        public static readonly DevicePoint<bool> Spare10 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare10"), DeviceAccess.ReadObserve);

        /// <summary>A108确认按钮 (%I5.0)。</summary>
        public static readonly DevicePoint<bool> A108Confirm =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A108.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>A108清托按钮 (%I5.1)。</summary>
        public static readonly DevicePoint<bool> A108ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A108.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>A108托盘感应 (%I5.2)。</summary>
        public static readonly DevicePoint<bool> A108PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A108.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用11 (%I5.3)。</summary>
        public static readonly DevicePoint<bool> Spare11 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare11"), DeviceAccess.ReadObserve);

        /// <summary>A109确认按钮 (%I5.4)。</summary>
        public static readonly DevicePoint<bool> A109Confirm =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A109.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>A109清托按钮 (%I5.5)。</summary>
        public static readonly DevicePoint<bool> A109ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A109.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>A109托盘感应 (%I5.6)。</summary>
        public static readonly DevicePoint<bool> A109PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A109.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用12 (%I5.7)。</summary>
        public static readonly DevicePoint<bool> Spare12 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare12"), DeviceAccess.ReadObserve);

        /// <summary>A110确认按钮 (%I6.0)。</summary>
        public static readonly DevicePoint<bool> A110Confirm =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A110.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>A110清托按钮 (%I6.1)。</summary>
        public static readonly DevicePoint<bool> A110ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A110.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>A110托盘感应 (%I6.2)。</summary>
        public static readonly DevicePoint<bool> A110PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.A.Input.A110.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用13 (%I6.3)。</summary>
        public static readonly DevicePoint<bool> Spare13 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare13"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用14 (%I6.4)。</summary>
        public static readonly DevicePoint<bool> Spare14 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare14"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用15 (%I6.5)。</summary>
        public static readonly DevicePoint<bool> Spare15 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare15"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用16 (%I6.6)。</summary>
        public static readonly DevicePoint<bool> Spare16 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare16"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用17 (%I6.7)。</summary>
        public static readonly DevicePoint<bool> Spare17 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare17"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用18 (%I7.0)。</summary>
        public static readonly DevicePoint<bool> Spare18 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare18"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用19 (%I7.1)。</summary>
        public static readonly DevicePoint<bool> Spare19 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare19"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用20 (%I7.2)。</summary>
        public static readonly DevicePoint<bool> Spare20 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare20"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用21 (%I7.3)。</summary>
        public static readonly DevicePoint<bool> Spare21 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare21"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用22 (%I7.4)。</summary>
        public static readonly DevicePoint<bool> Spare22 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare22"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用23 (%I7.5)。</summary>
        public static readonly DevicePoint<bool> Spare23 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare23"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用24 (%I7.6)。</summary>
        public static readonly DevicePoint<bool> Spare24 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare24"), DeviceAccess.ReadObserve);

        /// <summary>A区输入备用25 (%I7.7)。</summary>
        public static readonly DevicePoint<bool> Spare25 =
            new(new DevicePointKey(ProfileId, "IO.A.Input.Spare25"), DeviceAccess.ReadObserve);

    }

    /// <summary>B区输入IO（%I10.0 ~ %I17.7，现场电气开关与感应检测）。</summary>
    public static class IOBInput
    {
        /// <summary>B区启动按钮 (%I10.0)。</summary>
        public static readonly DevicePoint<bool> Start =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Start"), DeviceAccess.ReadObserve);

        /// <summary>B区停止按钮 (%I10.1)。</summary>
        public static readonly DevicePoint<bool> Stop =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Stop"), DeviceAccess.ReadObserve);

        /// <summary>B区急停按钮 (%I10.2)。</summary>
        public static readonly DevicePoint<bool> EmergencyStop =
            new(new DevicePointKey(ProfileId, "IO.B.Input.EmergencyStop"), DeviceAccess.ReadObserve);

        /// <summary>B区报警复位 (%I10.3)。</summary>
        public static readonly DevicePoint<bool> AlarmReset =
            new(new DevicePointKey(ProfileId, "IO.B.Input.AlarmReset"), DeviceAccess.ReadObserve);

        /// <summary>B区连锁输入 (%I10.4)。</summary>
        public static readonly DevicePoint<bool> Interlock =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Interlock"), DeviceAccess.ReadObserve);

        /// <summary>B区相机检测报警 (%I10.5)。</summary>
        public static readonly DevicePoint<bool> CameraAlarm =
            new(new DevicePointKey(ProfileId, "IO.B.Input.CameraAlarm"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用1 (%I10.6)。</summary>
        public static readonly DevicePoint<bool> Spare1 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare1"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用2 (%I10.7)。</summary>
        public static readonly DevicePoint<bool> Spare2 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare2"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用3 (%I11.0)。</summary>
        public static readonly DevicePoint<bool> Spare3 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare3"), DeviceAccess.ReadObserve);

        /// <summary>B区取料感应 (%I11.1)。</summary>
        public static readonly DevicePoint<bool> MaterialPresent =
            new(new DevicePointKey(ProfileId, "IO.B.Input.MaterialPresent"), DeviceAccess.ReadObserve);

        /// <summary>B区取料下压感应1 (%I11.2)。</summary>
        public static readonly DevicePoint<bool> MaterialPress1 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.MaterialPress1"), DeviceAccess.ReadObserve);

        /// <summary>B区取料下压感应2 (%I11.3)。</summary>
        public static readonly DevicePoint<bool> MaterialPress2 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.MaterialPress2"), DeviceAccess.ReadObserve);

        /// <summary>B101确认按钮 (%I11.4)。</summary>
        public static readonly DevicePoint<bool> B101Confirm =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B101.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>B101清托按钮 (%I11.5)。</summary>
        public static readonly DevicePoint<bool> B101ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B101.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>B101托盘感应 (%I11.6)。</summary>
        public static readonly DevicePoint<bool> B101PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B101.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用4 (%I11.7)。</summary>
        public static readonly DevicePoint<bool> Spare4 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare4"), DeviceAccess.ReadObserve);

        /// <summary>B102确认按钮 (%I12.0)。</summary>
        public static readonly DevicePoint<bool> B102Confirm =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B102.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>B102清托按钮 (%I12.1)。</summary>
        public static readonly DevicePoint<bool> B102ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B102.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>B102托盘感应 (%I12.2)。</summary>
        public static readonly DevicePoint<bool> B102PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B102.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用5 (%I12.3)。</summary>
        public static readonly DevicePoint<bool> Spare5 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare5"), DeviceAccess.ReadObserve);

        /// <summary>B103确认按钮 (%I12.4)。</summary>
        public static readonly DevicePoint<bool> B103Confirm =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B103.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>B103清托按钮 (%I12.5)。</summary>
        public static readonly DevicePoint<bool> B103ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B103.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>B103托盘感应 (%I12.6)。</summary>
        public static readonly DevicePoint<bool> B103PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B103.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用6 (%I12.7)。</summary>
        public static readonly DevicePoint<bool> Spare6 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare6"), DeviceAccess.ReadObserve);

        /// <summary>B104确认按钮 (%I13.0)。</summary>
        public static readonly DevicePoint<bool> B104Confirm =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B104.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>B104清托按钮 (%I13.1)。</summary>
        public static readonly DevicePoint<bool> B104ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B104.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>B104托盘感应 (%I13.2)。</summary>
        public static readonly DevicePoint<bool> B104PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B104.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用7 (%I13.3)。</summary>
        public static readonly DevicePoint<bool> Spare7 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare7"), DeviceAccess.ReadObserve);

        /// <summary>B105确认按钮 (%I13.4)。</summary>
        public static readonly DevicePoint<bool> B105Confirm =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B105.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>B105清托按钮 (%I13.5)。</summary>
        public static readonly DevicePoint<bool> B105ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B105.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>B105托盘感应 (%I13.6)。</summary>
        public static readonly DevicePoint<bool> B105PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B105.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用8 (%I13.7)。</summary>
        public static readonly DevicePoint<bool> Spare8 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare8"), DeviceAccess.ReadObserve);

        /// <summary>B106确认按钮 (%I14.0)。</summary>
        public static readonly DevicePoint<bool> B106Confirm =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B106.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>B106清托按钮 (%I14.1)。</summary>
        public static readonly DevicePoint<bool> B106ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B106.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>B106托盘感应 (%I14.2)。</summary>
        public static readonly DevicePoint<bool> B106PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B106.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用9 (%I14.3)。</summary>
        public static readonly DevicePoint<bool> Spare9 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare9"), DeviceAccess.ReadObserve);

        /// <summary>B107确认按钮 (%I14.4)。</summary>
        public static readonly DevicePoint<bool> B107Confirm =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B107.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>B107清托按钮 (%I14.5)。</summary>
        public static readonly DevicePoint<bool> B107ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B107.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>B107托盘感应 (%I14.6)。</summary>
        public static readonly DevicePoint<bool> B107PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B107.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用10 (%I14.7)。</summary>
        public static readonly DevicePoint<bool> Spare10 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare10"), DeviceAccess.ReadObserve);

        /// <summary>B108确认按钮 (%I15.0)。</summary>
        public static readonly DevicePoint<bool> B108Confirm =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B108.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>B108清托按钮 (%I15.1)。</summary>
        public static readonly DevicePoint<bool> B108ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B108.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>B108托盘感应 (%I15.2)。</summary>
        public static readonly DevicePoint<bool> B108PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B108.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用11 (%I15.3)。</summary>
        public static readonly DevicePoint<bool> Spare11 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare11"), DeviceAccess.ReadObserve);

        /// <summary>B109确认按钮 (%I15.4)。</summary>
        public static readonly DevicePoint<bool> B109Confirm =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B109.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>B109清托按钮 (%I15.5)。</summary>
        public static readonly DevicePoint<bool> B109ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B109.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>B109托盘感应 (%I15.6)。</summary>
        public static readonly DevicePoint<bool> B109PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B109.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用12 (%I15.7)。</summary>
        public static readonly DevicePoint<bool> Spare12 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare12"), DeviceAccess.ReadObserve);

        /// <summary>B110确认按钮 (%I16.0)。</summary>
        public static readonly DevicePoint<bool> B110Confirm =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B110.Confirm"), DeviceAccess.ReadObserve);

        /// <summary>B110清托按钮 (%I16.1)。</summary>
        public static readonly DevicePoint<bool> B110ClearPallet =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B110.ClearPallet"), DeviceAccess.ReadObserve);

        /// <summary>B110托盘感应 (%I16.2)。</summary>
        public static readonly DevicePoint<bool> B110PalletPresent =
            new(new DevicePointKey(ProfileId, "IO.B.Input.B110.PalletPresent"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用13 (%I16.3)。</summary>
        public static readonly DevicePoint<bool> Spare13 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare13"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用14 (%I16.4)。</summary>
        public static readonly DevicePoint<bool> Spare14 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare14"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用15 (%I16.5)。</summary>
        public static readonly DevicePoint<bool> Spare15 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare15"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用16 (%I16.6)。</summary>
        public static readonly DevicePoint<bool> Spare16 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare16"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用17 (%I16.7)。</summary>
        public static readonly DevicePoint<bool> Spare17 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare17"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用18 (%I17.0)。</summary>
        public static readonly DevicePoint<bool> Spare18 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare18"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用19 (%I17.1)。</summary>
        public static readonly DevicePoint<bool> Spare19 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare19"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用20 (%I17.2)。</summary>
        public static readonly DevicePoint<bool> Spare20 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare20"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用21 (%I17.3)。</summary>
        public static readonly DevicePoint<bool> Spare21 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare21"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用22 (%I17.4)。</summary>
        public static readonly DevicePoint<bool> Spare22 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare22"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用23 (%I17.5)。</summary>
        public static readonly DevicePoint<bool> Spare23 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare23"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用24 (%I17.6)。</summary>
        public static readonly DevicePoint<bool> Spare24 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare24"), DeviceAccess.ReadObserve);

        /// <summary>B区输入备用25 (%I17.7)。</summary>
        public static readonly DevicePoint<bool> Spare25 =
            new(new DevicePointKey(ProfileId, "IO.B.Input.Spare25"), DeviceAccess.ReadObserve);

    }

    /// <summary>A区输出IO（%Q0.0 ~ %Q7.7，指示灯、蜂鸣器与机械手电磁阀）。</summary>
    public static class IOAOutput
    {
        /// <summary>A区绿灯 (%Q0.0)。</summary>
        public static readonly DevicePoint<bool> GreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A区黄灯 (%Q0.1)。</summary>
        public static readonly DevicePoint<bool> YellowLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.YellowLight"), DeviceAccess.ReadWrite);

        /// <summary>A区红灯 (%Q0.2)。</summary>
        public static readonly DevicePoint<bool> RedLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>A区连蜂鸣器 (%Q0.3)。</summary>
        public static readonly DevicePoint<bool> Buzzer =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>A区连锁输出 (%Q0.4)。</summary>
        public static readonly DevicePoint<bool> Interlock =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Interlock"), DeviceAccess.ReadWrite);

        /// <summary>A区输出备用1 (%Q0.5)。</summary>
        public static readonly DevicePoint<bool> Spare1 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Spare1"), DeviceAccess.ReadWrite);

        /// <summary>A区输出备用2 (%Q0.6)。</summary>
        public static readonly DevicePoint<bool> Spare2 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Spare2"), DeviceAccess.ReadWrite);

        /// <summary>A区输出备用3 (%Q0.7)。</summary>
        public static readonly DevicePoint<bool> Spare3 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Spare3"), DeviceAccess.ReadWrite);

        /// <summary>A101绿灯 (%Q1.0)。</summary>
        public static readonly DevicePoint<bool> A101GreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A101.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A101红灯 (%Q1.1)。</summary>
        public static readonly DevicePoint<bool> A101RedLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A101.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>A101蜂鸣器 (%Q1.2)。</summary>
        public static readonly DevicePoint<bool> A101Buzzer =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A101.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>A101按钮绿灯 (%Q1.3)。</summary>
        public static readonly DevicePoint<bool> A101ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A101.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A102绿灯 (%Q1.4)。</summary>
        public static readonly DevicePoint<bool> A102GreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A102.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A102红灯 (%Q1.5)。</summary>
        public static readonly DevicePoint<bool> A102RedLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A102.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>A102蜂鸣器 (%Q1.6)。</summary>
        public static readonly DevicePoint<bool> A102Buzzer =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A102.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>A102按钮绿灯 (%Q1.7)。</summary>
        public static readonly DevicePoint<bool> A102ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A102.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A103绿灯 (%Q2.0)。</summary>
        public static readonly DevicePoint<bool> A103GreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A103.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A103红灯 (%Q2.1)。</summary>
        public static readonly DevicePoint<bool> A103RedLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A103.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>A103蜂鸣器 (%Q2.2)。</summary>
        public static readonly DevicePoint<bool> A103Buzzer =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A103.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>A103按钮绿灯 (%Q2.3)。</summary>
        public static readonly DevicePoint<bool> A103ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A103.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A104绿灯 (%Q2.4)。</summary>
        public static readonly DevicePoint<bool> A104GreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A104.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A104红灯 (%Q2.5)。</summary>
        public static readonly DevicePoint<bool> A104RedLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A104.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>A104蜂鸣器 (%Q2.6)。</summary>
        public static readonly DevicePoint<bool> A104Buzzer =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A104.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>A104按钮绿灯 (%Q2.7)。</summary>
        public static readonly DevicePoint<bool> A104ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A104.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A105绿灯 (%Q3.0)。</summary>
        public static readonly DevicePoint<bool> A105GreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A105.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A105红灯 (%Q3.1)。</summary>
        public static readonly DevicePoint<bool> A105RedLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A105.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>A105蜂鸣器 (%Q3.2)。</summary>
        public static readonly DevicePoint<bool> A105Buzzer =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A105.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>A105按钮绿灯 (%Q3.3)。</summary>
        public static readonly DevicePoint<bool> A105ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A105.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A106绿灯 (%Q3.4)。</summary>
        public static readonly DevicePoint<bool> A106GreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A106.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A106红灯 (%Q3.5)。</summary>
        public static readonly DevicePoint<bool> A106RedLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A106.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>A106蜂鸣器 (%Q3.6)。</summary>
        public static readonly DevicePoint<bool> A106Buzzer =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A106.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>A106按钮绿灯 (%Q3.7)。</summary>
        public static readonly DevicePoint<bool> A106ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A106.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A107绿灯 (%Q4.0)。</summary>
        public static readonly DevicePoint<bool> A107GreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A107.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A107红灯 (%Q4.1)。</summary>
        public static readonly DevicePoint<bool> A107RedLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A107.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>A107蜂鸣器 (%Q4.2)。</summary>
        public static readonly DevicePoint<bool> A107Buzzer =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A107.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>A107按钮绿灯 (%Q4.3)。</summary>
        public static readonly DevicePoint<bool> A107ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A107.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A108绿灯 (%Q4.4)。</summary>
        public static readonly DevicePoint<bool> A108GreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A108.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A108红灯 (%Q4.5)。</summary>
        public static readonly DevicePoint<bool> A108RedLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A108.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>A108蜂鸣器 (%Q4.6)。</summary>
        public static readonly DevicePoint<bool> A108Buzzer =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A108.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>A108按钮绿灯 (%Q4.7)。</summary>
        public static readonly DevicePoint<bool> A108ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A108.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A109绿灯 (%Q5.0)。</summary>
        public static readonly DevicePoint<bool> A109GreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A109.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A109红灯 (%Q5.1)。</summary>
        public static readonly DevicePoint<bool> A109RedLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A109.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>A109蜂鸣器 (%Q5.2)。</summary>
        public static readonly DevicePoint<bool> A109Buzzer =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A109.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>A109按钮绿灯 (%Q5.3)。</summary>
        public static readonly DevicePoint<bool> A109ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A109.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A110绿灯 (%Q5.4)。</summary>
        public static readonly DevicePoint<bool> A110GreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A110.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>A110红灯 (%Q5.5)。</summary>
        public static readonly DevicePoint<bool> A110RedLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A110.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>A110蜂鸣器 (%Q5.6)。</summary>
        public static readonly DevicePoint<bool> A110Buzzer =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A110.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>A110按钮绿灯 (%Q5.7)。</summary>
        public static readonly DevicePoint<bool> A110ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.A.Output.A110.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>机械手A真空1输出 (%Q6.0)。</summary>
        public static readonly DevicePoint<bool> RobotVacuum1 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Robot.Vacuum1"), DeviceAccess.ReadWrite);

        /// <summary>机械手A破真空1输出 (%Q6.1)。</summary>
        public static readonly DevicePoint<bool> RobotBreakVacuum1 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Robot.BreakVacuum1"), DeviceAccess.ReadWrite);

        /// <summary>机械手A真空2输出 (%Q6.2)。</summary>
        public static readonly DevicePoint<bool> RobotVacuum2 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Robot.Vacuum2"), DeviceAccess.ReadWrite);

        /// <summary>机械手A破真空2输出 (%Q6.3)。</summary>
        public static readonly DevicePoint<bool> RobotBreakVacuum2 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Robot.BreakVacuum2"), DeviceAccess.ReadWrite);

        /// <summary>机械手A真空3输出 (%Q6.4)。</summary>
        public static readonly DevicePoint<bool> RobotVacuum3 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Robot.Vacuum3"), DeviceAccess.ReadWrite);

        /// <summary>机械手A破真空3输出 (%Q6.5)。</summary>
        public static readonly DevicePoint<bool> RobotBreakVacuum3 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Robot.BreakVacuum3"), DeviceAccess.ReadWrite);

        /// <summary>A区输出备用4 (%Q6.6)。</summary>
        public static readonly DevicePoint<bool> Spare4 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Spare4"), DeviceAccess.ReadWrite);

        /// <summary>A区输出备用5 (%Q6.7)。</summary>
        public static readonly DevicePoint<bool> Spare5 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Spare5"), DeviceAccess.ReadWrite);

        /// <summary>A区输出备用6 (%Q7.0)。</summary>
        public static readonly DevicePoint<bool> Spare6 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Spare6"), DeviceAccess.ReadWrite);

        /// <summary>A区输出备用7 (%Q7.1)。</summary>
        public static readonly DevicePoint<bool> Spare7 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Spare7"), DeviceAccess.ReadWrite);

        /// <summary>A区输出备用8 (%Q7.2)。</summary>
        public static readonly DevicePoint<bool> Spare8 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Spare8"), DeviceAccess.ReadWrite);

        /// <summary>A区输出备用9 (%Q7.3)。</summary>
        public static readonly DevicePoint<bool> Spare9 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Spare9"), DeviceAccess.ReadWrite);

        /// <summary>A区输出备用10 (%Q7.4)。</summary>
        public static readonly DevicePoint<bool> Spare10 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Spare10"), DeviceAccess.ReadWrite);

        /// <summary>A区输出备用11 (%Q7.5)。</summary>
        public static readonly DevicePoint<bool> Spare11 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Spare11"), DeviceAccess.ReadWrite);

        /// <summary>A区输出备用12 (%Q7.6)。</summary>
        public static readonly DevicePoint<bool> Spare12 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Spare12"), DeviceAccess.ReadWrite);

        /// <summary>A区输出备用13 (%Q7.7)。</summary>
        public static readonly DevicePoint<bool> Spare13 =
            new(new DevicePointKey(ProfileId, "IO.A.Output.Spare13"), DeviceAccess.ReadWrite);

    }

    /// <summary>B区输出IO（%Q10.0 ~ %Q17.7，指示灯、蜂鸣器与机械手电磁阀）。</summary>
    public static class IOBOutput
    {
        /// <summary>B区绿灯 (%Q10.0)。</summary>
        public static readonly DevicePoint<bool> GreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B区黄灯 (%Q10.1)。</summary>
        public static readonly DevicePoint<bool> YellowLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.YellowLight"), DeviceAccess.ReadWrite);

        /// <summary>B区红灯 (%Q10.2)。</summary>
        public static readonly DevicePoint<bool> RedLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>B区连蜂鸣器 (%Q10.3)。</summary>
        public static readonly DevicePoint<bool> Buzzer =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>B区连锁输出 (%Q10.4)。</summary>
        public static readonly DevicePoint<bool> Interlock =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Interlock"), DeviceAccess.ReadWrite);

        /// <summary>B区输出备用1 (%Q10.5)。</summary>
        public static readonly DevicePoint<bool> Spare1 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Spare1"), DeviceAccess.ReadWrite);

        /// <summary>B区输出备用2 (%Q10.6)。</summary>
        public static readonly DevicePoint<bool> Spare2 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Spare2"), DeviceAccess.ReadWrite);

        /// <summary>B区输出备用3 (%Q10.7)。</summary>
        public static readonly DevicePoint<bool> Spare3 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Spare3"), DeviceAccess.ReadWrite);

        /// <summary>B101绿灯 (%Q11.0)。</summary>
        public static readonly DevicePoint<bool> B101GreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B101.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B101红灯 (%Q11.1)。</summary>
        public static readonly DevicePoint<bool> B101RedLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B101.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>B101蜂鸣器 (%Q11.2)。</summary>
        public static readonly DevicePoint<bool> B101Buzzer =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B101.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>B101按钮绿灯 (%Q11.3)。</summary>
        public static readonly DevicePoint<bool> B101ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B101.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B102绿灯 (%Q11.4)。</summary>
        public static readonly DevicePoint<bool> B102GreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B102.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B102红灯 (%Q11.5)。</summary>
        public static readonly DevicePoint<bool> B102RedLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B102.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>B102蜂鸣器 (%Q11.6)。</summary>
        public static readonly DevicePoint<bool> B102Buzzer =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B102.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>B102按钮绿灯 (%Q11.7)。</summary>
        public static readonly DevicePoint<bool> B102ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B102.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B103绿灯 (%Q12.0)。</summary>
        public static readonly DevicePoint<bool> B103GreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B103.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B103红灯 (%Q12.1)。</summary>
        public static readonly DevicePoint<bool> B103RedLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B103.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>B103蜂鸣器 (%Q12.2)。</summary>
        public static readonly DevicePoint<bool> B103Buzzer =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B103.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>B103按钮绿灯 (%Q12.3)。</summary>
        public static readonly DevicePoint<bool> B103ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B103.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B104绿灯 (%Q12.4)。</summary>
        public static readonly DevicePoint<bool> B104GreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B104.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B104红灯 (%Q12.5)。</summary>
        public static readonly DevicePoint<bool> B104RedLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B104.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>B104蜂鸣器 (%Q12.6)。</summary>
        public static readonly DevicePoint<bool> B104Buzzer =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B104.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>B104按钮绿灯 (%Q12.7)。</summary>
        public static readonly DevicePoint<bool> B104ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B104.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B105绿灯 (%Q13.0)。</summary>
        public static readonly DevicePoint<bool> B105GreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B105.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B105红灯 (%Q13.1)。</summary>
        public static readonly DevicePoint<bool> B105RedLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B105.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>B105蜂鸣器 (%Q13.2)。</summary>
        public static readonly DevicePoint<bool> B105Buzzer =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B105.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>B105按钮绿灯 (%Q13.3)。</summary>
        public static readonly DevicePoint<bool> B105ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B105.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B106绿灯 (%Q13.4)。</summary>
        public static readonly DevicePoint<bool> B106GreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B106.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B106红灯 (%Q13.5)。</summary>
        public static readonly DevicePoint<bool> B106RedLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B106.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>B106蜂鸣器 (%Q13.6)。</summary>
        public static readonly DevicePoint<bool> B106Buzzer =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B106.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>B106按钮绿灯 (%Q13.7)。</summary>
        public static readonly DevicePoint<bool> B106ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B106.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B107绿灯 (%Q14.0)。</summary>
        public static readonly DevicePoint<bool> B107GreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B107.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B107红灯 (%Q14.1)。</summary>
        public static readonly DevicePoint<bool> B107RedLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B107.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>B107蜂鸣器 (%Q14.2)。</summary>
        public static readonly DevicePoint<bool> B107Buzzer =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B107.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>B107按钮绿灯 (%Q14.3)。</summary>
        public static readonly DevicePoint<bool> B107ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B107.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B108绿灯 (%Q14.4)。</summary>
        public static readonly DevicePoint<bool> B108GreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B108.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B108红灯 (%Q14.5)。</summary>
        public static readonly DevicePoint<bool> B108RedLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B108.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>B108蜂鸣器 (%Q14.6)。</summary>
        public static readonly DevicePoint<bool> B108Buzzer =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B108.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>B108按钮绿灯 (%Q14.7)。</summary>
        public static readonly DevicePoint<bool> B108ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B108.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B109绿灯 (%Q15.0)。</summary>
        public static readonly DevicePoint<bool> B109GreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B109.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B109红灯 (%Q15.1)。</summary>
        public static readonly DevicePoint<bool> B109RedLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B109.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>B109蜂鸣器 (%Q15.2)。</summary>
        public static readonly DevicePoint<bool> B109Buzzer =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B109.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>B109按钮绿灯 (%Q15.3)。</summary>
        public static readonly DevicePoint<bool> B109ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B109.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B110绿灯 (%Q15.4)。</summary>
        public static readonly DevicePoint<bool> B110GreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B110.GreenLight"), DeviceAccess.ReadWrite);

        /// <summary>B110红灯 (%Q15.5)。</summary>
        public static readonly DevicePoint<bool> B110RedLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B110.RedLight"), DeviceAccess.ReadWrite);

        /// <summary>B110蜂鸣器 (%Q15.6)。</summary>
        public static readonly DevicePoint<bool> B110Buzzer =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B110.Buzzer"), DeviceAccess.ReadWrite);

        /// <summary>B110按钮绿灯 (%Q15.7)。</summary>
        public static readonly DevicePoint<bool> B110ButtonGreenLight =
            new(new DevicePointKey(ProfileId, "IO.B.Output.B110.ButtonGreenLight"), DeviceAccess.ReadWrite);

        /// <summary>机械手B真空1输出 (%Q16.0)。</summary>
        public static readonly DevicePoint<bool> RobotVacuum1 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Robot.Vacuum1"), DeviceAccess.ReadWrite);

        /// <summary>机械手B破真空1输出 (%Q16.1)。</summary>
        public static readonly DevicePoint<bool> RobotBreakVacuum1 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Robot.BreakVacuum1"), DeviceAccess.ReadWrite);

        /// <summary>机械手B真空2输出 (%Q16.2)。</summary>
        public static readonly DevicePoint<bool> RobotVacuum2 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Robot.Vacuum2"), DeviceAccess.ReadWrite);

        /// <summary>机械手B破真空2输出 (%Q16.3)。</summary>
        public static readonly DevicePoint<bool> RobotBreakVacuum2 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Robot.BreakVacuum2"), DeviceAccess.ReadWrite);

        /// <summary>机械手B真空3输出 (%Q16.4)。</summary>
        public static readonly DevicePoint<bool> RobotVacuum3 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Robot.Vacuum3"), DeviceAccess.ReadWrite);

        /// <summary>机械手B破真空3输出 (%Q16.5)。</summary>
        public static readonly DevicePoint<bool> RobotBreakVacuum3 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Robot.BreakVacuum3"), DeviceAccess.ReadWrite);

        /// <summary>B区输出备用4 (%Q16.6)。</summary>
        public static readonly DevicePoint<bool> Spare4 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Spare4"), DeviceAccess.ReadWrite);

        /// <summary>B区输出备用5 (%Q16.7)。</summary>
        public static readonly DevicePoint<bool> Spare5 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Spare5"), DeviceAccess.ReadWrite);

        /// <summary>B区输出备用6 (%Q17.0)。</summary>
        public static readonly DevicePoint<bool> Spare6 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Spare6"), DeviceAccess.ReadWrite);

        /// <summary>B区输出备用7 (%Q17.1)。</summary>
        public static readonly DevicePoint<bool> Spare7 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Spare7"), DeviceAccess.ReadWrite);

        /// <summary>B区输出备用8 (%Q17.2)。</summary>
        public static readonly DevicePoint<bool> Spare8 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Spare8"), DeviceAccess.ReadWrite);

        /// <summary>B区输出备用9 (%Q17.3)。</summary>
        public static readonly DevicePoint<bool> Spare9 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Spare9"), DeviceAccess.ReadWrite);

        /// <summary>B区输出备用10 (%Q17.4)。</summary>
        public static readonly DevicePoint<bool> Spare10 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Spare10"), DeviceAccess.ReadWrite);

        /// <summary>B区输出备用11 (%Q17.5)。</summary>
        public static readonly DevicePoint<bool> Spare11 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Spare11"), DeviceAccess.ReadWrite);

        /// <summary>B区输出备用12 (%Q17.6)。</summary>
        public static readonly DevicePoint<bool> Spare12 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Spare12"), DeviceAccess.ReadWrite);

        /// <summary>B区输出备用13 (%Q17.7)。</summary>
        public static readonly DevicePoint<bool> Spare13 =
            new(new DevicePointKey(ProfileId, "IO.B.Output.Spare13"), DeviceAccess.ReadWrite);

    }

    /// <summary>8轴运动参数（定位快慢速、手动速度、加减速度、软限位、标定与待料位）。</summary>
    public static class MotionParams
    {
        /// <summary>X1轴定位快速。</summary>
        public static readonly DevicePoint<double> X1FastSpeed =
            new(new DevicePointKey(ProfileId, "Param.X1.FastSpeed"), DeviceAccess.ReadWrite);

        /// <summary>X1轴定位慢速。</summary>
        public static readonly DevicePoint<double> X1SlowSpeed =
            new(new DevicePointKey(ProfileId, "Param.X1.SlowSpeed"), DeviceAccess.ReadWrite);

        /// <summary>X1轴手动速度。</summary>
        public static readonly DevicePoint<double> X1ManualSpeed =
            new(new DevicePointKey(ProfileId, "Param.X1.ManualSpeed"), DeviceAccess.ReadWrite);

        /// <summary>X1轴加速度。</summary>
        public static readonly DevicePoint<double> X1Acceleration =
            new(new DevicePointKey(ProfileId, "Param.X1.Acceleration"), DeviceAccess.ReadWrite);

        /// <summary>X1轴减速度。</summary>
        public static readonly DevicePoint<double> X1Deceleration =
            new(new DevicePointKey(ProfileId, "Param.X1.Deceleration"), DeviceAccess.ReadWrite);

        /// <summary>X1轴正软限位。</summary>
        public static readonly DevicePoint<double> X1PositiveSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.X1.PositiveSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>X1轴负软限位。</summary>
        public static readonly DevicePoint<double> X1NegativeSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.X1.NegativeSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>X1轴位置标定。</summary>
        public static readonly DevicePoint<bool> X1Calibrate =
            new(new DevicePointKey(ProfileId, "Param.X1.Calibrate"), DeviceAccess.ReadWrite);

        /// <summary>Y1轴定位快速。</summary>
        public static readonly DevicePoint<double> Y1FastSpeed =
            new(new DevicePointKey(ProfileId, "Param.Y1.FastSpeed"), DeviceAccess.ReadWrite);

        /// <summary>Y1轴定位慢速。</summary>
        public static readonly DevicePoint<double> Y1SlowSpeed =
            new(new DevicePointKey(ProfileId, "Param.Y1.SlowSpeed"), DeviceAccess.ReadWrite);

        /// <summary>Y1轴手动速度。</summary>
        public static readonly DevicePoint<double> Y1ManualSpeed =
            new(new DevicePointKey(ProfileId, "Param.Y1.ManualSpeed"), DeviceAccess.ReadWrite);

        /// <summary>Y1轴加速度。</summary>
        public static readonly DevicePoint<double> Y1Acceleration =
            new(new DevicePointKey(ProfileId, "Param.Y1.Acceleration"), DeviceAccess.ReadWrite);

        /// <summary>Y1轴减速度。</summary>
        public static readonly DevicePoint<double> Y1Deceleration =
            new(new DevicePointKey(ProfileId, "Param.Y1.Deceleration"), DeviceAccess.ReadWrite);

        /// <summary>Y1轴正软限位。</summary>
        public static readonly DevicePoint<double> Y1PositiveSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.Y1.PositiveSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>Y1轴负软限位。</summary>
        public static readonly DevicePoint<double> Y1NegativeSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.Y1.NegativeSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>Y1轴位置标定。</summary>
        public static readonly DevicePoint<bool> Y1Calibrate =
            new(new DevicePointKey(ProfileId, "Param.Y1.Calibrate"), DeviceAccess.ReadWrite);

        /// <summary>Z1轴定位快速。</summary>
        public static readonly DevicePoint<double> Z1FastSpeed =
            new(new DevicePointKey(ProfileId, "Param.Z1.FastSpeed"), DeviceAccess.ReadWrite);

        /// <summary>Z1轴定位慢速。</summary>
        public static readonly DevicePoint<double> Z1SlowSpeed =
            new(new DevicePointKey(ProfileId, "Param.Z1.SlowSpeed"), DeviceAccess.ReadWrite);

        /// <summary>Z1轴手动速度。</summary>
        public static readonly DevicePoint<double> Z1ManualSpeed =
            new(new DevicePointKey(ProfileId, "Param.Z1.ManualSpeed"), DeviceAccess.ReadWrite);

        /// <summary>Z1轴加速度。</summary>
        public static readonly DevicePoint<double> Z1Acceleration =
            new(new DevicePointKey(ProfileId, "Param.Z1.Acceleration"), DeviceAccess.ReadWrite);

        /// <summary>Z1轴减速度。</summary>
        public static readonly DevicePoint<double> Z1Deceleration =
            new(new DevicePointKey(ProfileId, "Param.Z1.Deceleration"), DeviceAccess.ReadWrite);

        /// <summary>Z1轴正软限位。</summary>
        public static readonly DevicePoint<double> Z1PositiveSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.Z1.PositiveSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>Z1轴负软限位。</summary>
        public static readonly DevicePoint<double> Z1NegativeSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.Z1.NegativeSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>Z1轴位置标定。</summary>
        public static readonly DevicePoint<bool> Z1Calibrate =
            new(new DevicePointKey(ProfileId, "Param.Z1.Calibrate"), DeviceAccess.ReadWrite);

        /// <summary>R1轴定位快速。</summary>
        public static readonly DevicePoint<double> R1FastSpeed =
            new(new DevicePointKey(ProfileId, "Param.R1.FastSpeed"), DeviceAccess.ReadWrite);

        /// <summary>R1轴定位慢速。</summary>
        public static readonly DevicePoint<double> R1SlowSpeed =
            new(new DevicePointKey(ProfileId, "Param.R1.SlowSpeed"), DeviceAccess.ReadWrite);

        /// <summary>R1轴手动速度。</summary>
        public static readonly DevicePoint<double> R1ManualSpeed =
            new(new DevicePointKey(ProfileId, "Param.R1.ManualSpeed"), DeviceAccess.ReadWrite);

        /// <summary>R1轴加速度。</summary>
        public static readonly DevicePoint<double> R1Acceleration =
            new(new DevicePointKey(ProfileId, "Param.R1.Acceleration"), DeviceAccess.ReadWrite);

        /// <summary>R1轴减速度。</summary>
        public static readonly DevicePoint<double> R1Deceleration =
            new(new DevicePointKey(ProfileId, "Param.R1.Deceleration"), DeviceAccess.ReadWrite);

        /// <summary>R1轴正软限位。</summary>
        public static readonly DevicePoint<double> R1PositiveSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.R1.PositiveSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>R1轴负软限位。</summary>
        public static readonly DevicePoint<double> R1NegativeSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.R1.NegativeSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>R1轴位置标定。</summary>
        public static readonly DevicePoint<bool> R1Calibrate =
            new(new DevicePointKey(ProfileId, "Param.R1.Calibrate"), DeviceAccess.ReadWrite);

        /// <summary>X2轴定位快速。</summary>
        public static readonly DevicePoint<double> X2FastSpeed =
            new(new DevicePointKey(ProfileId, "Param.X2.FastSpeed"), DeviceAccess.ReadWrite);

        /// <summary>X2轴定位慢速。</summary>
        public static readonly DevicePoint<double> X2SlowSpeed =
            new(new DevicePointKey(ProfileId, "Param.X2.SlowSpeed"), DeviceAccess.ReadWrite);

        /// <summary>X2轴手动速度。</summary>
        public static readonly DevicePoint<double> X2ManualSpeed =
            new(new DevicePointKey(ProfileId, "Param.X2.ManualSpeed"), DeviceAccess.ReadWrite);

        /// <summary>X2轴加速度。</summary>
        public static readonly DevicePoint<double> X2Acceleration =
            new(new DevicePointKey(ProfileId, "Param.X2.Acceleration"), DeviceAccess.ReadWrite);

        /// <summary>X2轴减速度。</summary>
        public static readonly DevicePoint<double> X2Deceleration =
            new(new DevicePointKey(ProfileId, "Param.X2.Deceleration"), DeviceAccess.ReadWrite);

        /// <summary>X2轴正软限位。</summary>
        public static readonly DevicePoint<double> X2PositiveSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.X2.PositiveSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>X2轴负软限位。</summary>
        public static readonly DevicePoint<double> X2NegativeSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.X2.NegativeSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>X2轴位置标定。</summary>
        public static readonly DevicePoint<bool> X2Calibrate =
            new(new DevicePointKey(ProfileId, "Param.X2.Calibrate"), DeviceAccess.ReadWrite);

        /// <summary>Y2轴定位快速。</summary>
        public static readonly DevicePoint<double> Y2FastSpeed =
            new(new DevicePointKey(ProfileId, "Param.Y2.FastSpeed"), DeviceAccess.ReadWrite);

        /// <summary>Y2轴定位慢速。</summary>
        public static readonly DevicePoint<double> Y2SlowSpeed =
            new(new DevicePointKey(ProfileId, "Param.Y2.SlowSpeed"), DeviceAccess.ReadWrite);

        /// <summary>Y2轴手动速度。</summary>
        public static readonly DevicePoint<double> Y2ManualSpeed =
            new(new DevicePointKey(ProfileId, "Param.Y2.ManualSpeed"), DeviceAccess.ReadWrite);

        /// <summary>Y2轴加速度。</summary>
        public static readonly DevicePoint<double> Y2Acceleration =
            new(new DevicePointKey(ProfileId, "Param.Y2.Acceleration"), DeviceAccess.ReadWrite);

        /// <summary>Y2轴减速度。</summary>
        public static readonly DevicePoint<double> Y2Deceleration =
            new(new DevicePointKey(ProfileId, "Param.Y2.Deceleration"), DeviceAccess.ReadWrite);

        /// <summary>Y2轴正软限位。</summary>
        public static readonly DevicePoint<double> Y2PositiveSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.Y2.PositiveSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>Y2轴负软限位。</summary>
        public static readonly DevicePoint<double> Y2NegativeSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.Y2.NegativeSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>Y2轴位置标定。</summary>
        public static readonly DevicePoint<bool> Y2Calibrate =
            new(new DevicePointKey(ProfileId, "Param.Y2.Calibrate"), DeviceAccess.ReadWrite);

        /// <summary>Z2轴定位快速。</summary>
        public static readonly DevicePoint<double> Z2FastSpeed =
            new(new DevicePointKey(ProfileId, "Param.Z2.FastSpeed"), DeviceAccess.ReadWrite);

        /// <summary>Z2轴定位慢速。</summary>
        public static readonly DevicePoint<double> Z2SlowSpeed =
            new(new DevicePointKey(ProfileId, "Param.Z2.SlowSpeed"), DeviceAccess.ReadWrite);

        /// <summary>Z2轴手动速度。</summary>
        public static readonly DevicePoint<double> Z2ManualSpeed =
            new(new DevicePointKey(ProfileId, "Param.Z2.ManualSpeed"), DeviceAccess.ReadWrite);

        /// <summary>Z2轴加速度。</summary>
        public static readonly DevicePoint<double> Z2Acceleration =
            new(new DevicePointKey(ProfileId, "Param.Z2.Acceleration"), DeviceAccess.ReadWrite);

        /// <summary>Z2轴减速度。</summary>
        public static readonly DevicePoint<double> Z2Deceleration =
            new(new DevicePointKey(ProfileId, "Param.Z2.Deceleration"), DeviceAccess.ReadWrite);

        /// <summary>Z2轴正软限位。</summary>
        public static readonly DevicePoint<double> Z2PositiveSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.Z2.PositiveSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>Z2轴负软限位。</summary>
        public static readonly DevicePoint<double> Z2NegativeSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.Z2.NegativeSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>Z2轴位置标定。</summary>
        public static readonly DevicePoint<bool> Z2Calibrate =
            new(new DevicePointKey(ProfileId, "Param.Z2.Calibrate"), DeviceAccess.ReadWrite);

        /// <summary>R2轴定位快速。</summary>
        public static readonly DevicePoint<double> R2FastSpeed =
            new(new DevicePointKey(ProfileId, "Param.R2.FastSpeed"), DeviceAccess.ReadWrite);

        /// <summary>R2轴定位慢速。</summary>
        public static readonly DevicePoint<double> R2SlowSpeed =
            new(new DevicePointKey(ProfileId, "Param.R2.SlowSpeed"), DeviceAccess.ReadWrite);

        /// <summary>R2轴手动速度。</summary>
        public static readonly DevicePoint<double> R2ManualSpeed =
            new(new DevicePointKey(ProfileId, "Param.R2.ManualSpeed"), DeviceAccess.ReadWrite);

        /// <summary>R2轴加速度。</summary>
        public static readonly DevicePoint<double> R2Acceleration =
            new(new DevicePointKey(ProfileId, "Param.R2.Acceleration"), DeviceAccess.ReadWrite);

        /// <summary>R2轴减速度。</summary>
        public static readonly DevicePoint<double> R2Deceleration =
            new(new DevicePointKey(ProfileId, "Param.R2.Deceleration"), DeviceAccess.ReadWrite);

        /// <summary>R2轴正软限位。</summary>
        public static readonly DevicePoint<double> R2PositiveSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.R2.PositiveSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>R2轴负软限位。</summary>
        public static readonly DevicePoint<double> R2NegativeSoftLimit =
            new(new DevicePointKey(ProfileId, "Param.R2.NegativeSoftLimit"), DeviceAccess.ReadWrite);

        /// <summary>R2轴位置标定。</summary>
        public static readonly DevicePoint<bool> R2Calibrate =
            new(new DevicePointKey(ProfileId, "Param.R2.Calibrate"), DeviceAccess.ReadWrite);

        /// <summary>X1轴待料位。</summary>
        public static readonly DevicePoint<double> X1StandbyPosition =
            new(new DevicePointKey(ProfileId, "Param.X1.StandbyPosition"), DeviceAccess.ReadWrite);

        /// <summary>Y1轴待料位。</summary>
        public static readonly DevicePoint<double> Y1StandbyPosition =
            new(new DevicePointKey(ProfileId, "Param.Y1.StandbyPosition"), DeviceAccess.ReadWrite);

        /// <summary>Z1轴待料位。</summary>
        public static readonly DevicePoint<double> Z1StandbyPosition =
            new(new DevicePointKey(ProfileId, "Param.Z1.StandbyPosition"), DeviceAccess.ReadWrite);

        /// <summary>R1轴待料位。</summary>
        public static readonly DevicePoint<double> R1StandbyPosition =
            new(new DevicePointKey(ProfileId, "Param.R1.StandbyPosition"), DeviceAccess.ReadWrite);

        /// <summary>X2轴待料位。</summary>
        public static readonly DevicePoint<double> X2StandbyPosition =
            new(new DevicePointKey(ProfileId, "Param.X2.StandbyPosition"), DeviceAccess.ReadWrite);

        /// <summary>Y2轴待料位。</summary>
        public static readonly DevicePoint<double> Y2StandbyPosition =
            new(new DevicePointKey(ProfileId, "Param.Y2.StandbyPosition"), DeviceAccess.ReadWrite);

        /// <summary>Z2轴待料位。</summary>
        public static readonly DevicePoint<double> Z2StandbyPosition =
            new(new DevicePointKey(ProfileId, "Param.Z2.StandbyPosition"), DeviceAccess.ReadWrite);

        /// <summary>R2轴待料位。</summary>
        public static readonly DevicePoint<double> R2StandbyPosition =
            new(new DevicePointKey(ProfileId, "Param.R2.StandbyPosition"), DeviceAccess.ReadWrite);

    }

    /// <summary>HMI手动操作与示教调试（各轴点动正反转、真空控制、模式与示教定位）。</summary>
    public static class ManualControl
    {
        /// <summary>X1轴正转。</summary>
        public static readonly DevicePoint<bool> X1Forward =
            new(new DevicePointKey(ProfileId, "Manual.X1.Forward"), DeviceAccess.ReadWrite);

        /// <summary>X1轴反转。</summary>
        public static readonly DevicePoint<bool> X1Reverse =
            new(new DevicePointKey(ProfileId, "Manual.X1.Reverse"), DeviceAccess.ReadWrite);

        /// <summary>Y1轴正转。</summary>
        public static readonly DevicePoint<bool> Y1Forward =
            new(new DevicePointKey(ProfileId, "Manual.Y1.Forward"), DeviceAccess.ReadWrite);

        /// <summary>Y1轴反转。</summary>
        public static readonly DevicePoint<bool> Y1Reverse =
            new(new DevicePointKey(ProfileId, "Manual.Y1.Reverse"), DeviceAccess.ReadWrite);

        /// <summary>Z1轴正转。</summary>
        public static readonly DevicePoint<bool> Z1Forward =
            new(new DevicePointKey(ProfileId, "Manual.Z1.Forward"), DeviceAccess.ReadWrite);

        /// <summary>Z1轴反转。</summary>
        public static readonly DevicePoint<bool> Z1Reverse =
            new(new DevicePointKey(ProfileId, "Manual.Z1.Reverse"), DeviceAccess.ReadWrite);

        /// <summary>R1轴正转。</summary>
        public static readonly DevicePoint<bool> R1Forward =
            new(new DevicePointKey(ProfileId, "Manual.R1.Forward"), DeviceAccess.ReadWrite);

        /// <summary>R1轴反转。</summary>
        public static readonly DevicePoint<bool> R1Reverse =
            new(new DevicePointKey(ProfileId, "Manual.R1.Reverse"), DeviceAccess.ReadWrite);

        /// <summary>X2轴正转。</summary>
        public static readonly DevicePoint<bool> X2Forward =
            new(new DevicePointKey(ProfileId, "Manual.X2.Forward"), DeviceAccess.ReadWrite);

        /// <summary>X2轴反转。</summary>
        public static readonly DevicePoint<bool> X2Reverse =
            new(new DevicePointKey(ProfileId, "Manual.X2.Reverse"), DeviceAccess.ReadWrite);

        /// <summary>Y2轴正转。</summary>
        public static readonly DevicePoint<bool> Y2Forward =
            new(new DevicePointKey(ProfileId, "Manual.Y2.Forward"), DeviceAccess.ReadWrite);

        /// <summary>Y2轴反转。</summary>
        public static readonly DevicePoint<bool> Y2Reverse =
            new(new DevicePointKey(ProfileId, "Manual.Y2.Reverse"), DeviceAccess.ReadWrite);

        /// <summary>Z2轴正转。</summary>
        public static readonly DevicePoint<bool> Z2Forward =
            new(new DevicePointKey(ProfileId, "Manual.Z2.Forward"), DeviceAccess.ReadWrite);

        /// <summary>Z2轴反转。</summary>
        public static readonly DevicePoint<bool> Z2Reverse =
            new(new DevicePointKey(ProfileId, "Manual.Z2.Reverse"), DeviceAccess.ReadWrite);

        /// <summary>R2轴正转。</summary>
        public static readonly DevicePoint<bool> R2Forward =
            new(new DevicePointKey(ProfileId, "Manual.R2.Forward"), DeviceAccess.ReadWrite);

        /// <summary>R2轴反转。</summary>
        public static readonly DevicePoint<bool> R2Reverse =
            new(new DevicePointKey(ProfileId, "Manual.R2.Reverse"), DeviceAccess.ReadWrite);

        /// <summary>机械手A真空1按钮。</summary>
        public static readonly DevicePoint<bool> RobotAVacuum1 =
            new(new DevicePointKey(ProfileId, "Manual.A.Vacuum1"), DeviceAccess.ReadWrite);

        /// <summary>机械手A破真空1按钮。</summary>
        public static readonly DevicePoint<bool> RobotABreakVacuum1 =
            new(new DevicePointKey(ProfileId, "Manual.A.BreakVacuum1"), DeviceAccess.ReadWrite);

        /// <summary>机械手A真空2按钮。</summary>
        public static readonly DevicePoint<bool> RobotAVacuum2 =
            new(new DevicePointKey(ProfileId, "Manual.A.Vacuum2"), DeviceAccess.ReadWrite);

        /// <summary>机械手A破真空2按钮。</summary>
        public static readonly DevicePoint<bool> RobotABreakVacuum2 =
            new(new DevicePointKey(ProfileId, "Manual.A.BreakVacuum2"), DeviceAccess.ReadWrite);

        /// <summary>机械手A真空3按钮。</summary>
        public static readonly DevicePoint<bool> RobotAVacuum3 =
            new(new DevicePointKey(ProfileId, "Manual.A.Vacuum3"), DeviceAccess.ReadWrite);

        /// <summary>机械手A破真空3按钮。</summary>
        public static readonly DevicePoint<bool> RobotABreakVacuum3 =
            new(new DevicePointKey(ProfileId, "Manual.A.BreakVacuum3"), DeviceAccess.ReadWrite);

        /// <summary>机械手B真空1按钮。</summary>
        public static readonly DevicePoint<bool> RobotBVacuum1 =
            new(new DevicePointKey(ProfileId, "Manual.B.Vacuum1"), DeviceAccess.ReadWrite);

        /// <summary>机械手B破真空1按钮。</summary>
        public static readonly DevicePoint<bool> RobotBBreakVacuum1 =
            new(new DevicePointKey(ProfileId, "Manual.B.BreakVacuum1"), DeviceAccess.ReadWrite);

        /// <summary>机械手B真空2按钮。</summary>
        public static readonly DevicePoint<bool> RobotBVacuum2 =
            new(new DevicePointKey(ProfileId, "Manual.B.Vacuum2"), DeviceAccess.ReadWrite);

        /// <summary>机械手B破真空2按钮。</summary>
        public static readonly DevicePoint<bool> RobotBBreakVacuum2 =
            new(new DevicePointKey(ProfileId, "Manual.B.BreakVacuum2"), DeviceAccess.ReadWrite);

        /// <summary>机械手B真空3按钮。</summary>
        public static readonly DevicePoint<bool> RobotBVacuum3 =
            new(new DevicePointKey(ProfileId, "Manual.B.Vacuum3"), DeviceAccess.ReadWrite);

        /// <summary>机械手B破真空3按钮。</summary>
        public static readonly DevicePoint<bool> RobotBBreakVacuum3 =
            new(new DevicePointKey(ProfileId, "Manual.B.BreakVacuum3"), DeviceAccess.ReadWrite);

        /// <summary>A区流程复位按钮。</summary>
        public static readonly DevicePoint<bool> AFlowReset =
            new(new DevicePointKey(ProfileId, "Manual.A.FlowReset"), DeviceAccess.ReadWrite);

        /// <summary>A区轴使能按钮。</summary>
        public static readonly DevicePoint<bool> AAxisEnable =
            new(new DevicePointKey(ProfileId, "Manual.A.AxisEnable"), DeviceAccess.ReadWrite);

        /// <summary>A区停止按钮_HMI。</summary>
        public static readonly DevicePoint<bool> AStopHmi =
            new(new DevicePointKey(ProfileId, "Manual.A.StopHmi"), DeviceAccess.ReadWrite);

        /// <summary>B区流程复位按钮。</summary>
        public static readonly DevicePoint<bool> BFlowReset =
            new(new DevicePointKey(ProfileId, "Manual.B.FlowReset"), DeviceAccess.ReadWrite);

        /// <summary>B区轴使能按钮。</summary>
        public static readonly DevicePoint<bool> BAxisEnable =
            new(new DevicePointKey(ProfileId, "Manual.B.AxisEnable"), DeviceAccess.ReadWrite);

        /// <summary>B区停止按钮_HMI。</summary>
        public static readonly DevicePoint<bool> BStopHmi =
            new(new DevicePointKey(ProfileId, "Manual.B.StopHmi"), DeviceAccess.ReadWrite);

        /// <summary>A区寸动坐标。</summary>
        public static readonly DevicePoint<double> AJogDistance =
            new(new DevicePointKey(ProfileId, "Manual.A.JogDistance"), DeviceAccess.ReadWrite);

        /// <summary>A区连续/寸动切换按钮。</summary>
        public static readonly DevicePoint<bool> AJogMode =
            new(new DevicePointKey(ProfileId, "Manual.A.JogMode"), DeviceAccess.ReadWrite);

        /// <summary>B区寸动坐标。</summary>
        public static readonly DevicePoint<double> BJogDistance =
            new(new DevicePointKey(ProfileId, "Manual.B.JogDistance"), DeviceAccess.ReadWrite);

        /// <summary>B区连续/寸动切换按钮。</summary>
        public static readonly DevicePoint<bool> BJogMode =
            new(new DevicePointKey(ProfileId, "Manual.B.JogMode"), DeviceAccess.ReadWrite);

        /// <summary>X1轴手动定位坐标。</summary>
        public static readonly DevicePoint<double> ATargetCoordX =
            new(new DevicePointKey(ProfileId, "Manual.A.TargetCoordX"), DeviceAccess.ReadWrite);

        /// <summary>Y1轴手动定位坐标。</summary>
        public static readonly DevicePoint<double> ATargetCoordY =
            new(new DevicePointKey(ProfileId, "Manual.A.TargetCoordY"), DeviceAccess.ReadWrite);

        /// <summary>Z1轴手动定位坐标。</summary>
        public static readonly DevicePoint<double> ATargetCoordZ =
            new(new DevicePointKey(ProfileId, "Manual.A.TargetCoordZ"), DeviceAccess.ReadWrite);

        /// <summary>R1轴手动定位坐标。</summary>
        public static readonly DevicePoint<double> ATargetCoordR =
            new(new DevicePointKey(ProfileId, "Manual.A.TargetCoordR"), DeviceAccess.ReadWrite);

        /// <summary>A区手动定位按钮。</summary>
        public static readonly DevicePoint<bool> ATriggerPositioning =
            new(new DevicePointKey(ProfileId, "Manual.A.TriggerPositioning"), DeviceAccess.ReadWrite);

        /// <summary>X2轴手动定位坐标。</summary>
        public static readonly DevicePoint<double> BTargetCoordX =
            new(new DevicePointKey(ProfileId, "Manual.B.TargetCoordX"), DeviceAccess.ReadWrite);

        /// <summary>Y2轴手动定位坐标。</summary>
        public static readonly DevicePoint<double> BTargetCoordY =
            new(new DevicePointKey(ProfileId, "Manual.B.TargetCoordY"), DeviceAccess.ReadWrite);

        /// <summary>Z2轴手动定位坐标。</summary>
        public static readonly DevicePoint<double> BTargetCoordZ =
            new(new DevicePointKey(ProfileId, "Manual.B.TargetCoordZ"), DeviceAccess.ReadWrite);

        /// <summary>R2轴手动定位坐标。</summary>
        public static readonly DevicePoint<double> BTargetCoordR =
            new(new DevicePointKey(ProfileId, "Manual.B.TargetCoordR"), DeviceAccess.ReadWrite);

        /// <summary>B区手动定位按钮。</summary>
        public static readonly DevicePoint<bool> BTriggerPositioning =
            new(new DevicePointKey(ProfileId, "Manual.B.TriggerPositioning"), DeviceAccess.ReadWrite);

    }

    /// <summary>
    /// 标准现场 OPC UA 符号节点字典（对齐《码垛机信号交互V1.2》）。
    /// Key: 逻辑点位名；Value: OPC UA 符号 NodeId。
    /// </summary>
    public static IReadOnlyDictionary<string, string> DefaultOpcUaNodeIds { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // A区任务发送
        ["Task.A.Request"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"PC发送命令请求\"",
        ["Task.A.CommandId"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"PC发送命令号\"",
        ["Task.A.PickCoordX"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送X轴取料位坐标\"",
        ["Task.A.PickCoordY"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送Y轴取料位坐标\"",
        ["Task.A.PickCoordZ"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送Z轴取料位坐标\"",
        ["Task.A.PickCoordR"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送R轴取料位坐标\"",
        ["Task.A.PrePlaceCoordX"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送X轴预放位坐标\"",
        ["Task.A.PrePlaceCoordY"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送Y轴预放位坐标\"",
        ["Task.A.PrePlaceCoordZ"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送Z轴预放位坐标\"",
        ["Task.A.PrePlaceCoordR"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送R轴预放位坐标\"",
        ["Task.A.TargetCoordX"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送X轴目标位坐标\"",
        ["Task.A.TargetCoordY"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送Y轴目标位坐标\"",
        ["Task.A.TargetCoordZ"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送Z轴目标位坐标\"",
        ["Task.A.TargetCoordR"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送R轴目标位坐标\"",
        ["Task.A.BoxCode"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送箱号\"",
        ["Task.A.PalletCode"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送垛编号\"",
        ["Task.A.TargetLayer"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送目标层数\"",
        ["Task.A.TargetBox"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送目标箱数\"",
        ["Task.A.TotalLayers"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送目标总层数\"",
        ["Task.A.TotalBoxes"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送目标总箱数\"",
        ["Task.A.SuctionCups"] = "ns=3;s=\"任务交互\".\"A区命令发送\".\"发送吸盘数量\"",

        // A区任务回复
        ["Task.A.ReplyRequest"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"PLC回复命令请求\"",
        ["Task.A.ReplyCommandId"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"PLC回复命令号\"",
        ["Task.A.EchoPickCoordX"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收X轴取料位坐标\"",
        ["Task.A.EchoPickCoordY"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收Y轴取料位坐标\"",
        ["Task.A.EchoPickCoordZ"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收Z轴取料位坐标\"",
        ["Task.A.EchoPickCoordR"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收R轴取料位坐标\"",
        ["Task.A.EchoPrePlaceCoordX"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收X轴预放位坐标\"",
        ["Task.A.EchoPrePlaceCoordY"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收Y轴预放位坐标\"",
        ["Task.A.EchoPrePlaceCoordZ"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收Z轴预放位坐标\"",
        ["Task.A.EchoPrePlaceCoordR"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收R轴预放位坐标\"",
        ["Task.A.EchoTargetCoordX"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收X轴目标位坐标\"",
        ["Task.A.EchoTargetCoordY"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收Y轴目标位坐标\"",
        ["Task.A.EchoTargetCoordZ"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收Z轴目标位坐标\"",
        ["Task.A.EchoTargetCoordR"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收R轴目标位坐标\"",
        ["Task.A.EchoBoxCode"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收箱号\"",
        ["Task.A.EchoPalletCode"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收垛编号\"",
        ["Task.A.EchoTargetLayer"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收目标层数\"",
        ["Task.A.EchoTargetBox"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收目标箱数\"",
        ["Task.A.EchoTotalLayers"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收目标总层数\"",
        ["Task.A.EchoTotalBoxes"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收目标总箱数\"",
        ["Task.A.EchoSuctionCups"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"接收吸盘数量\"",
        ["Task.A.TaskStatus"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"PLC回复任务状态\"",
        ["Task.A.ErrorCode"] = "ns=3;s=\"任务交互\".\"A区命令回复\".\"PLC反馈错误\"",

        // B区任务发送
        ["Task.B.Request"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"PC发送命令请求\"",
        ["Task.B.CommandId"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"PC发送命令号\"",
        ["Task.B.PickCoordX"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送X轴取料位坐标\"",
        ["Task.B.PickCoordY"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送Y轴取料位坐标\"",
        ["Task.B.PickCoordZ"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送Z轴取料位坐标\"",
        ["Task.B.PickCoordR"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送R轴取料位坐标\"",
        ["Task.B.PrePlaceCoordX"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送X轴预放位坐标\"",
        ["Task.B.PrePlaceCoordY"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送Y轴预放位坐标\"",
        ["Task.B.PrePlaceCoordZ"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送Z轴预放位坐标\"",
        ["Task.B.PrePlaceCoordR"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送R轴预放位坐标\"",
        ["Task.B.TargetCoordX"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送X轴目标位坐标\"",
        ["Task.B.TargetCoordY"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送Y轴目标位坐标\"",
        ["Task.B.TargetCoordZ"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送Z轴目标位坐标\"",
        ["Task.B.TargetCoordR"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送R轴目标位坐标\"",
        ["Task.B.BoxCode"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送箱号\"",
        ["Task.B.PalletCode"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送垛编号\"",
        ["Task.B.TargetLayer"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送目标层数\"",
        ["Task.B.TargetBox"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送目标箱数\"",
        ["Task.B.TotalLayers"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送目标总层数\"",
        ["Task.B.TotalBoxes"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送目标总箱数\"",
        ["Task.B.SuctionCups"] = "ns=3;s=\"任务交互\".\"B区命令发送\".\"发送吸盘数量\"",

        // B区任务回复
        ["Task.B.ReplyRequest"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"PLC回复命令请求\"",
        ["Task.B.ReplyCommandId"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"PLC回复命令号\"",
        ["Task.B.EchoPickCoordX"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收X轴取料位坐标\"",
        ["Task.B.EchoPickCoordY"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收Y轴取料位坐标\"",
        ["Task.B.EchoPickCoordZ"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收Z轴取料位坐标\"",
        ["Task.B.EchoPickCoordR"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收R轴取料位坐标\"",
        ["Task.B.EchoPrePlaceCoordX"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收X轴预放位坐标\"",
        ["Task.B.EchoPrePlaceCoordY"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收Y轴预放位坐标\"",
        ["Task.B.EchoPrePlaceCoordZ"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收Z轴预放位坐标\"",
        ["Task.B.EchoPrePlaceCoordR"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收R轴预放位坐标\"",
        ["Task.B.EchoTargetCoordX"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收X轴目标位坐标\"",
        ["Task.B.EchoTargetCoordY"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收Y轴目标位坐标\"",
        ["Task.B.EchoTargetCoordZ"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收Z轴目标位坐标\"",
        ["Task.B.EchoTargetCoordR"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收R轴目标位坐标\"",
        ["Task.B.EchoBoxCode"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收箱号\"",
        ["Task.B.EchoPalletCode"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收垛编号\"",
        ["Task.B.EchoTargetLayer"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收目标层数\"",
        ["Task.B.EchoTargetBox"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收目标箱数\"",
        ["Task.B.EchoTotalLayers"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收目标总层数\"",
        ["Task.B.EchoTotalBoxes"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收目标总箱数\"",
        ["Task.B.EchoSuctionCups"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"接收吸盘数量\"",
        ["Task.B.TaskStatus"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"PLC回复任务状态\"",
        ["Task.B.ErrorCode"] = "ns=3;s=\"任务交互\".\"B区命令回复\".\"PLC反馈错误\"",

        // 上位机读写变量
        ["Watchdog.Heartbeat"] = "ns=3;s=\"上位机读写变量\".\"上位机在线状态\"",
        ["PalletStation.Codes"] = "ns=3;s=\"上位机读写变量\".\"垛编号\"",
        ["PalletStation.Statuses"] = "ns=3;s=\"上位机读写变量\".\"垛状态\"",
        ["PalletStation.TotalLayers"] = "ns=3;s=\"上位机读写变量\".\"垛总层数\"",
        ["PalletStation.TotalBoxes"] = "ns=3;s=\"上位机读写变量\".\"垛总箱数\"",
        ["PalletStation.CurrentLayers"] = "ns=3;s=\"上位机读写变量\".\"垛当前层数\"",
        ["PalletStation.CurrentBoxes"] = "ns=3;s=\"上位机读写变量\".\"垛当前箱数\"",

        // PLC状态变量 - A区专属 (读取A区变量)
        ["Status.A.Online"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"机械手在线状态\"",
        ["Status.A.RunState"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"机械手运行状态\"",
        ["Position.A.ActualX"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"X轴当前坐标\"",
        ["Position.A.ActualY"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"Y轴当前坐标\"",
        ["Position.A.ActualZ"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"Z轴当前坐标\"",
        ["Position.A.ActualR"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"R轴当前坐标\"",
        ["Pallet.A.CurrentCode"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前码垛编号\"",
        ["Pallet.A.CurrentTotalLayers"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前垛总层数\"",
        ["Pallet.A.CurrentTotalBoxes"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前垛总箱数\"",
        ["Pallet.A.CurrentLayer"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前码层数\"",
        ["Pallet.A.CurrentBox"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前码箱数\"",

        // PLC状态变量 - B区专属 (读取B区变量)
        ["Status.B.Online"] = "ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"机械手在线状态\"",
        ["Status.B.RunState"] = "ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"机械手运行状态\"",
        ["Position.B.ActualX"] = "ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"X轴当前坐标\"",
        ["Position.B.ActualY"] = "ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"Y轴当前坐标\"",
        ["Position.B.ActualZ"] = "ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"Z轴当前坐标\"",
        ["Position.B.ActualR"] = "ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"R轴当前坐标\"",
        ["Pallet.B.CurrentCode"] = "ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"当前码垛编号\"",
        ["Pallet.B.CurrentTotalLayers"] = "ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"当前垛总层数\"",
        ["Pallet.B.CurrentTotalBoxes"] = "ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"当前垛总箱数\"",
        ["Pallet.B.CurrentLayer"] = "ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"当前码层数\"",
        ["Pallet.B.CurrentBox"] = "ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"当前码箱数\"",

        // 向下兼容别名 (设备私有台账上下文可覆盖)
        ["Status.Online"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"机械手在线状态\"",
        ["Status.RunState"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"机械手运行状态\"",
        ["Position.ActualX"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"X轴当前坐标\"",
        ["Position.ActualY"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"Y轴当前坐标\"",
        ["Position.ActualZ"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"Z轴当前坐标\"",
        ["Position.ActualR"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"R轴当前坐标\"",
        ["Pallet.CurrentCode"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前码垛编号\"",
        ["Pallet.CurrentTotalLayers"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前垛总层数\"",
        ["Pallet.CurrentTotalBoxes"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前垛总箱数\"",
        ["Pallet.CurrentLayer"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前码层数\"",
        ["Pallet.CurrentBox"] = "ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前码箱数\"",
        ["Alarm.A.StopAlarms"] = "ns=3;s=\"PLC状态变量\".\"A区停机报警\"",
        ["Alarm.A.WarningAlarms"] = "ns=3;s=\"PLC状态变量\".\"A区警告报警\"",
        ["Alarm.B.StopAlarms"] = "ns=3;s=\"PLC状态变量\".\"B区停机报警\"",
        ["Alarm.B.WarningAlarms"] = "ns=3;s=\"PLC状态变量\".\"B区警告报警\"",
        ["Alarm.A.Dialog"] = "ns=3;s=\"PLC状态变量\".\"A区报警弹窗\"",
        ["Alarm.A.ConfirmBtn"] = "ns=3;s=\"PLC状态变量\".\"A区报警弹窗是按钮\"",
        ["Alarm.A.CancelBtn"] = "ns=3;s=\"PLC状态变量\".\"A区报警弹窗否按钮\"",
        ["Status.A.CurrentBoxCode"] = "ns=3;s=\"PLC状态变量\".\"A区机械手当前箱号\"",
        ["Alarm.B.Dialog"] = "ns=3;s=\"PLC状态变量\".\"B区报警弹窗\"",
        ["Alarm.B.ConfirmBtn"] = "ns=3;s=\"PLC状态变量\".\"B区报警弹窗是按钮\"",
        ["Alarm.B.CancelBtn"] = "ns=3;s=\"PLC状态变量\".\"B区报警弹窗否按钮\"",
        ["Status.B.CurrentBoxCode"] = "ns=3;s=\"PLC状态变量\".\"B区机械手当前箱号\"",
        // Sheet 4: HMI读写表扩展节点 (共 376 点)
        ["IO.A.Input.Start"] = "ns=3;s=\"A区启动按钮\"",
        ["IO.B.Input.Start"] = "ns=3;s=\"B区启动按钮\"",
        ["IO.A.Input.Stop"] = "ns=3;s=\"A区停止按钮\"",
        ["IO.B.Input.Stop"] = "ns=3;s=\"B区停止按钮\"",
        ["IO.A.Input.EmergencyStop"] = "ns=3;s=\"A区急停按钮1\"",
        ["IO.B.Input.EmergencyStop"] = "ns=3;s=\"B区急停按钮\"",
        ["IO.A.Input.AlarmReset"] = "ns=3;s=\"A区报警复位\"",
        ["IO.B.Input.AlarmReset"] = "ns=3;s=\"B区报警复位\"",
        ["IO.A.Input.Interlock"] = "ns=3;s=\"A区连锁输入\"",
        ["IO.B.Input.Interlock"] = "ns=3;s=\"B区连锁输入\"",
        ["IO.A.Input.CameraAlarm"] = "ns=3;s=\"A区相机检测报警\"",
        ["IO.B.Input.CameraAlarm"] = "ns=3;s=\"B区相机检测报警\"",
        ["IO.A.Input.Spare1"] = "ns=3;s=\"A区急停按钮2\"",
        ["IO.B.Input.Spare1"] = "ns=3;s=\"B区输入备用1\"",
        ["IO.A.Input.Spare2"] = "ns=3;s=\"A区输入备用2\"",
        ["IO.B.Input.Spare2"] = "ns=3;s=\"B区输入备用2\"",
        ["IO.A.Input.Spare3"] = "ns=3;s=\"A区输入备用3\"",
        ["IO.B.Input.Spare3"] = "ns=3;s=\"B区输入备用3\"",
        ["IO.A.Input.MaterialPresent"] = "ns=3;s=\"A区取料感应\"",
        ["IO.B.Input.MaterialPresent"] = "ns=3;s=\"B区取料感应\"",
        ["IO.A.Input.MaterialPress1"] = "ns=3;s=\"A区取料下压感应1\"",
        ["IO.B.Input.MaterialPress1"] = "ns=3;s=\"B区取料下压感应1\"",
        ["IO.A.Input.MaterialPress2"] = "ns=3;s=\"A区取料下压感应2\"",
        ["IO.B.Input.MaterialPress2"] = "ns=3;s=\"B区取料下压感应2\"",
        ["IO.A.Input.A101.Confirm"] = "ns=3;s=\"A101确认按钮\"",
        ["IO.B.Input.B101.Confirm"] = "ns=3;s=\"B101确认按钮\"",
        ["IO.A.Input.A101.ClearPallet"] = "ns=3;s=\"A101清托按钮\"",
        ["IO.B.Input.B101.ClearPallet"] = "ns=3;s=\"B101清托按钮\"",
        ["IO.A.Input.A101.PalletPresent"] = "ns=3;s=\"A101托盘感应\"",
        ["IO.B.Input.B101.PalletPresent"] = "ns=3;s=\"B101托盘感应\"",
        ["IO.A.Input.Spare4"] = "ns=3;s=\"A区输入备用4\"",
        ["IO.B.Input.Spare4"] = "ns=3;s=\"B区输入备用4\"",
        ["IO.A.Input.A102.Confirm"] = "ns=3;s=\"A102确认按钮\"",
        ["IO.B.Input.B102.Confirm"] = "ns=3;s=\"B102确认按钮\"",
        ["IO.A.Input.A102.ClearPallet"] = "ns=3;s=\"A102清托按钮\"",
        ["IO.B.Input.B102.ClearPallet"] = "ns=3;s=\"B102清托按钮\"",
        ["IO.A.Input.A102.PalletPresent"] = "ns=3;s=\"A102托盘感应\"",
        ["IO.B.Input.B102.PalletPresent"] = "ns=3;s=\"B102托盘感应\"",
        ["IO.A.Input.Spare5"] = "ns=3;s=\"A区输入备用5\"",
        ["IO.B.Input.Spare5"] = "ns=3;s=\"B区输入备用5\"",
        ["IO.A.Input.A103.Confirm"] = "ns=3;s=\"A103确认按钮\"",
        ["IO.B.Input.B103.Confirm"] = "ns=3;s=\"B103确认按钮\"",
        ["IO.A.Input.A103.ClearPallet"] = "ns=3;s=\"A103清托按钮\"",
        ["IO.B.Input.B103.ClearPallet"] = "ns=3;s=\"B103清托按钮\"",
        ["IO.A.Input.A103.PalletPresent"] = "ns=3;s=\"A103托盘感应\"",
        ["IO.B.Input.B103.PalletPresent"] = "ns=3;s=\"B103托盘感应\"",
        ["IO.A.Input.Spare6"] = "ns=3;s=\"A区输入备用6\"",
        ["IO.B.Input.Spare6"] = "ns=3;s=\"B区输入备用6\"",
        ["IO.A.Input.A104.Confirm"] = "ns=3;s=\"A104确认按钮\"",
        ["IO.B.Input.B104.Confirm"] = "ns=3;s=\"B104确认按钮\"",
        ["IO.A.Input.A104.ClearPallet"] = "ns=3;s=\"A104清托按钮\"",
        ["IO.B.Input.B104.ClearPallet"] = "ns=3;s=\"B104清托按钮\"",
        ["IO.A.Input.A104.PalletPresent"] = "ns=3;s=\"A104托盘感应\"",
        ["IO.B.Input.B104.PalletPresent"] = "ns=3;s=\"B104托盘感应\"",
        ["IO.A.Input.Spare7"] = "ns=3;s=\"A区输入备用7\"",
        ["IO.B.Input.Spare7"] = "ns=3;s=\"B区输入备用7\"",
        ["IO.A.Input.A105.Confirm"] = "ns=3;s=\"A105确认按钮\"",
        ["IO.B.Input.B105.Confirm"] = "ns=3;s=\"B105确认按钮\"",
        ["IO.A.Input.A105.ClearPallet"] = "ns=3;s=\"A105清托按钮\"",
        ["IO.B.Input.B105.ClearPallet"] = "ns=3;s=\"B105清托按钮\"",
        ["IO.A.Input.A105.PalletPresent"] = "ns=3;s=\"A105托盘感应\"",
        ["IO.B.Input.B105.PalletPresent"] = "ns=3;s=\"B105托盘感应\"",
        ["IO.A.Input.Spare8"] = "ns=3;s=\"A区输入备用8\"",
        ["IO.B.Input.Spare8"] = "ns=3;s=\"B区输入备用8\"",
        ["IO.A.Input.A106.Confirm"] = "ns=3;s=\"A106确认按钮\"",
        ["IO.B.Input.B106.Confirm"] = "ns=3;s=\"B106确认按钮\"",
        ["IO.A.Input.A106.ClearPallet"] = "ns=3;s=\"A106清托按钮\"",
        ["IO.B.Input.B106.ClearPallet"] = "ns=3;s=\"B106清托按钮\"",
        ["IO.A.Input.A106.PalletPresent"] = "ns=3;s=\"A106托盘感应\"",
        ["IO.B.Input.B106.PalletPresent"] = "ns=3;s=\"B106托盘感应\"",
        ["IO.A.Input.Spare9"] = "ns=3;s=\"A区输入备用9\"",
        ["IO.B.Input.Spare9"] = "ns=3;s=\"B区输入备用9\"",
        ["IO.A.Input.A107.Confirm"] = "ns=3;s=\"A107确认按钮\"",
        ["IO.B.Input.B107.Confirm"] = "ns=3;s=\"B107确认按钮\"",
        ["IO.A.Input.A107.ClearPallet"] = "ns=3;s=\"A107清托按钮\"",
        ["IO.B.Input.B107.ClearPallet"] = "ns=3;s=\"B107清托按钮\"",
        ["IO.A.Input.A107.PalletPresent"] = "ns=3;s=\"A107托盘感应\"",
        ["IO.B.Input.B107.PalletPresent"] = "ns=3;s=\"B107托盘感应\"",
        ["IO.A.Input.Spare10"] = "ns=3;s=\"A区输入备用10\"",
        ["IO.B.Input.Spare10"] = "ns=3;s=\"B区输入备用10\"",
        ["IO.A.Input.A108.Confirm"] = "ns=3;s=\"A108确认按钮\"",
        ["IO.B.Input.B108.Confirm"] = "ns=3;s=\"B108确认按钮\"",
        ["IO.A.Input.A108.ClearPallet"] = "ns=3;s=\"A108清托按钮\"",
        ["IO.B.Input.B108.ClearPallet"] = "ns=3;s=\"B108清托按钮\"",
        ["IO.A.Input.A108.PalletPresent"] = "ns=3;s=\"A108托盘感应\"",
        ["IO.B.Input.B108.PalletPresent"] = "ns=3;s=\"B108托盘感应\"",
        ["IO.A.Input.Spare11"] = "ns=3;s=\"A区输入备用11\"",
        ["IO.B.Input.Spare11"] = "ns=3;s=\"B区输入备用11\"",
        ["IO.A.Input.A109.Confirm"] = "ns=3;s=\"A109确认按钮\"",
        ["IO.B.Input.B109.Confirm"] = "ns=3;s=\"B109确认按钮\"",
        ["IO.A.Input.A109.ClearPallet"] = "ns=3;s=\"A109清托按钮\"",
        ["IO.B.Input.B109.ClearPallet"] = "ns=3;s=\"B109清托按钮\"",
        ["IO.A.Input.A109.PalletPresent"] = "ns=3;s=\"A109托盘感应\"",
        ["IO.B.Input.B109.PalletPresent"] = "ns=3;s=\"B109托盘感应\"",
        ["IO.A.Input.Spare12"] = "ns=3;s=\"A区输入备用12\"",
        ["IO.B.Input.Spare12"] = "ns=3;s=\"B区输入备用12\"",
        ["IO.A.Input.A110.Confirm"] = "ns=3;s=\"A110确认按钮\"",
        ["IO.B.Input.B110.Confirm"] = "ns=3;s=\"B110确认按钮\"",
        ["IO.A.Input.A110.ClearPallet"] = "ns=3;s=\"A110清托按钮\"",
        ["IO.B.Input.B110.ClearPallet"] = "ns=3;s=\"B110清托按钮\"",
        ["IO.A.Input.A110.PalletPresent"] = "ns=3;s=\"A110托盘感应\"",
        ["IO.B.Input.B110.PalletPresent"] = "ns=3;s=\"B110托盘感应\"",
        ["IO.A.Input.Spare13"] = "ns=3;s=\"A区输入备用13\"",
        ["IO.B.Input.Spare13"] = "ns=3;s=\"B区输入备用13\"",
        ["IO.A.Input.Spare14"] = "ns=3;s=\"A区输入备用14\"",
        ["IO.B.Input.Spare14"] = "ns=3;s=\"B区输入备用14\"",
        ["IO.A.Input.Spare15"] = "ns=3;s=\"A区输入备用15\"",
        ["IO.B.Input.Spare15"] = "ns=3;s=\"B区输入备用15\"",
        ["IO.A.Input.Spare16"] = "ns=3;s=\"A区输入备用16\"",
        ["IO.B.Input.Spare16"] = "ns=3;s=\"B区输入备用16\"",
        ["IO.A.Input.Spare17"] = "ns=3;s=\"A区输入备用17\"",
        ["IO.B.Input.Spare17"] = "ns=3;s=\"B区输入备用17\"",
        ["IO.A.Input.Spare18"] = "ns=3;s=\"A区输入备用18\"",
        ["IO.B.Input.Spare18"] = "ns=3;s=\"B区输入备用18\"",
        ["IO.A.Input.Spare19"] = "ns=3;s=\"A区输入备用19\"",
        ["IO.B.Input.Spare19"] = "ns=3;s=\"B区输入备用19\"",
        ["IO.A.Input.Spare20"] = "ns=3;s=\"A区输入备用20\"",
        ["IO.B.Input.Spare20"] = "ns=3;s=\"B区输入备用20\"",
        ["IO.A.Input.Spare21"] = "ns=3;s=\"A区输入备用21\"",
        ["IO.B.Input.Spare21"] = "ns=3;s=\"B区输入备用21\"",
        ["IO.A.Input.Spare22"] = "ns=3;s=\"A区输入备用22\"",
        ["IO.B.Input.Spare22"] = "ns=3;s=\"B区输入备用22\"",
        ["IO.A.Input.Spare23"] = "ns=3;s=\"A区输入备用23\"",
        ["IO.B.Input.Spare23"] = "ns=3;s=\"B区输入备用23\"",
        ["IO.A.Input.Spare24"] = "ns=3;s=\"A区输入备用24\"",
        ["IO.B.Input.Spare24"] = "ns=3;s=\"B区输入备用24\"",
        ["IO.A.Input.Spare25"] = "ns=3;s=\"A区输入备用25\"",
        ["IO.B.Input.Spare25"] = "ns=3;s=\"B区输入备用25\"",
        ["IO.A.Output.GreenLight"] = "ns=3;s=\"A区绿灯\"",
        ["IO.B.Output.GreenLight"] = "ns=3;s=\"B区绿灯\"",
        ["IO.A.Output.YellowLight"] = "ns=3;s=\"A区黄灯\"",
        ["IO.B.Output.YellowLight"] = "ns=3;s=\"B区黄灯\"",
        ["IO.A.Output.RedLight"] = "ns=3;s=\"A区红灯\"",
        ["IO.B.Output.RedLight"] = "ns=3;s=\"B区红灯\"",
        ["IO.A.Output.Buzzer"] = "ns=3;s=\"A区蜂鸣器\"",
        ["IO.B.Output.Buzzer"] = "ns=3;s=\"B区蜂鸣器\"",
        ["IO.A.Output.Interlock"] = "ns=3;s=\"A区连锁输出\"",
        ["IO.B.Output.Interlock"] = "ns=3;s=\"B区连锁输出\"",
        ["IO.A.Output.Spare1"] = "ns=3;s=\"A区启动按钮绿灯\"",
        ["IO.B.Output.Spare1"] = "ns=3;s=\"B区启动按钮绿灯\"",
        ["IO.A.Output.Spare2"] = "ns=3;s=\"A区输出备用2\"",
        ["IO.B.Output.Spare2"] = "ns=3;s=\"B区输出备用2\"",
        ["IO.A.Output.Spare3"] = "ns=3;s=\"A区输出备用3\"",
        ["IO.B.Output.Spare3"] = "ns=3;s=\"B区输出备用3\"",
        ["IO.A.Output.A101.GreenLight"] = "ns=3;s=\"A101绿灯\"",
        ["IO.B.Output.B101.GreenLight"] = "ns=3;s=\"B101绿灯\"",
        ["IO.A.Output.A101.RedLight"] = "ns=3;s=\"A101红灯\"",
        ["IO.B.Output.B101.RedLight"] = "ns=3;s=\"B101红灯\"",
        ["IO.A.Output.A101.Buzzer"] = "ns=3;s=\"A101蜂鸣器\"",
        ["IO.B.Output.B101.Buzzer"] = "ns=3;s=\"B101蜂鸣器\"",
        ["IO.A.Output.A101.ButtonGreenLight"] = "ns=3;s=\"A101按钮绿灯\"",
        ["IO.B.Output.B101.ButtonGreenLight"] = "ns=3;s=\"B101按钮绿灯\"",
        ["IO.A.Output.A102.GreenLight"] = "ns=3;s=\"A102绿灯\"",
        ["IO.B.Output.B102.GreenLight"] = "ns=3;s=\"B102绿灯\"",
        ["IO.A.Output.A102.RedLight"] = "ns=3;s=\"A102红灯\"",
        ["IO.B.Output.B102.RedLight"] = "ns=3;s=\"B102红灯\"",
        ["IO.A.Output.A102.Buzzer"] = "ns=3;s=\"A102蜂鸣器\"",
        ["IO.B.Output.B102.Buzzer"] = "ns=3;s=\"B102蜂鸣器\"",
        ["IO.A.Output.A102.ButtonGreenLight"] = "ns=3;s=\"A102按钮绿灯\"",
        ["IO.B.Output.B102.ButtonGreenLight"] = "ns=3;s=\"B102按钮绿灯\"",
        ["IO.A.Output.A103.GreenLight"] = "ns=3;s=\"A103绿灯\"",
        ["IO.B.Output.B103.GreenLight"] = "ns=3;s=\"B103绿灯\"",
        ["IO.A.Output.A103.RedLight"] = "ns=3;s=\"A103红灯\"",
        ["IO.B.Output.B103.RedLight"] = "ns=3;s=\"B103红灯\"",
        ["IO.A.Output.A103.Buzzer"] = "ns=3;s=\"A103蜂鸣器\"",
        ["IO.B.Output.B103.Buzzer"] = "ns=3;s=\"B103蜂鸣器\"",
        ["IO.A.Output.A103.ButtonGreenLight"] = "ns=3;s=\"A103按钮绿灯\"",
        ["IO.B.Output.B103.ButtonGreenLight"] = "ns=3;s=\"B103按钮绿灯\"",
        ["IO.A.Output.A104.GreenLight"] = "ns=3;s=\"A104绿灯\"",
        ["IO.B.Output.B104.GreenLight"] = "ns=3;s=\"B104绿灯\"",
        ["IO.A.Output.A104.RedLight"] = "ns=3;s=\"A104红灯\"",
        ["IO.B.Output.B104.RedLight"] = "ns=3;s=\"B104红灯\"",
        ["IO.A.Output.A104.Buzzer"] = "ns=3;s=\"A104蜂鸣器\"",
        ["IO.B.Output.B104.Buzzer"] = "ns=3;s=\"B104蜂鸣器\"",
        ["IO.A.Output.A104.ButtonGreenLight"] = "ns=3;s=\"A104按钮绿灯\"",
        ["IO.B.Output.B104.ButtonGreenLight"] = "ns=3;s=\"B104按钮绿灯\"",
        ["IO.A.Output.A105.GreenLight"] = "ns=3;s=\"A105绿灯\"",
        ["IO.B.Output.B105.GreenLight"] = "ns=3;s=\"B105绿灯\"",
        ["IO.A.Output.A105.RedLight"] = "ns=3;s=\"A105红灯\"",
        ["IO.B.Output.B105.RedLight"] = "ns=3;s=\"B105红灯\"",
        ["IO.A.Output.A105.Buzzer"] = "ns=3;s=\"A105蜂鸣器\"",
        ["IO.B.Output.B105.Buzzer"] = "ns=3;s=\"B105蜂鸣器\"",
        ["IO.A.Output.A105.ButtonGreenLight"] = "ns=3;s=\"A105按钮绿灯\"",
        ["IO.B.Output.B105.ButtonGreenLight"] = "ns=3;s=\"B105按钮绿灯\"",
        ["IO.A.Output.A106.GreenLight"] = "ns=3;s=\"A106绿灯\"",
        ["IO.B.Output.B106.GreenLight"] = "ns=3;s=\"B106绿灯\"",
        ["IO.A.Output.A106.RedLight"] = "ns=3;s=\"A106红灯\"",
        ["IO.B.Output.B106.RedLight"] = "ns=3;s=\"B106红灯\"",
        ["IO.A.Output.A106.Buzzer"] = "ns=3;s=\"A106蜂鸣器\"",
        ["IO.B.Output.B106.Buzzer"] = "ns=3;s=\"B106蜂鸣器\"",
        ["IO.A.Output.A106.ButtonGreenLight"] = "ns=3;s=\"A106按钮绿灯\"",
        ["IO.B.Output.B106.ButtonGreenLight"] = "ns=3;s=\"B106按钮绿灯\"",
        ["IO.A.Output.A107.GreenLight"] = "ns=3;s=\"A107绿灯\"",
        ["IO.B.Output.B107.GreenLight"] = "ns=3;s=\"B107绿灯\"",
        ["IO.A.Output.A107.RedLight"] = "ns=3;s=\"A107红灯\"",
        ["IO.B.Output.B107.RedLight"] = "ns=3;s=\"B107红灯\"",
        ["IO.A.Output.A107.Buzzer"] = "ns=3;s=\"A107蜂鸣器\"",
        ["IO.B.Output.B107.Buzzer"] = "ns=3;s=\"B107蜂鸣器\"",
        ["IO.A.Output.A107.ButtonGreenLight"] = "ns=3;s=\"A107按钮绿灯\"",
        ["IO.B.Output.B107.ButtonGreenLight"] = "ns=3;s=\"B107按钮绿灯\"",
        ["IO.A.Output.A108.GreenLight"] = "ns=3;s=\"A108绿灯\"",
        ["IO.B.Output.B108.GreenLight"] = "ns=3;s=\"B108绿灯\"",
        ["IO.A.Output.A108.RedLight"] = "ns=3;s=\"A108红灯\"",
        ["IO.B.Output.B108.RedLight"] = "ns=3;s=\"B108红灯\"",
        ["IO.A.Output.A108.Buzzer"] = "ns=3;s=\"A108蜂鸣器\"",
        ["IO.B.Output.B108.Buzzer"] = "ns=3;s=\"B108蜂鸣器\"",
        ["IO.A.Output.A108.ButtonGreenLight"] = "ns=3;s=\"A108按钮绿灯\"",
        ["IO.B.Output.B108.ButtonGreenLight"] = "ns=3;s=\"B108按钮绿灯\"",
        ["IO.A.Output.A109.GreenLight"] = "ns=3;s=\"A109绿灯\"",
        ["IO.B.Output.B109.GreenLight"] = "ns=3;s=\"B109绿灯\"",
        ["IO.A.Output.A109.RedLight"] = "ns=3;s=\"A109红灯\"",
        ["IO.B.Output.B109.RedLight"] = "ns=3;s=\"B109红灯\"",
        ["IO.A.Output.A109.Buzzer"] = "ns=3;s=\"A109蜂鸣器\"",
        ["IO.B.Output.B109.Buzzer"] = "ns=3;s=\"B109蜂鸣器\"",
        ["IO.A.Output.A109.ButtonGreenLight"] = "ns=3;s=\"A109按钮绿灯\"",
        ["IO.B.Output.B109.ButtonGreenLight"] = "ns=3;s=\"B109按钮绿灯\"",
        ["IO.A.Output.A110.GreenLight"] = "ns=3;s=\"A110绿灯\"",
        ["IO.B.Output.B110.GreenLight"] = "ns=3;s=\"B110绿灯\"",
        ["IO.A.Output.A110.RedLight"] = "ns=3;s=\"A110红灯\"",
        ["IO.B.Output.B110.RedLight"] = "ns=3;s=\"B110红灯\"",
        ["IO.A.Output.A110.Buzzer"] = "ns=3;s=\"A110蜂鸣器\"",
        ["IO.B.Output.B110.Buzzer"] = "ns=3;s=\"B110蜂鸣器\"",
        ["IO.A.Output.A110.ButtonGreenLight"] = "ns=3;s=\"A110按钮绿灯\"",
        ["IO.B.Output.B110.ButtonGreenLight"] = "ns=3;s=\"B110按钮绿灯\"",
        ["IO.A.Output.Robot.Vacuum1"] = "ns=3;s=\"机械手A吸盘1真空\"",
        ["IO.B.Output.Robot.Vacuum1"] = "ns=3;s=\"机械手B吸盘1真空\"",
        ["IO.A.Output.Robot.BreakVacuum1"] = "ns=3;s=\"机械手A吸盘1破真空\"",
        ["IO.B.Output.Robot.BreakVacuum1"] = "ns=3;s=\"机械手B吸盘1破真空\"",
        ["IO.A.Output.Robot.Vacuum2"] = "ns=3;s=\"机械手A吸盘2真空\"",
        ["IO.B.Output.Robot.Vacuum2"] = "ns=3;s=\"机械手B吸盘2真空\"",
        ["IO.A.Output.Robot.BreakVacuum2"] = "ns=3;s=\"机械手A吸盘2破真空\"",
        ["IO.B.Output.Robot.BreakVacuum2"] = "ns=3;s=\"机械手B吸盘2破真空\"",
        ["IO.A.Output.Robot.Vacuum3"] = "ns=3;s=\"机械手A吸盘3真空\"",
        ["IO.B.Output.Robot.Vacuum3"] = "ns=3;s=\"机械手B吸盘3真空\"",
        ["IO.A.Output.Robot.BreakVacuum3"] = "ns=3;s=\"机械手A吸盘3破真空\"",
        ["IO.B.Output.Robot.BreakVacuum3"] = "ns=3;s=\"机械手B吸盘3破真空\"",
        ["IO.A.Output.Spare4"] = "ns=3;s=\"A区输出备用4\"",
        ["IO.B.Output.Spare4"] = "ns=3;s=\"B区输出备用4\"",
        ["IO.A.Output.Spare5"] = "ns=3;s=\"A区输出备用5\"",
        ["IO.B.Output.Spare5"] = "ns=3;s=\"B区输出备用5\"",
        ["IO.A.Output.Spare6"] = "ns=3;s=\"A区输出备用6\"",
        ["IO.B.Output.Spare6"] = "ns=3;s=\"B区输出备用6\"",
        ["IO.A.Output.Spare7"] = "ns=3;s=\"A区输出备用7\"",
        ["IO.B.Output.Spare7"] = "ns=3;s=\"B区输出备用7\"",
        ["IO.A.Output.Spare8"] = "ns=3;s=\"A区输出备用8\"",
        ["IO.B.Output.Spare8"] = "ns=3;s=\"B区输出备用8\"",
        ["IO.A.Output.Spare9"] = "ns=3;s=\"A区输出备用9\"",
        ["IO.B.Output.Spare9"] = "ns=3;s=\"B区输出备用9\"",
        ["IO.A.Output.Spare10"] = "ns=3;s=\"A区输出备用10\"",
        ["IO.B.Output.Spare10"] = "ns=3;s=\"B区输出备用10\"",
        ["IO.A.Output.Spare11"] = "ns=3;s=\"A区输出备用11\"",
        ["IO.B.Output.Spare11"] = "ns=3;s=\"B区输出备用11\"",
        ["IO.A.Output.Spare12"] = "ns=3;s=\"A区输出备用12\"",
        ["IO.B.Output.Spare12"] = "ns=3;s=\"B区输出备用12\"",
        ["IO.A.Output.Spare13"] = "ns=3;s=\"A区输出备用13\"",
        ["IO.B.Output.Spare13"] = "ns=3;s=\"B区输出备用13\"",
        ["Param.X1.FastSpeed"] = "ns=3;s=\"X1轴定位快速\"",
        ["Param.X1.SlowSpeed"] = "ns=3;s=\"X1轴定位慢速\"",
        ["Param.X1.ManualSpeed"] = "ns=3;s=\"X1轴手动速度\"",
        ["Param.X1.Acceleration"] = "ns=3;s=\"X1轴加速度\"",
        ["Param.X1.Deceleration"] = "ns=3;s=\"X1轴减速度\"",
        ["Param.X1.PositiveSoftLimit"] = "ns=3;s=\"X1轴正软限位\"",
        ["Param.X1.NegativeSoftLimit"] = "ns=3;s=\"X1轴负软限位\"",
        ["Param.X1.Calibrate"] = "ns=3;s=\"X1轴位置标定\"",
        ["Param.Y1.FastSpeed"] = "ns=3;s=\"Y1轴定位快速\"",
        ["Param.Y1.SlowSpeed"] = "ns=3;s=\"Y1轴定位慢速\"",
        ["Param.Y1.ManualSpeed"] = "ns=3;s=\"Y1轴手动速度\"",
        ["Param.Y1.Acceleration"] = "ns=3;s=\"Y1轴加速度\"",
        ["Param.Y1.Deceleration"] = "ns=3;s=\"Y1轴减速度\"",
        ["Param.Y1.PositiveSoftLimit"] = "ns=3;s=\"Y1轴正软限位\"",
        ["Param.Y1.NegativeSoftLimit"] = "ns=3;s=\"Y1轴负软限位\"",
        ["Param.Y1.Calibrate"] = "ns=3;s=\"Y1轴位置标定\"",
        ["Param.Z1.FastSpeed"] = "ns=3;s=\"Z1轴定位快速\"",
        ["Param.Z1.SlowSpeed"] = "ns=3;s=\"Z1轴定位慢速\"",
        ["Param.Z1.ManualSpeed"] = "ns=3;s=\"Z1轴手动速度\"",
        ["Param.Z1.Acceleration"] = "ns=3;s=\"Z1轴加速度\"",
        ["Param.Z1.Deceleration"] = "ns=3;s=\"Z1轴减速度\"",
        ["Param.Z1.PositiveSoftLimit"] = "ns=3;s=\"Z1轴正软限位\"",
        ["Param.Z1.NegativeSoftLimit"] = "ns=3;s=\"Z1轴负软限位\"",
        ["Param.Z1.Calibrate"] = "ns=3;s=\"Z1轴位置标定\"",
        ["Param.R1.FastSpeed"] = "ns=3;s=\"R1轴定位快速\"",
        ["Param.R1.SlowSpeed"] = "ns=3;s=\"R1轴定位慢速\"",
        ["Param.R1.ManualSpeed"] = "ns=3;s=\"R1轴手动速度\"",
        ["Param.R1.Acceleration"] = "ns=3;s=\"R1轴加速度\"",
        ["Param.R1.Deceleration"] = "ns=3;s=\"R1轴减速度\"",
        ["Param.R1.PositiveSoftLimit"] = "ns=3;s=\"R1轴正软限位\"",
        ["Param.R1.NegativeSoftLimit"] = "ns=3;s=\"R1轴负软限位\"",
        ["Param.R1.Calibrate"] = "ns=3;s=\"R1轴位置标定\"",
        ["Param.X2.FastSpeed"] = "ns=3;s=\"X2轴定位快速\"",
        ["Param.X2.SlowSpeed"] = "ns=3;s=\"X2轴定位慢速\"",
        ["Param.X2.ManualSpeed"] = "ns=3;s=\"X2轴手动速度\"",
        ["Param.X2.Acceleration"] = "ns=3;s=\"X2轴加速度\"",
        ["Param.X2.Deceleration"] = "ns=3;s=\"X2轴减速度\"",
        ["Param.X2.PositiveSoftLimit"] = "ns=3;s=\"X2轴正软限位\"",
        ["Param.X2.NegativeSoftLimit"] = "ns=3;s=\"X2轴负软限位\"",
        ["Param.X2.Calibrate"] = "ns=3;s=\"X2轴位置标定\"",
        ["Param.Y2.FastSpeed"] = "ns=3;s=\"Y2轴定位快速\"",
        ["Param.Y2.SlowSpeed"] = "ns=3;s=\"Y2轴定位慢速\"",
        ["Param.Y2.ManualSpeed"] = "ns=3;s=\"Y2轴手动速度\"",
        ["Param.Y2.Acceleration"] = "ns=3;s=\"Y2轴加速度\"",
        ["Param.Y2.Deceleration"] = "ns=3;s=\"Y2轴减速度\"",
        ["Param.Y2.PositiveSoftLimit"] = "ns=3;s=\"Y2轴正软限位\"",
        ["Param.Y2.NegativeSoftLimit"] = "ns=3;s=\"Y2轴负软限位\"",
        ["Param.Y2.Calibrate"] = "ns=3;s=\"Y2轴位置标定\"",
        ["Param.Z2.FastSpeed"] = "ns=3;s=\"Z2轴定位快速\"",
        ["Param.Z2.SlowSpeed"] = "ns=3;s=\"Z2轴定位慢速\"",
        ["Param.Z2.ManualSpeed"] = "ns=3;s=\"Z2轴手动速度\"",
        ["Param.Z2.Acceleration"] = "ns=3;s=\"Z2轴加速度\"",
        ["Param.Z2.Deceleration"] = "ns=3;s=\"Z2轴减速度\"",
        ["Param.Z2.PositiveSoftLimit"] = "ns=3;s=\"Z2轴正软限位\"",
        ["Param.Z2.NegativeSoftLimit"] = "ns=3;s=\"Z2轴负软限位\"",
        ["Param.Z2.Calibrate"] = "ns=3;s=\"Z2轴位置标定\"",
        ["Param.R2.FastSpeed"] = "ns=3;s=\"R2轴定位快速\"",
        ["Param.R2.SlowSpeed"] = "ns=3;s=\"R2轴定位慢速\"",
        ["Param.R2.ManualSpeed"] = "ns=3;s=\"R2轴手动速度\"",
        ["Param.R2.Acceleration"] = "ns=3;s=\"R2轴加速度\"",
        ["Param.R2.Deceleration"] = "ns=3;s=\"R2轴减速度\"",
        ["Param.R2.PositiveSoftLimit"] = "ns=3;s=\"R2轴正软限位\"",
        ["Param.R2.NegativeSoftLimit"] = "ns=3;s=\"R2轴负软限位\"",
        ["Param.R2.Calibrate"] = "ns=3;s=\"R2轴位置标定\"",
        ["Param.X1.StandbyPosition"] = "ns=3;s=\"X1轴待料位\"",
        ["Param.Y1.StandbyPosition"] = "ns=3;s=\"Y1轴待料位\"",
        ["Param.Z1.StandbyPosition"] = "ns=3;s=\"Z1轴待料位\"",
        ["Param.R1.StandbyPosition"] = "ns=3;s=\"R1轴待料位\"",
        ["Param.X2.StandbyPosition"] = "ns=3;s=\"X2轴待料位\"",
        ["Param.Y2.StandbyPosition"] = "ns=3;s=\"Y2轴待料位\"",
        ["Param.Z2.StandbyPosition"] = "ns=3;s=\"Z2轴待料位\"",
        ["Param.R2.StandbyPosition"] = "ns=3;s=\"R2轴待料位\"",
        ["Manual.X1.Forward"] = "ns=3;s=\"X1轴正转\"",
        ["Manual.X1.Reverse"] = "ns=3;s=\"X1轴反转\"",
        ["Manual.Y1.Forward"] = "ns=3;s=\"Y1轴正转\"",
        ["Manual.Y1.Reverse"] = "ns=3;s=\"Y1轴反转\"",
        ["Manual.Z1.Forward"] = "ns=3;s=\"Z1轴正转\"",
        ["Manual.Z1.Reverse"] = "ns=3;s=\"Z1轴反转\"",
        ["Manual.R1.Forward"] = "ns=3;s=\"R1轴正转\"",
        ["Manual.R1.Reverse"] = "ns=3;s=\"R1轴反转\"",
        ["Manual.X2.Forward"] = "ns=3;s=\"X2轴正转\"",
        ["Manual.X2.Reverse"] = "ns=3;s=\"X2轴反转\"",
        ["Manual.Y2.Forward"] = "ns=3;s=\"Y2轴正转\"",
        ["Manual.Y2.Reverse"] = "ns=3;s=\"Y2轴反转\"",
        ["Manual.Z2.Forward"] = "ns=3;s=\"Z2轴正转\"",
        ["Manual.Z2.Reverse"] = "ns=3;s=\"Z2轴反转\"",
        ["Manual.R2.Forward"] = "ns=3;s=\"R2轴正转\"",
        ["Manual.R2.Reverse"] = "ns=3;s=\"R2轴反转\"",
        ["Manual.A.Vacuum1"] = "ns=3;s=\"机械手A真空1按钮\"",
        ["Manual.A.BreakVacuum1"] = "ns=3;s=\"机械手A破真空1按钮\"",
        ["Manual.A.Vacuum2"] = "ns=3;s=\"机械手A真空2按钮\"",
        ["Manual.A.BreakVacuum2"] = "ns=3;s=\"机械手A破真空2按钮\"",
        ["Manual.A.Vacuum3"] = "ns=3;s=\"机械手A真空3按钮\"",
        ["Manual.A.BreakVacuum3"] = "ns=3;s=\"机械手A破真空3按钮\"",
        ["Manual.B.Vacuum1"] = "ns=3;s=\"机械手B真空1按钮\"",
        ["Manual.B.BreakVacuum1"] = "ns=3;s=\"机械手B破真空1按钮\"",
        ["Manual.B.Vacuum2"] = "ns=3;s=\"机械手B真空2按钮\"",
        ["Manual.B.BreakVacuum2"] = "ns=3;s=\"机械手B破真空2按钮\"",
        ["Manual.B.Vacuum3"] = "ns=3;s=\"机械手B真空3按钮\"",
        ["Manual.B.BreakVacuum3"] = "ns=3;s=\"机械手B破真空3按钮\"",
        ["Manual.A.FlowReset"] = "ns=3;s=\"A区流程复位按钮\"",
        ["Manual.A.AxisEnable"] = "ns=3;s=\"A区轴使能按钮\"",
        ["Manual.A.StopHmi"] = "ns=3;s=\"A区停止按钮_HMI\"",
        ["Manual.B.FlowReset"] = "ns=3;s=\"B区流程复位按钮\"",
        ["Manual.B.AxisEnable"] = "ns=3;s=\"B区轴使能按钮\"",
        ["Manual.B.StopHmi"] = "ns=3;s=\"B区停止按钮_HMI\"",
        ["Manual.A.JogDistance"] = "ns=3;s=\"A区寸动坐标\"",
        ["Manual.A.JogMode"] = "ns=3;s=\"A区连续/寸动切换按钮\"",
        ["Manual.B.JogDistance"] = "ns=3;s=\"B区寸动坐标\"",
        ["Manual.B.JogMode"] = "ns=3;s=\"B区连续/寸动切换按钮\"",
        ["Manual.A.TargetCoordX"] = "ns=3;s=\"X1轴手动定位坐标\"",
        ["Manual.A.TargetCoordY"] = "ns=3;s=\"Y1轴手动定位坐标\"",
        ["Manual.A.TargetCoordZ"] = "ns=3;s=\"Z1轴手动定位坐标\"",
        ["Manual.A.TargetCoordR"] = "ns=3;s=\"R1轴手动定位坐标\"",
        ["Manual.A.TriggerPositioning"] = "ns=3;s=\"A区手动定位按钮\"",
        ["Manual.B.TargetCoordX"] = "ns=3;s=\"X2轴手动定位坐标\"",
        ["Manual.B.TargetCoordY"] = "ns=3;s=\"Y2轴手动定位坐标\"",
        ["Manual.B.TargetCoordZ"] = "ns=3;s=\"Z2轴手动定位坐标\"",
        ["Manual.B.TargetCoordR"] = "ns=3;s=\"R2轴手动定位坐标\"",
        ["Manual.B.TriggerPositioning"] = "ns=3;s=\"B区手动定位按钮\"",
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

            // PLC 状态变量 - A区专属 (正交体系)
            new DevicePointDefinition("Status.A.Online", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Status.A.RunState", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Position.A.ActualX", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Position.A.ActualY", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Position.A.ActualZ", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Position.A.ActualR", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Pallet.A.CurrentCode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Pallet.A.CurrentTotalLayers", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Pallet.A.CurrentTotalBoxes", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Pallet.A.CurrentLayer", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Pallet.A.CurrentBox", DeviceAccess.ReadObserve, typeof(int)),

            // PLC 状态变量 - B区专属 (正交体系)
            new DevicePointDefinition("Status.B.Online", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Status.B.RunState", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Position.B.ActualX", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Position.B.ActualY", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Position.B.ActualZ", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Position.B.ActualR", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Pallet.B.CurrentCode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Pallet.B.CurrentTotalLayers", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Pallet.B.CurrentTotalBoxes", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Pallet.B.CurrentLayer", DeviceAccess.ReadObserve, typeof(int)),
            new DevicePointDefinition("Pallet.B.CurrentBox", DeviceAccess.ReadObserve, typeof(int)),

            // 向下兼容别名 (设备私有上下文)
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
            // IOAInput (64 点)
            new DevicePointDefinition("IO.A.Input.Start", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Stop", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.EmergencyStop", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.AlarmReset", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Interlock", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.CameraAlarm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare1", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare2", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare3", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.MaterialPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.MaterialPress1", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.MaterialPress2", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A101.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A101.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A101.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare4", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A102.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A102.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A102.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare5", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A103.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A103.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A103.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare6", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A104.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A104.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A104.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare7", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A105.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A105.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A105.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare8", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A106.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A106.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A106.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare9", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A107.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A107.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A107.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare10", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A108.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A108.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A108.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare11", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A109.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A109.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A109.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare12", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A110.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A110.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.A110.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare13", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare14", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare15", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare16", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare17", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare18", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare19", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare20", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare21", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare22", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare23", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare24", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.A.Input.Spare25", DeviceAccess.ReadObserve, typeof(bool)),
            // IOBInput (64 点)
            new DevicePointDefinition("IO.B.Input.Start", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Stop", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.EmergencyStop", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.AlarmReset", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Interlock", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.CameraAlarm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare1", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare2", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare3", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.MaterialPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.MaterialPress1", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.MaterialPress2", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B101.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B101.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B101.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare4", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B102.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B102.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B102.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare5", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B103.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B103.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B103.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare6", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B104.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B104.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B104.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare7", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B105.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B105.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B105.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare8", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B106.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B106.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B106.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare9", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B107.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B107.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B107.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare10", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B108.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B108.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B108.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare11", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B109.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B109.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B109.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare12", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B110.Confirm", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B110.ClearPallet", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.B110.PalletPresent", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare13", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare14", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare15", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare16", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare17", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare18", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare19", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare20", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare21", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare22", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare23", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare24", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("IO.B.Input.Spare25", DeviceAccess.ReadObserve, typeof(bool)),
            // IOAOutput (64 点)
            new DevicePointDefinition("IO.A.Output.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.YellowLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Interlock", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Spare1", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Spare2", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Spare3", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A101.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A101.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A101.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A101.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A102.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A102.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A102.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A102.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A103.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A103.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A103.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A103.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A104.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A104.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A104.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A104.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A105.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A105.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A105.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A105.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A106.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A106.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A106.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A106.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A107.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A107.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A107.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A107.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A108.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A108.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A108.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A108.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A109.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A109.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A109.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A109.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A110.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A110.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A110.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.A110.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Robot.Vacuum1", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Robot.BreakVacuum1", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Robot.Vacuum2", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Robot.BreakVacuum2", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Robot.Vacuum3", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Robot.BreakVacuum3", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Spare4", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Spare5", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Spare6", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Spare7", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Spare8", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Spare9", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Spare10", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Spare11", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Spare12", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.A.Output.Spare13", DeviceAccess.ReadWrite, typeof(bool)),
            // IOBOutput (64 点)
            new DevicePointDefinition("IO.B.Output.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.YellowLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Interlock", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Spare1", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Spare2", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Spare3", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B101.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B101.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B101.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B101.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B102.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B102.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B102.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B102.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B103.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B103.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B103.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B103.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B104.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B104.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B104.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B104.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B105.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B105.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B105.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B105.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B106.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B106.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B106.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B106.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B107.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B107.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B107.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B107.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B108.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B108.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B108.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B108.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B109.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B109.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B109.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B109.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B110.GreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B110.RedLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B110.Buzzer", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.B110.ButtonGreenLight", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Robot.Vacuum1", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Robot.BreakVacuum1", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Robot.Vacuum2", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Robot.BreakVacuum2", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Robot.Vacuum3", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Robot.BreakVacuum3", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Spare4", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Spare5", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Spare6", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Spare7", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Spare8", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Spare9", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Spare10", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Spare11", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Spare12", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("IO.B.Output.Spare13", DeviceAccess.ReadWrite, typeof(bool)),
            // MotionParams (72 点)
            new DevicePointDefinition("Param.X1.FastSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X1.SlowSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X1.ManualSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X1.Acceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X1.Deceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X1.PositiveSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X1.NegativeSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X1.Calibrate", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Param.Y1.FastSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y1.SlowSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y1.ManualSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y1.Acceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y1.Deceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y1.PositiveSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y1.NegativeSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y1.Calibrate", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Param.Z1.FastSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z1.SlowSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z1.ManualSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z1.Acceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z1.Deceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z1.PositiveSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z1.NegativeSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z1.Calibrate", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Param.R1.FastSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R1.SlowSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R1.ManualSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R1.Acceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R1.Deceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R1.PositiveSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R1.NegativeSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R1.Calibrate", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Param.X2.FastSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X2.SlowSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X2.ManualSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X2.Acceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X2.Deceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X2.PositiveSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X2.NegativeSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X2.Calibrate", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Param.Y2.FastSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y2.SlowSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y2.ManualSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y2.Acceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y2.Deceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y2.PositiveSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y2.NegativeSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y2.Calibrate", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Param.Z2.FastSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z2.SlowSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z2.ManualSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z2.Acceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z2.Deceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z2.PositiveSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z2.NegativeSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z2.Calibrate", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Param.R2.FastSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R2.SlowSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R2.ManualSpeed", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R2.Acceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R2.Deceleration", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R2.PositiveSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R2.NegativeSoftLimit", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R2.Calibrate", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Param.X1.StandbyPosition", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y1.StandbyPosition", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z1.StandbyPosition", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R1.StandbyPosition", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.X2.StandbyPosition", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Y2.StandbyPosition", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.Z2.StandbyPosition", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Param.R2.StandbyPosition", DeviceAccess.ReadWrite, typeof(double)),
            // ManualControl (48 点)
            new DevicePointDefinition("Manual.X1.Forward", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.X1.Reverse", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.Y1.Forward", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.Y1.Reverse", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.Z1.Forward", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.Z1.Reverse", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.R1.Forward", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.R1.Reverse", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.X2.Forward", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.X2.Reverse", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.Y2.Forward", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.Y2.Reverse", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.Z2.Forward", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.Z2.Reverse", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.R2.Forward", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.R2.Reverse", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.A.Vacuum1", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.A.BreakVacuum1", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.A.Vacuum2", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.A.BreakVacuum2", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.A.Vacuum3", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.A.BreakVacuum3", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.B.Vacuum1", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.B.BreakVacuum1", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.B.Vacuum2", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.B.BreakVacuum2", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.B.Vacuum3", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.B.BreakVacuum3", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.A.FlowReset", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.A.AxisEnable", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.A.StopHmi", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.B.FlowReset", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.B.AxisEnable", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.B.StopHmi", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.A.JogDistance", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Manual.A.JogMode", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.B.JogDistance", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Manual.B.JogMode", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.A.TargetCoordX", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Manual.A.TargetCoordY", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Manual.A.TargetCoordZ", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Manual.A.TargetCoordR", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Manual.A.TriggerPositioning", DeviceAccess.ReadWrite, typeof(bool)),
            new DevicePointDefinition("Manual.B.TargetCoordX", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Manual.B.TargetCoordY", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Manual.B.TargetCoordZ", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Manual.B.TargetCoordR", DeviceAccess.ReadWrite, typeof(double)),
            new DevicePointDefinition("Manual.B.TriggerPositioning", DeviceAccess.ReadWrite, typeof(bool)),
        ],
        []);
}
