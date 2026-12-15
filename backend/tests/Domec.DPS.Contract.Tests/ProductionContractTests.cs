using Domec.DPS.Contracts.Production;

namespace Domec.DPS.Contract.Tests;

public sealed class ProductionContractTests
{
    [Fact]
    public void Station_and_pallet_projection_contracts_expose_versioned_frozen_identifiers()
    {
        Assert.Equal(
            ["Upper", "Lower", "ManualOrAgv"],
            Enum.GetNames<PalletRouteDomain>());
        Assert.Equal(
            ["Empty", "Active", "Full", "Clearing", "Reconciling", "Blocked"],
            Enum.GetNames<PalletStationState>());
        Assert.Equal(
            ["Active", "Clearing", "Completed", "ForceEnded", "Terminated", "Deleted"],
            Enum.GetNames<PalletCycleStatus>());
        Assert.Contains("StateVersion", typeof(PalletStationResponse).GetProperties().Select(item => item.Name));
        Assert.Contains("RecipeVersionId", typeof(PalletCycleResponse).GetProperties().Select(item => item.Name));
        Assert.Contains("ContentHash", typeof(RecipeProductionSnapshotResponse).GetProperties().Select(item => item.Name));
        var cycleProperties = typeof(PalletCycleResponse).GetProperties().Select(item => item.Name).ToArray();
        Assert.Contains("Remark", cycleProperties);
        Assert.Contains("DeletedAt", cycleProperties);
        Assert.Contains("DeletedBy", cycleProperties);
        Assert.Contains("DeleteReason", cycleProperties);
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
    public void Order_edit_and_delete_payloads_expose_stable_contract_fields()
    {
        var update = typeof(PalletUpdateOrderPayload).GetProperties().Select(item => item.Name).ToArray();
        var delete = typeof(PalletDeleteOrderPayload).GetProperties().Select(item => item.Name).ToArray();
        var batch = typeof(PalletBatchDeleteOrdersPayload).GetProperties().Select(item => item.Name).ToArray();

        Assert.Contains("PalletCycleId", update);
        Assert.Contains("PalletId", update);
        Assert.Contains("FinishedMaterialCode", update);
        Assert.Contains("Remark", update);
        Assert.Contains("ClearRemark", update);
        Assert.Contains("PalletCycleId", delete);
        Assert.Contains("PhysicalDelete", delete);
        Assert.Contains("Reason", delete);
        Assert.Contains("Orders", batch);
        Assert.Contains("PhysicalDelete", batch);
        Assert.Contains("Reason", batch);
    }

    [Fact]
    public void Realtime_events_carry_monotonic_projection_versions()
    {
        Assert.Contains("StateVersion", typeof(PalletStationChanged).GetProperties().Select(item => item.Name));
        Assert.Contains("PalletCycleId", typeof(PalletStationChanged).GetProperties().Select(item => item.Name));
    }
}
