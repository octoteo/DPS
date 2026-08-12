using System.Text.Json;
using Domec.DPS.Contracts.Observability;
using Domec.DPS.Contracts.Runtime;

namespace Domec.DPS.Contract.Tests;

public sealed class ObservabilityContractTests
{
    [Fact]
    public void ObservabilityContractContainsDiagnosticsWithoutTransportOrSecretFields()
    {
        var response = new ObservabilityResponse(
            "epoch-1",
            4,
            3,
            DateTimeOffset.Parse("2026-08-12T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            OperatingMode.Automatic,
            RuntimeState.Ready,
            true,
            false,
            ["TODO_SITE_CONFIRMATION"],
            new ObservabilityDatabaseResponse("0004", true, null),
            new ObservabilityDatabaseResponse("20260811021020_PersistedSessions", true, null),
            new RealtimeDeliveryResponse(true, null, null, 0, 0, false, null),
            new ProcessResourceResponse(
                DateTimeOffset.Parse("2026-08-12T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
                TimeSpan.FromMinutes(5),
                1024,
                512,
                8));

        var json = JsonSerializer.Serialize(response, ContractJson.Options);

        Assert.Contains("realtimeDelivery", json, StringComparison.Ordinal);
        Assert.Contains("managedHeapBytes", json, StringComparison.Ordinal);
        Assert.DoesNotContain("connectionString", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("databasePath", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("nodeId", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("payload", json, StringComparison.OrdinalIgnoreCase);
    }
}
