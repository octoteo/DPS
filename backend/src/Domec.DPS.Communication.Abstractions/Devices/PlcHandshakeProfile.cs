namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// S1/S2 检测与分流 PLC 握手逻辑点契约（R5/R6）。定义 DPS 侧语义与写序约定；
/// 采用布尔边沿请求/应答 + 条码标识，彻底移除 Seq 序号依赖。
/// </summary>
public static class PlcHandshakeProfile
{
    public const string ProfileId = "PlcHandshake.V1";

    /// <summary>PLC → DPS 观察点。</summary>
    public static class Inspection
    {
        public static readonly DevicePoint<bool> QrRequest =
            new(new DevicePointKey(ProfileId, "Inspection.QrRequest"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> ScaleRequest =
            new(new DevicePointKey(ProfileId, "Inspection.ScaleRequest"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<string> ScaleBarcode =
            new(new DevicePointKey(ProfileId, "Inspection.ScaleBarcode"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> Done =
            new(new DevicePointKey(ProfileId, "Inspection.Done"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<string> DoneDecision =
            new(new DevicePointKey(ProfileId, "Inspection.DoneDecision"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> RoutingRequest =
            new(new DevicePointKey(ProfileId, "Inspection.RoutingRequest"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<string> RoutingBarcode =
            new(new DevicePointKey(ProfileId, "Inspection.RoutingBarcode"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> RoutingDone =
            new(new DevicePointKey(ProfileId, "Inspection.RoutingDone"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<string> RoutingDoneRoute =
            new(new DevicePointKey(ProfileId, "Inspection.RoutingDoneRoute"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> PickRequest =
            new(new DevicePointKey(ProfileId, "Inspection.PickRequest"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<string> PickBarcode =
            new(new DevicePointKey(ProfileId, "Inspection.PickBarcode"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<string> PickArea =
            new(new DevicePointKey(ProfileId, "Inspection.PickArea"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> PickAccepted =
            new(new DevicePointKey(ProfileId, "Inspection.PickAccepted"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> PickDone =
            new(new DevicePointKey(ProfileId, "Inspection.PickDone"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<string> PickDoneResult =
            new(new DevicePointKey(ProfileId, "Inspection.PickDoneResult"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> PlaceAccepted =
            new(new DevicePointKey(ProfileId, "Inspection.PlaceAccepted"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<bool> PlaceDone =
            new(new DevicePointKey(ProfileId, "Inspection.PlaceDone"), DeviceAccess.ReadObserve);

        public static readonly DevicePoint<string> PlaceDoneResult =
            new(new DevicePointKey(ProfileId, "Inspection.PlaceDoneResult"), DeviceAccess.ReadObserve);
    }

    /// <summary>DPS → PLC 回写点。</summary>
    public static class Response
    {
        public static readonly DevicePoint<string> QrBarcode =
            new(new DevicePointKey(ProfileId, "Response.QrBarcode"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> QrRejectReason =
            new(new DevicePointKey(ProfileId, "Response.QrRejectReason"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<bool> QrDone =
            new(new DevicePointKey(ProfileId, "Response.QrDone"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<bool> QrFailed =
            new(new DevicePointKey(ProfileId, "Response.QrFailed"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> WeightDecision =
            new(new DevicePointKey(ProfileId, "Response.WeightDecision"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> WeightReason =
            new(new DevicePointKey(ProfileId, "Response.WeightReason"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<bool> WeightDone =
            new(new DevicePointKey(ProfileId, "Response.WeightDone"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> RoutingRoute =
            new(new DevicePointKey(ProfileId, "Response.RoutingRoute"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> RoutingBarcode =
            new(new DevicePointKey(ProfileId, "Response.RoutingBarcode"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> RoutingRejectReason =
            new(new DevicePointKey(ProfileId, "Response.RoutingRejectReason"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<bool> RoutingDone =
            new(new DevicePointKey(ProfileId, "Response.RoutingDone"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> PickTaskBarcode =
            new(new DevicePointKey(ProfileId, "Response.PickTaskBarcode"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> PickTaskArea =
            new(new DevicePointKey(ProfileId, "Response.PickTaskArea"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<bool> PickTaskReady =
            new(new DevicePointKey(ProfileId, "Response.PickTaskReady"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> PlaceTaskStationId =
            new(new DevicePointKey(ProfileId, "Response.PlaceTaskStationId"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> PlaceTaskPlacement =
            new(new DevicePointKey(ProfileId, "Response.PlaceTaskPlacement"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> PlaceTaskRoute =
            new(new DevicePointKey(ProfileId, "Response.PlaceTaskRoute"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<bool> PlaceTaskReady =
            new(new DevicePointKey(ProfileId, "Response.PlaceTaskReady"), DeviceAccess.WriteOnly);
    }

    /// <summary>回写操作（绑定层映射为写序列；先数据点、后完成/就绪布尔标志）。</summary>
    public static class Operation
    {
        public static readonly DeviceOperation<Unit, Unit> WriteQrResult =
            new(ProfileId, "Operation.WriteQrResult");

        public static readonly DeviceOperation<Unit, Unit> WriteWeightResult =
            new(ProfileId, "Operation.WriteWeightResult");

        public static readonly DeviceOperation<Unit, Unit> WriteRoutingResult =
            new(ProfileId, "Operation.WriteRoutingResult");

        public static readonly DeviceOperation<Unit, Unit> WritePickTask =
            new(ProfileId, "Operation.WritePickTask");

        public static readonly DeviceOperation<Unit, Unit> WritePlaceTask =
            new(ProfileId, "Operation.WritePlaceTask");
    }

    public static DeviceProfileDescriptor Descriptor { get; } = new(
        ProfileId,
        "V1",
        [
            new DevicePointDefinition("Inspection.QrRequest", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Inspection.ScaleRequest", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Inspection.ScaleBarcode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Inspection.Done", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Inspection.DoneDecision", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Inspection.RoutingRequest", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Inspection.RoutingBarcode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Inspection.RoutingDone", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Inspection.RoutingDoneRoute", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Inspection.PickRequest", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Inspection.PickBarcode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Inspection.PickArea", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Inspection.PickAccepted", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Inspection.PickDone", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Inspection.PickDoneResult", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Inspection.PlaceAccepted", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Inspection.PlaceDone", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Inspection.PlaceDoneResult", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Response.QrBarcode", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.QrRejectReason", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.QrDone", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Response.QrFailed", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Response.WeightDecision", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.WeightReason", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.WeightDone", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Response.RoutingRoute", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.RoutingBarcode", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.RoutingRejectReason", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.RoutingDone", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Response.PickTaskBarcode", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.PickTaskArea", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.PickTaskReady", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Response.PlaceTaskStationId", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.PlaceTaskPlacement", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.PlaceTaskRoute", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.PlaceTaskReady", DeviceAccess.WriteOnly, typeof(bool)),
        ],
        [
            new DeviceOperationDefinition("Operation.WriteQrResult", typeof(Unit), typeof(Unit)),
            new DeviceOperationDefinition("Operation.WriteWeightResult", typeof(Unit), typeof(Unit)),
            new DeviceOperationDefinition("Operation.WriteRoutingResult", typeof(Unit), typeof(Unit)),
            new DeviceOperationDefinition("Operation.WritePickTask", typeof(Unit), typeof(Unit)),
            new DeviceOperationDefinition("Operation.WritePlaceTask", typeof(Unit), typeof(Unit)),
        ]);
}