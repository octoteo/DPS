namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 输送线 Profile（文档 #5）。
/// </summary>
public static class ConveyorProfile
{
    public const string ProfileId = "Conveyor.V1";

    /// <summary>状态点。</summary>
    public static class Status
    {
        public static readonly DevicePoint<bool> Running =
            new(new DevicePointKey(ProfileId, "Status.Running"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> Fault =
            new(new DevicePointKey(ProfileId, "Status.Fault"), DeviceAccess.ReadObserve);
    }

    /// <summary>当前速度（米/秒）。</summary>
    public static readonly DevicePoint<double> Speed =
        new(new DevicePointKey(ProfileId, "Speed"), DeviceAccess.ReadObserve);

    /// <summary>命令操作。</summary>
    public static class Command
    {
        public static readonly DeviceOperation<Unit, Unit> Start = new(ProfileId, "Command.Start");

        public static readonly DeviceOperation<Unit, Unit> Stop = new(ProfileId, "Command.Stop");

        public static readonly DeviceOperation<Unit, Unit> Reset = new(ProfileId, "Command.Reset");
    }

    /// <summary>Profile 描述符（非泛型，供 Binding 编译校验与枚举）。</summary>
    public static DeviceProfileDescriptor Descriptor { get; } = new(
        ProfileId,
        "V1",
        [
            new DevicePointDefinition("Status.Running", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Status.Fault", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Speed", DeviceAccess.ReadObserve, typeof(double)),
        ],
        [
            new DeviceOperationDefinition("Command.Start", typeof(Unit), typeof(Unit)),
            new DeviceOperationDefinition("Command.Stop", typeof(Unit), typeof(Unit)),
            new DeviceOperationDefinition("Command.Reset", typeof(Unit), typeof(Unit)),
        ]);
}
