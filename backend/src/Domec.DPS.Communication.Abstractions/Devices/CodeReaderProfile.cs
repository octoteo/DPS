namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 读码器 Profile（文档 #5.2）。
/// </summary>
public static class CodeReaderProfile
{
    public const string ProfileId = "CodeReader.V1";

    /// <summary>状态点。</summary>
    public static class Status
    {
        public static readonly DevicePoint<bool> Ready =
            new(new DevicePointKey(ProfileId, "Status.Ready"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> Fault =
            new(new DevicePointKey(ProfileId, "Status.Fault"), DeviceAccess.ReadObserve);
    }

    /// <summary>读码数据点。</summary>
    public static class Data
    {
        public static readonly DevicePoint<string> LastCode =
            new(new DevicePointKey(ProfileId, "Data.LastCode"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<DateTimeOffset> LastReadTime =
            new(new DevicePointKey(ProfileId, "Data.LastReadTime"), DeviceAccess.ReadObserve);
    }

    /// <summary>读码器操作。</summary>
    public static class Operation
    {
        /// <summary>触发读码；请求负载为期望回读的条码（路由触发由 Server 传入 PLC 条码，回读校验身份）。</summary>
        public static readonly DeviceOperation<string, Unit> Trigger = new(ProfileId, "Operation.Trigger");

        public static readonly DeviceOperation<Unit, Unit> Reset = new(ProfileId, "Operation.Reset");

        /// <summary>切换读码任务，请求负载为任务名。</summary>
        public static readonly DeviceOperation<string, Unit> ChangeJob = new(ProfileId, "Operation.ChangeJob");
    }

    /// <summary>Profile 描述符（非泛型，供 Binding 编译校验与枚举）。</summary>
    public static DeviceProfileDescriptor Descriptor { get; } = new(
        ProfileId,
        "V1",
        [
            new DevicePointDefinition("Status.Ready", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Status.Fault", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Data.LastCode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Data.LastReadTime", DeviceAccess.ReadObserve, typeof(DateTimeOffset)),
        ],
        [
            new DeviceOperationDefinition("Operation.Trigger", typeof(string), typeof(Unit)),
            new DeviceOperationDefinition("Operation.Reset", typeof(Unit), typeof(Unit)),
            new DeviceOperationDefinition("Operation.ChangeJob", typeof(string), typeof(Unit)),
        ]);
}
