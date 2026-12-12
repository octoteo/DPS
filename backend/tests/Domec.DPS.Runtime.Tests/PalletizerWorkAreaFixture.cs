using Domec.DPS.Runtime.Commands;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Tests;

internal static class PalletizerWorkAreaFixture
{
    internal static PalletizerWorkAreaOptions Area(decimal maxZ = 10_000m) => new()
    {
        SafeLiftMm = 250m,
        MinXmm = -10_000m, MaxXmm = 10_000m,
        MinYmm = -10_000m, MaxYmm = 10_000m,
        MinZmm = 0m, MaxZmm = maxZ,
        MinRdeg = -180m, MaxRdeg = 180m,
    };

    internal static IOptions<InspectionRuntimeOptions> OptionsForBothAreas() =>
        Options.Create(new InspectionRuntimeOptions
        {
            UpperPalletizerWorkArea = Area(),
            LowerPalletizerWorkArea = Area(),
        });
}
