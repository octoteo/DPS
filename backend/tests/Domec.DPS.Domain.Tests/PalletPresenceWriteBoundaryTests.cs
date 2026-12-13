using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Xunit;

namespace Domec.DPS.Domain.Tests;

/// <summary>
/// 验证「托盘在位」写入权的边界语义（配合 <c>PalletPresenceObserver</c> 与 <c>StationCommandExecutor</c>）。
///
/// 背景（Why）：PLC 感应回读与人工操作、开工/清线流程三方都可能改动
/// <c>is_pallet_present</c>。若无明确优先级，会出现「PLC 回读把刚开工的工位误清为无托盘」
/// 这类现场事故。本测试以领域方法固化两条不可退让的规则：
/// 1. 非空闲工位（Active/Full/Clearing/Reconciling/Blocked）一律拒绝修改在位状态；
/// 2. 空闲工位修改必须携带当前 StateVersion，版本失配必须拒绝（防止丢失更新）。
/// </summary>
public sealed class PalletPresenceWriteBoundaryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 8, 0, 0, TimeSpan.Zero);

    private static PalletStation CreateEmptyStation() =>
        PalletStation.Create(
            "A101",
            new PalletStationConfiguration(
                PalletRouteDomain.Upper,
                "A区",
                DisplayOrder: 1,
                PlcIndex: 1,
                IsEnabled: true,
                PalletDispatchMode.Auto,
                LockedMaterialCode: null,
                PalletId: null),
            Now);

    private static RecipeProductionSnapshot CreateSnapshot() =>
        new(
            RecipeVersionId: Guid.Parse("11111111-1111-1111-1111-111111111111"),
            RecipeId: Guid.Parse("22222222-2222-2222-2222-222222222222"),
            RecipeRevision: 1,
            RecipeVersion: 1,
            RecipeCode: "RCP-BASE-A",
            RecipeName: "测试配方",
            FinishedMaterialId: Guid.Parse("33333333-3333-3333-3333-333333333333"),
            FinishedMaterialVersion: 1,
            FinishedMaterialCode: "1100010302",
            PackagingMaterialId: Guid.Parse("44444444-4444-4444-4444-444444444444"),
            PackagingMaterialVersion: 1,
            PackagingMaterialCode: "5100000538",
            LayerCount: 1,
            TotalBoxes: 1,
            NominalPackedUnitWeightKg: 20m,
            ContentHash: "hash",
            RuleSetVersion: "rules/v1",
            Positions:
            [
                new PalletPositionSnapshot(1, 1, Guid.Parse("55555555-5555-5555-5555-555555555555"),
                    1, 100m, 100m, 0m, BoxRotation.Deg0, "Front"),
            ]);

    [Fact]
    public void EmptyStationAcceptsPresenceChangeWithMatchingVersion()
    {
        var station = CreateEmptyStation();
        var version = station.StateVersion;

        station.SetPalletPresence(true, Now, version);

        Assert.True(station.IsPalletPresent);
        Assert.Equal(version + 1, station.StateVersion);
    }

    [Fact]
    public void PresenceChangeRejectsStaleStateVersion()
    {
        var station = CreateEmptyStation();
        var stale = station.StateVersion;
        station.SetPalletPresence(true, Now, stale);

        // 用过期版本再次写入必须被拒绝，防止覆盖他人更新。
        var exception = Assert.Throws<Domec.DPS.Domain.Common.DomainRuleException>(
            () => station.SetPalletPresence(false, Now, stale));

        Assert.Equal("PalletStationVersionConflict", exception.Code);
    }

    [Fact]
    public void ActiveStationRejectsPresenceChange()
    {
        var station = CreateEmptyStation();
        station.SetPalletPresence(true, Now, station.StateVersion);
        station.StartCycle(
            Guid.NewGuid(),
            CreateSnapshot(),
            new PalletCycleMaterial(
                Guid.Parse("33333333-3333-3333-3333-333333333333"),
                "1100010302",
                "等径直通F20-S32x32（白）"),
            "operator",
            Now,
            station.StateVersion);

        // 非空闲工位：PLC 回读不得篡改在位状态，必须由清线流程闭环。
        var exception = Assert.Throws<Domec.DPS.Domain.Common.DomainRuleException>(
            () => station.SetPalletPresence(false, Now, station.StateVersion));

        Assert.Equal("EmptyPalletStationRequired", exception.Code);
    }

    [Fact]
    public void StartCycleRequiresPalletPresent()
    {
        var station = CreateEmptyStation();

        // 未置位托盘在位时开工必须被拒绝（这正是本次要修复的「开不了单」根因）。
        var exception = Assert.Throws<Domec.DPS.Domain.Common.DomainRuleException>(
            () => station.StartCycle(
                Guid.NewGuid(),
                CreateSnapshot(),
                new PalletCycleMaterial(
                    Guid.Parse("33333333-3333-3333-3333-333333333333"),
                    "1100010302",
                    "等径直通F20-S32x32（白）"),
                "operator",
                Now,
                station.StateVersion));

        Assert.Equal("PalletStationNotReady", exception.Code);
    }
}
