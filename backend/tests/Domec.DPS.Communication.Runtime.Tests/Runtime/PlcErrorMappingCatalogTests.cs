using Domec.DPS.Communication.Runtime.Integration;

namespace Domec.DPS.Communication.Runtime.Tests.Runtime;

public sealed class PlcErrorMappingCatalogTests
{
    [Fact]
    public void KnownCodeMapsToStableErrorAndPreservesRawValue()
    {
        var catalog = new PlcErrorMappingCatalog(
            "PLC-ICD-2.1",
            [new PlcErrorMapping(17, "ROBOT_BUSY", PlcErrorStage.Accepted, retryable: true)]);

        var result = catalog.Resolve(17, PlcErrorStage.Accepted);

        Assert.True(result.IsKnown);
        Assert.Equal(17, result.RawCode);
        Assert.Equal("ROBOT_BUSY", result.StableErrorCode);
        Assert.True(result.Retryable);
    }

    [Fact]
    public void UnknownCodeFailsClosedWithoutDiscardingTheRawValue()
    {
        var catalog = PlcErrorMappingCatalog.Unconfigured;

        var result = catalog.Resolve(65535, PlcErrorStage.Execution);

        Assert.False(result.IsKnown);
        Assert.Equal(65535, result.RawCode);
        Assert.Equal("PLC_ERROR_CODE_UNKNOWN", result.StableErrorCode);
        Assert.False(result.Retryable);
        Assert.True(result.BlocksProduction);
    }
}

