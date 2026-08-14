using System.Text.Json;
using Domec.DPS.Contracts.Materials;

namespace Domec.DPS.Contract.Tests;

public sealed class MaterialContractTests
{
    [Fact]
    public void MaterialContractKeepsBarcodeSeparateFromCodeAndUsesVersionedGeometry()
    {
        var response = new MaterialResponse(Guid.NewGuid(), 7, "PKG-01", "Carton",
            MaterialKind.Packaging, MaterialStatus.Active, new MaterialDimensionsResponse(100, 200, 300),
            "box", "BARCODE-OTHER", null, null, false,
            new MaterialPalletizingEligibilityResponse(
                false, "MaterialPalletizingNotEnabled", "Not enabled", null, null, null),
            "TODO_SITE_CONFIRMATION",
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var json = JsonSerializer.Serialize(response, ContractJson.Options);
        Assert.Contains("\"version\":7", json, StringComparison.Ordinal);
        Assert.Contains("\"barcode\":\"BARCODE-OTHER\"", json, StringComparison.Ordinal);
        Assert.Contains("\"code\":\"PKG-01\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("nominalPackedUnitWeight", json, StringComparison.OrdinalIgnoreCase);
    }
}
