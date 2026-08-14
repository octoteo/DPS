using System.Text.Json;
using Domec.DPS.Contracts.Capabilities;

namespace Domec.DPS.Contract.Tests;

public sealed class CapabilityContractTests
{
    [Fact]
    public void CapabilityContractKeepsScopePolicyLifecycleAndImpactExplicit()
    {
        var response = new CapabilityOverviewResponse(null, null, [],
            new CapabilityImpactResponse(3, 0, false, ["RECIPE_CAPABILITY_REVALIDATION_NOT_IMPLEMENTED"]));
        var json = JsonSerializer.Serialize(response, ContractJson.Options);
        Assert.Contains("\"recipeEligibilityIntegrationAvailable\":false", json, StringComparison.Ordinal);
        Assert.Contains("RECIPE_CAPABILITY_REVALIDATION_NOT_IMPLEMENTED", json, StringComparison.Ordinal);
    }
}
