namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 龙门码垛机械手 Profile（文档 #5.1）。
/// 请求/响应/执行序号握手 + 位置 + 复位命令。
/// </summary>
public static class GantryRobotProfile
{
    public const string ProfileId = "GantryRobot.V1";

    /// <summary>状态点。</summary>
    public static class Status
    {
        public static readonly DevicePoint<bool> Ready =
            new(new DevicePointKey(ProfileId, "Status.Ready"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> Running =
            new(new DevicePointKey(ProfileId, "Status.Running"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> Fault =
            new(new DevicePointKey(ProfileId, "Status.Fault"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> AutoMode =
            new(new DevicePointKey(ProfileId, "Status.AutoMode"), DeviceAccess.ReadObserve);
    }

    /// <summary>DPS 下发给机械手的请求序号。</summary>
    public static class Request
    {
        public static readonly DevicePoint<uint> Seq =
            new(new DevicePointKey(ProfileId, "Request.Seq"), DeviceAccess.ReadWrite);
    }

    /// <summary>机械手对请求序号的应答。</summary>
    public static class Response
    {
        public static readonly DevicePoint<uint> AcceptedSeq =
            new(new DevicePointKey(ProfileId, "Response.AcceptedSeq"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<uint> RejectedSeq =
            new(new DevicePointKey(ProfileId, "Response.RejectedSeq"), DeviceAccess.ReadObserve);
    }

    /// <summary>执行完成序号。</summary>
    public static class Execution
    {
        public static readonly DevicePoint<uint> DoneSeq =
            new(new DevicePointKey(ProfileId, "Execution.DoneSeq"), DeviceAccess.ReadObserve);
    }

    /// <summary>笛卡尔位置（毫米/度）。</summary>
    public static class Position
    {
        public static readonly DevicePoint<double> X =
            new(new DevicePointKey(ProfileId, "Position.X"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> Y =
            new(new DevicePointKey(ProfileId, "Position.Y"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> Z =
            new(new DevicePointKey(ProfileId, "Position.Z"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<double> R =
            new(new DevicePointKey(ProfileId, "Position.R"), DeviceAccess.ReadObserve);
    }

    /// <summary>命令操作。</summary>
    public static class Command
    {
        public static readonly DeviceOperation<Unit, Unit> Reset = new(ProfileId, "Command.Reset");
    }

    /// <summary>Profile 描述符（非泛型，供 Binding 编译校验与枚举）。</summary>
    public static DeviceProfileDescriptor Descriptor { get; } = new(
        ProfileId,
        "V1",
        [
            new DevicePointDefinition("Status.Ready", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Status.Running", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Status.Fault", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Status.AutoMode", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Request.Seq", DeviceAccess.ReadWrite, typeof(uint)),
            new DevicePointDefinition("Response.AcceptedSeq", DeviceAccess.ReadObserve, typeof(uint)),
            new DevicePointDefinition("Response.RejectedSeq", DeviceAccess.ReadObserve, typeof(uint)),
            new DevicePointDefinition("Execution.DoneSeq", DeviceAccess.ReadObserve, typeof(uint)),
            new DevicePointDefinition("Position.X", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Position.Y", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Position.Z", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Position.R", DeviceAccess.ReadObserve, typeof(double)),
        ],
        [
            new DeviceOperationDefinition("Command.Reset", typeof(Unit), typeof(Unit)),
        ]);
}
