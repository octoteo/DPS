namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 电子秤 Profile（文档 #5.3）。
/// </summary>
public static class ScaleProfile
{
    public const string ProfileId = "Scale.V1";

    /// <summary>状态点。</summary>
    public static class Status
    {
        public static readonly DevicePoint<bool> Ready =
            new(new DevicePointKey(ProfileId, "Status.Ready"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> Stable =
            new(new DevicePointKey(ProfileId, "Status.Stable"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> Fault =
            new(new DevicePointKey(ProfileId, "Status.Fault"), DeviceAccess.ReadObserve);
    }

    /// <summary>称重数据点。</summary>
    public static class Data
    {
        public static readonly DevicePoint<double> Weight =
            new(new DevicePointKey(ProfileId, "Data.Weight"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<string> Unit =
            new(new DevicePointKey(ProfileId, "Data.Unit"), DeviceAccess.ReadObserve);
    }

    /// <summary>称重操作。</summary>
    public static class Operation
    {
        /// <summary>立即读取当前重量。</summary>
        public static readonly DeviceOperation<Unit, double> Read = new(ProfileId, "Operation.Read");

        /// <summary>读取稳定重量（等待示值稳定）。</summary>
        /// <summary>稳定读数；请求负载为箱条码（NG 注入与现场秤按箱判定用）。</summary>
        public static readonly DeviceOperation<string, double> ReadStable = new(ProfileId, "Operation.ReadStable");

        public static readonly DeviceOperation<Unit, Unit> Zero = new(ProfileId, "Operation.Zero");

        public static readonly DeviceOperation<Unit, Unit> Tare = new(ProfileId, "Operation.Tare");

        public static readonly DeviceOperation<Unit, Unit> ClearTare = new(ProfileId, "Operation.ClearTare");
    }

    /// <summary>Profile 描述符（非泛型，供 Binding 编译校验与枚举）。</summary>
    public static DeviceProfileDescriptor Descriptor { get; } = new(
        ProfileId,
        "V1",
        [
            new DevicePointDefinition("Status.Ready", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Status.Stable", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Status.Fault", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Data.Weight", DeviceAccess.ReadObserve, typeof(double)),
            new DevicePointDefinition("Data.Unit", DeviceAccess.ReadObserve, typeof(string)),
        ],
        [
            new DeviceOperationDefinition("Operation.Read", typeof(Unit), typeof(double)),
            new DeviceOperationDefinition("Operation.ReadStable", typeof(string), typeof(double)),
            new DeviceOperationDefinition("Operation.Zero", typeof(Unit), typeof(Unit)),
            new DeviceOperationDefinition("Operation.Tare", typeof(Unit), typeof(Unit)),
            new DeviceOperationDefinition("Operation.ClearTare", typeof(Unit), typeof(Unit)),
        ]);
}
