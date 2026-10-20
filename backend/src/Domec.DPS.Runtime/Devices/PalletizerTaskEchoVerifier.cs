namespace Domec.DPS.Runtime.Devices;

/// <summary>
/// 19 项镜像参数回显点位传输结构。
/// 包含下发给 PLC 专机的全部运动学坐标与业务工艺元数据。
/// </summary>
public sealed record EchoParameters(
    int CommandId,
    string BoxCode,
    string? PalletCode,
    decimal PickCoordX,
    decimal PickCoordY,
    decimal PickCoordZ,
    decimal PickCoordR,
    decimal PrePlaceCoordX,
    decimal PrePlaceCoordY,
    decimal PrePlaceCoordZ,
    decimal PrePlaceCoordR,
    decimal TargetCoordX,
    decimal TargetCoordY,
    decimal TargetCoordZ,
    decimal TargetCoordR,
    int TargetLayer,
    int TargetBox,
    int TotalLayers,
    int TotalBoxes,
    int SuctionCups);

/// <summary>
/// Echo 防呆校验结果。
/// </summary>
public sealed record EchoVerificationResult(bool IsSuccess, string? ErrorReason)
{
    public static EchoVerificationResult Success() => new(true, null);
    public static EchoVerificationResult Failure(string reason) => new(false, reason);
}

/// <summary>
/// 码垛机械手专用任务 19 项镜像参数回显防呆校验引擎。
/// 逐项严格比对上位机下发参数与 PLC 镜像回写参数，防止工业总线传输畸变与软限位漂移。
/// 浮点空间坐标比对容差预设为 0.05mm，对 0.1mm 极微小偏差严格拦截报警。
/// </summary>
public static class PalletizerTaskEchoVerifier
{
    /// <summary>默认空间坐标回显允许的最大微小物理公差 (0.05mm)。</summary>
    public const decimal DefaultCoordinateToleranceMm = 0.05m;

