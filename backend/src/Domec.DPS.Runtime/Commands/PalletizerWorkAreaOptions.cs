using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Runtime.Commands;

/// <summary>现场签署的机械手坐标范围与垂直接近抬升量。缺少任一项时禁止自动动作。</summary>
public sealed class PalletizerWorkAreaOptions
{
    public decimal? SafeLiftMm { get; init; }
    public decimal? MinXmm { get; init; }
    public decimal? MaxXmm { get; init; }
    public decimal? MinYmm { get; init; }
    public decimal? MaxYmm { get; init; }
    public decimal? MinZmm { get; init; }
    public decimal? MaxZmm { get; init; }
    public decimal? MinRdeg { get; init; }
    public decimal? MaxRdeg { get; init; }

    internal decimal RequireSafeLift(PalletRoute area)
    {
        if (SafeLiftMm is not >= PalletKinematics.MinSafeDeltaZ ||
            !Ordered(MinXmm, MaxXmm) || !Ordered(MinYmm, MaxYmm) ||
            !Ordered(MinZmm, MaxZmm) || !Ordered(MinRdeg, MaxRdeg))
        {
            var areaName = area == PalletRoute.Upper ? "A" : "B";
            throw new DomainRuleException(
                "PalletizerWorkAreaUnconfigured",
                $"未配置有效的{areaName}区机械手作业范围或安全抬升量，已停止派发。请核对并录入该区已签署的现场标定参数。");
        }

        return SafeLiftMm.Value;
    }

    internal bool Contains(SpatialPoint4D point) =>
        point.X >= MinXmm && point.X <= MaxXmm &&
        point.Y >= MinYmm && point.Y <= MaxYmm &&
        point.Z >= MinZmm && point.Z <= MaxZmm &&
        point.R >= MinRdeg && point.R <= MaxRdeg;

    internal KinematicsResult CalculatePlacement(
        PalletRoute area,
        StationOrigin origin,
        PalletPositionSnapshot position,
        decimal boxHeightMm,
        string barcode,
        string stationId)
    {
        var placement = PalletKinematics.CalculatePlacement(origin, position, boxHeightMm, RequireSafeLift(area));
        if (placement.TargetCoord.Z < origin.Z0 || !Contains(placement.TargetCoord) || !Contains(placement.PrePlaceCoord))
        {
            throw new DomainRuleException(
                "PlaceCoordinateOutOfRange",
                $"纸箱「{barcode}」在工位「{stationId}」的预放位或目标位超出本区作业范围，已停止派发。请核对工位标定、配方层高与安全抬升量。");
        }

        return placement;
    }

    private static bool Ordered(decimal? min, decimal? max) => min.HasValue && max.HasValue && min < max;
}
