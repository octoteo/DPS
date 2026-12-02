using System.Text.Json;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Materials;

namespace Domec.DPS.Contract.Tests;

public sealed class BomContractTests
{
    [Fact]
    public void BomPermissionsFollowAtomicNamingAndExistInAllCatalog()
    {
        Assert.Equal("Bom.Read", Permissions.BomRead);
        Assert.Equal("Bom.Edit", Permissions.BomEdit);
        Assert.Contains(Permissions.BomRead, Permissions.All);
        Assert.Contains(Permissions.BomEdit, Permissions.All);
    }

    [Fact]
    public void BomImportConflictStrategySerializesAsStringEnum()
    {
        var payload = new BomBatchImportPayload(
            [new BomImportItemPayload("PKG-540", "FG-001", 10, 12.5m, 11.3m, true, null)],
            BomImportConflictStrategy.Reassign);
        var json = JsonSerializer.Serialize(payload);
        Assert.Contains("\"Reassign\"", json, StringComparison.Ordinal);
    }
}