    /// <summary>
    /// 执行上位机下发报文与 PLC 镜像回显报文的严格防呆校验。
    /// </summary>
    public static EchoVerificationResult Verify(
        EchoParameters sent,
        EchoParameters echoed,
        decimal toleranceMm = DefaultCoordinateToleranceMm)
    {
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(echoed);

        if (sent.CommandId != echoed.CommandId)
        {
            return EchoVerificationResult.Failure(
                $"命令号不匹配 (CommandId mismatch): 下发 {sent.CommandId}, 回读 {echoed.CommandId}");
        }

        if (!string.Equals(sent.BoxCode?.Trim(), echoed.BoxCode?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return EchoVerificationResult.Failure(
                $"箱号不匹配 (BoxCode mismatch): 下发 '{sent.BoxCode}', 回读 '{echoed.BoxCode}'");
        }

        if (sent.SuctionCups != echoed.SuctionCups)
        {
            return EchoVerificationResult.Failure(
                $"吸盘数量不匹配 (SuctionCups mismatch): 下发 {sent.SuctionCups}, 回读 {echoed.SuctionCups}");
        }

        if (sent.CommandId == 5) // Cmd 5: 取料
        {
            if (Math.Abs(sent.PickCoordX - echoed.PickCoordX) > toleranceMm)
                return EchoVerificationResult.Failure($"取料X坐标偏差超过容差 (diff={Math.Abs(sent.PickCoordX - echoed.PickCoordX):F4}mm > {toleranceMm}mm)");
            if (Math.Abs(sent.PickCoordY - echoed.PickCoordY) > toleranceMm)
                return EchoVerificationResult.Failure($"取料Y坐标偏差超过容差 (diff={Math.Abs(sent.PickCoordY - echoed.PickCoordY):F4}mm > {toleranceMm}mm)");
            if (Math.Abs(sent.PickCoordZ - echoed.PickCoordZ) > toleranceMm)
                return EchoVerificationResult.Failure($"取料Z坐标偏差超过容差 (diff={Math.Abs(sent.PickCoordZ - echoed.PickCoordZ):F4}mm > {toleranceMm}mm)");
            if (Math.Abs(sent.PickCoordR - echoed.PickCoordR) > toleranceMm)
                return EchoVerificationResult.Failure($"取料R轴角度偏差超过容差 (diff={Math.Abs(sent.PickCoordR - echoed.PickCoordR):F4}° > {toleranceMm}°)");

            return EchoVerificationResult.Success();
        }

        if (sent.CommandId == 15) // Cmd 15: 放料
        {
            if (!string.Equals(sent.PalletCode?.Trim(), echoed.PalletCode?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return EchoVerificationResult.Failure(
                    $"垛编号不匹配 (PalletCode mismatch): 下发 '{sent.PalletCode}', 回读 '{echoed.PalletCode}'");
            }

            if (Math.Abs(sent.PrePlaceCoordX - echoed.PrePlaceCoordX) > toleranceMm)
                return EchoVerificationResult.Failure($"预放X坐标偏差超过容差 (diff={Math.Abs(sent.PrePlaceCoordX - echoed.PrePlaceCoordX):F4}mm > {toleranceMm}mm)");
            if (Math.Abs(sent.PrePlaceCoordY - echoed.PrePlaceCoordY) > toleranceMm)
                return EchoVerificationResult.Failure($"预放Y坐标偏差超过容差 (diff={Math.Abs(sent.PrePlaceCoordY - echoed.PrePlaceCoordY):F4}mm > {toleranceMm}mm)");
            if (Math.Abs(sent.PrePlaceCoordZ - echoed.PrePlaceCoordZ) > toleranceMm)
                return EchoVerificationResult.Failure($"预放Z坐标偏差超过容差 (diff={Math.Abs(sent.PrePlaceCoordZ - echoed.PrePlaceCoordZ):F4}mm > {toleranceMm}mm)");
            if (Math.Abs(sent.PrePlaceCoordR - echoed.PrePlaceCoordR) > toleranceMm)
                return EchoVerificationResult.Failure($"预放R轴角度偏差超过容差 (diff={Math.Abs(sent.PrePlaceCoordR - echoed.PrePlaceCoordR):F4}° > {toleranceMm}°)");

            if (Math.Abs(sent.TargetCoordX - echoed.TargetCoordX) > toleranceMm)
                return EchoVerificationResult.Failure($"目标X坐标偏差超过容差 (diff={Math.Abs(sent.TargetCoordX - echoed.TargetCoordX):F4}mm > {toleranceMm}mm)");
            if (Math.Abs(sent.TargetCoordY - echoed.TargetCoordY) > toleranceMm)
                return EchoVerificationResult.Failure($"目标Y坐标偏差超过容差 (diff={Math.Abs(sent.TargetCoordY - echoed.TargetCoordY):F4}mm > {toleranceMm}mm)");
            if (Math.Abs(sent.TargetCoordZ - echoed.TargetCoordZ) > toleranceMm)
                return EchoVerificationResult.Failure($"目标Z坐标偏差超过容差 (diff={Math.Abs(sent.TargetCoordZ - echoed.TargetCoordZ):F4}mm > {toleranceMm}mm)");
            if (Math.Abs(sent.TargetCoordR - echoed.TargetCoordR) > toleranceMm)
                return EchoVerificationResult.Failure($"目标R轴角度偏差超过容差 (diff={Math.Abs(sent.TargetCoordR - echoed.TargetCoordR):F4}° > {toleranceMm}°)");

            if (sent.TargetLayer != echoed.TargetLayer)
                return EchoVerificationResult.Failure($"目标层数不匹配: 下发 {sent.TargetLayer}, 回读 {echoed.TargetLayer}");
            if (sent.TargetBox != echoed.TargetBox)
                return EchoVerificationResult.Failure($"目标箱数不匹配: 下发 {sent.TargetBox}, 回读 {echoed.TargetBox}");
            if (sent.TotalLayers != echoed.TotalLayers)
                return EchoVerificationResult.Failure($"目标总层数不匹配: 下发 {sent.TotalLayers}, 回读 {echoed.TotalLayers}");
            if (sent.TotalBoxes != echoed.TotalBoxes)
                return EchoVerificationResult.Failure($"目标总箱数不匹配: 下发 {sent.TotalBoxes}, 回读 {echoed.TotalBoxes}");

            return EchoVerificationResult.Success();
        }

        return EchoVerificationResult.Failure($"不支持的专机指令号 ({sent.CommandId})");
    }

    /// <summary>
    /// 全量 19 项参数通用严格比对（包含双精度浮点重载）。
    /// </summary>
    public static EchoVerificationResult VerifyAll19Parameters(
        int commandId,
        string boxCode,
        string? palletCode,
        double pickX, double pickY, double pickZ, double pickR,
        double prePlaceX, double prePlaceY, double prePlaceZ, double prePlaceR,
        double targetX, double targetY, double targetZ, double targetR,
        int targetLayer, int targetBox, int totalLayers, int totalBoxes,
        int suctionCups,
        EchoParameters echoed,
        decimal toleranceMm = DefaultCoordinateToleranceMm)
    {
        var sent = new EchoParameters(
            commandId,
            boxCode,
            palletCode,
            (decimal)pickX, (decimal)pickY, (decimal)pickZ, (decimal)pickR,
            (decimal)prePlaceX, (decimal)prePlaceY, (decimal)prePlaceZ, (decimal)prePlaceR,
            (decimal)targetX, (decimal)targetY, (decimal)targetZ, (decimal)targetR,
            targetLayer, targetBox, totalLayers, totalBoxes,
            suctionCups);

        return Verify(sent, echoed, toleranceMm);
    }
}
