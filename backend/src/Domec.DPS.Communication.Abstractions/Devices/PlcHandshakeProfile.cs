namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// S1 检测 PLC 握手逻辑点契约（R5）。定义 DPS 侧语义与写序约定；
/// 真实 OPC UA NodeId / 位宽 / 回绕绑定属 SITE-003，未冻结前不得激活生产 Binding。
///
/// 写序约定（ICD 草案）：回写先写数据点、最后写结果 Seq 点——Seq 是该组数据的提交标记。
/// </summary>
public static class PlcHandshakeProfile
{
    public const string ProfileId = "PlcHandshake.V1";

    /// <summary>PLC → DPS 观察点。</summary>
    public static class Inspection
    {
        /// <summary>二维码工位到位请求序号（INS-001）。</summary>
        public static readonly DevicePoint<long> QrReqSeq =
            new(new DevicePointKey(ProfileId, "Inspection.QrReqSeq"), DeviceAccess.ReadObserve);

        /// <summary>称重工位到位请求序号（INS-004）。</summary>
        public static readonly DevicePoint<long> ScaleReqSeq =
            new(new DevicePointKey(ProfileId, "Inspection.ScaleReqSeq"), DeviceAccess.ReadObserve);

        /// <summary>PLC 在称重工位提供的当前 Barcode。</summary>
        public static readonly DevicePoint<string> ScaleBarcode =
            new(new DevicePointKey(ProfileId, "Inspection.ScaleBarcode"), DeviceAccess.ReadObserve);

        /// <summary>物理继续/NG 完成证据序号（INS-007）。</summary>
        public static readonly DevicePoint<long> DoneSeq =
            new(new DevicePointKey(ProfileId, "Inspection.DoneSeq"), DeviceAccess.ReadObserve);

        /// <summary>物理继续/NG 完成证据判定（Continue/Ng）。</summary>
        public static readonly DevicePoint<string> DoneDecision =
            new(new DevicePointKey(ProfileId, "Inspection.DoneDecision"), DeviceAccess.ReadObserve);
    }

    /// <summary>DPS → PLC 回写点。</summary>
    public static class Response
    {
        public static readonly DevicePoint<string> QrBarcode =
            new(new DevicePointKey(ProfileId, "Response.QrBarcode"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> QrRejectReason =
            new(new DevicePointKey(ProfileId, "Response.QrRejectReason"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<long> QrResultSeq =
            new(new DevicePointKey(ProfileId, "Response.QrResultSeq"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> WeightDecision =
            new(new DevicePointKey(ProfileId, "Response.WeightDecision"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<string> WeightReason =
            new(new DevicePointKey(ProfileId, "Response.WeightReason"), DeviceAccess.WriteOnly);

        public static readonly DevicePoint<long> WeightResultSeq =
            new(new DevicePointKey(ProfileId, "Response.WeightResultSeq"), DeviceAccess.WriteOnly);
    }

    /// <summary>回写操作（绑定层映射为写序列；先数据点、后 Seq 点）。</summary>
    public static class Operation
    {
        public static readonly DeviceOperation<Unit, Unit> WriteQrResult =
            new(ProfileId, "Operation.WriteQrResult");

        public static readonly DeviceOperation<Unit, Unit> WriteWeightResult =
            new(ProfileId, "Operation.WriteWeightResult");
    }

    public static DeviceProfileDescriptor Descriptor { get; } = new(
        ProfileId,
        "V1",
        [
            new DevicePointDefinition("Inspection.QrReqSeq", DeviceAccess.ReadObserve, typeof(long)),
            new DevicePointDefinition("Inspection.ScaleReqSeq", DeviceAccess.ReadObserve, typeof(long)),
            new DevicePointDefinition("Inspection.ScaleBarcode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Inspection.DoneSeq", DeviceAccess.ReadObserve, typeof(long)),
            new DevicePointDefinition("Inspection.DoneDecision", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Response.QrBarcode", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.QrRejectReason", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.QrResultSeq", DeviceAccess.WriteOnly, typeof(long)),
            new DevicePointDefinition("Response.WeightDecision", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.WeightReason", DeviceAccess.WriteOnly, typeof(string)),
            new DevicePointDefinition("Response.WeightResultSeq", DeviceAccess.WriteOnly, typeof(long)),
        ],
        [
            new DeviceOperationDefinition("Operation.WriteQrResult", typeof(Unit), typeof(Unit)),
            new DeviceOperationDefinition("Operation.WriteWeightResult", typeof(Unit), typeof(Unit)),
        ]);
}
