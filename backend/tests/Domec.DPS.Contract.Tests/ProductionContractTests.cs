using Domec.DPS.Contracts.Production;

namespace Domec.DPS.Contract.Tests;

public sealed class ProductionContractTests
{
    [Fact]
    public void Batch_and_pallet_projection_contracts_expose_versioned_frozen_identifiers()
    {
        Assert.Equal(
            ["Planned", "Active", "Completed", "Cancelled"],
            Enum.GetNames<BatchStatus>());
        Assert.Equal(
            ["Empty", "Active", "Full", "Clearing", "Reconciling", "Blocked"],
            Enum.GetNames<PalletStationState>());
        Assert.Contains("StateVersion", typeof(PalletStationResponse).GetProperties().Select(item => item.Name));
        Assert.Contains("RecipeVersionId", typeof(PalletCycleResponse).GetProperties().Select(item => item.Name));
        Assert.Contains("ContentHash", typeof(RecipeProductionSnapshotResponse).GetProperties().Select(item => item.Name));
    }

    [Fact]
    public void Plc_facing_pallet_commands_use_station_identity_without_cycle_identity()
    {
        var startProperties = typeof(PalletStartCyclePayload).GetProperties().Select(item => item.Name).ToArray();
        var clearProperties = typeof(PalletConfirmClearedPayload).GetProperties().Select(item => item.Name).ToArray();

        Assert.Contains("PalletStationId", startProperties);
        Assert.Contains("PalletStationId", clearProperties);
        Assert.DoesNotContain("PalletCycleId", startProperties);
        Assert.DoesNotContain("PalletCycleId", clearProperties);
    }

    [Fact]
    public void Realtime_events_carry_monotonic_projection_versions()
    {
        Assert.Contains("Version", typeof(BatchChanged).GetProperties().Select(item => item.Name));
        Assert.Contains("StateVersion", typeof(PalletStationChanged).GetProperties().Select(item => item.Name));
        Assert.Contains("PalletCycleId", typeof(PalletStationChanged).GetProperties().Select(item => item.Name));
    }
}
