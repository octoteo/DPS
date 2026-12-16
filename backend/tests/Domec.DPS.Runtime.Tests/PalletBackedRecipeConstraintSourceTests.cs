using Domec.DPS.Application.Pallets;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Domain.Pallets;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Runtime.Recipes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Domec.DPS.Runtime.Tests;

/// <summary>
/// 针对**真实** <see cref="PalletBackedRecipeConstraintSource"/> 的行为测试。
///
/// 存在理由（Why）：此前的 <c>PalletBaselineRuleTests</c> 在测试内自行重写了
/// <c>Spec</c> / <c>SameSpec</c> / <c>Resolve</c>，与生产代码完全独立——
/// 即使真实约束源写错，那些测试仍会全绿，属于假阳性保障。
///
/// 本测试直接实例化生产类型，注入内存托盘仓储，断言：
/// 1. 全一致 → 返回统一基准规格（方案 C 正向）；
/// 2. 任一规格不一致 → 不返回基准（fail-closed）；
/// 3. 无启用托盘 → 不返回基准；
/// 4. 任一托盘缺规格 → 不返回基准；
/// 5. 核心工艺约束缺失 → 不返回基准；
/// 6. 基准版本号随托盘修订号演进（保证内容哈希能感知规格变更）。
/// </summary>
public sealed class PalletBackedRecipeConstraintSourceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 8, 0, 0, TimeSpan.Zero);

    /// <summary>最小可用的内存托盘仓储，只实现 ReadActiveAsync。</summary>
    private sealed class StubPalletRepository(params Pallet[] actives) : IPalletRepository
    {
        public ValueTask<IReadOnlyList<Pallet>> ReadActiveAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<Pallet>>(actives);

        public ValueTask<Pallet?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            ValueTask.FromResult<Pallet?>(actives.FirstOrDefault(pallet => pallet.Id == id));

        public ValueTask<Pallet?> FindByCodeAsync(string code, CancellationToken cancellationToken) =>
            ValueTask.FromResult<Pallet?>(actives.FirstOrDefault(
                pallet => string.Equals(pallet.Code, code, StringComparison.OrdinalIgnoreCase)));

        public ValueTask<PalletPage> ReadPageAsync(PalletQuery query, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new PalletPage(actives, query.Page, query.PageSize, actives.Length));

        public ValueTask SaveAsync(Pallet pallet, long? expectedVersion, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public ValueTask<int> CountRuntimeReferencesAsync(string code, CancellationToken cancellationToken) =>
            ValueTask.FromResult(0);

        public ValueTask DeleteAsync(Guid id, long expectedVersion, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }

    private static RecipeSiteConstraintsOptions ValidOptions() => new()
    {
        GripperAndLabelRulesVersion = "vacuum-gripper/v1",
        AllowedLabelFaces = ["Front", "Back", "Left", "Right"],
        MinimumBoxGapMm = 0,
        MinimumSupportRatio = 0.75m,
        MaximumCenterOfMassOffsetMm = 500m,
    };

    private static PalletBackedRecipeConstraintSource CreateSource(
        IPalletRepository repository,
        RecipeSiteConstraintsOptions? options = null) =>
        new(
            repository,
            Options.Create(options ?? ValidOptions()),
            NullLogger<PalletBackedRecipeConstraintSource>.Instance);

    /// <summary>
    /// 构造启用态托盘。Create 固定 Version = 1，需要指定修订号时走 Rehydrate。
    ///
    /// 注意：领域层已强制「启用托盘必须规格齐备」，因此缺少规格的用例无法用 Create 构造。
    /// 这里先以 Inactive 创建，再用 Rehydrate 强置为 Active，以模拟迁移前遗留的历史脏数据
    /// （约束源必须能 fail-closed 应对这类数据，而不是仅依赖写入时校验）。
    /// </summary>
    private static Pallet CreatePallet(
        string code,
        decimal? length = 1400m,
        decimal? width = 1200m,
        decimal? stackHeight = 2125m,
        decimal? load = 3000m,
        long version = 1)
    {
        var specComplete = length is not null && width is not null && stackHeight is not null && load is not null;
        var created = Pallet.Create(
            Guid.NewGuid(),
            code,
            $"{code} 托盘",
            "A",
            specComplete ? PalletStatus.Active : PalletStatus.Inactive,
            length,
            width,
            150m,
            load,
            stackHeight,
            notes: null,
            Now);

        if (specComplete && version == created.Version)
        {
            return created;
        }

        return Pallet.Rehydrate(
            created.Id,
            created.Code,
            created.CodeNormalized,
            created.Name,
            created.Area,
            PalletStatus.Active,
            length,
            width,
            150m,
            load,
            stackHeight,
            notes: null,
            version,
            Now,
            Now);
    }

    [Fact]
    public async Task AllActivePalletsWithIdenticalSpecYieldUnifiedBaseline()
    {
        var repository = new StubPalletRepository(
            CreatePallet("A01", version: 7),
            CreatePallet("A02", version: 3));

        var constraints = await CreateSource(repository).ReadAsync(CancellationToken.None);

        var pallet = constraints.PalletSpecification;
        Assert.NotNull(pallet);
        Assert.Equal(1400m, pallet.UsableLengthMm);
        Assert.Equal(1200m, pallet.UsableWidthMm);
        Assert.Equal(2125m, pallet.MaximumHeightMm);
        Assert.Equal(3000m, pallet.MaximumLoadKg);
        Assert.Equal(29m, constraints.MaximumCartonWeightKg);
        // 基准版本号取自排序后第一个启用托盘的修订号，使内容哈希能感知规格变更。
        Assert.Equal("pallet-unified-r7", pallet.Version);
        Assert.Equal("vacuum-gripper/v1", constraints.GripperAndLabelRulesVersion);
    }

    [Theory]
    [InlineData(1300, 1200, 2000, 3000)]   // 长度不一致
    [InlineData(1400, 1100, 2000, 3000)]   // 宽度不一致
    [InlineData(1400, 1200, 1900, 3000)]   // 码垛限高不一致
    [InlineData(1400, 1200, 2000, 2500)]   // 载重不一致
    public async Task AnySpecificationMismatchFailsClosed(
        decimal length, decimal width, decimal stackHeight, decimal load)
    {
        var repository = new StubPalletRepository(
            CreatePallet("A01"),
            CreatePallet("A02", length, width, stackHeight, load));

        var constraints = await CreateSource(repository).ReadAsync(CancellationToken.None);

        // Unconfigured 的判定标志是托盘规格为空（编译器据此以 SITE-009 fail-closed）。
        Assert.Null(constraints.PalletSpecification);
    }

    [Fact]
    public async Task NoActivePalletFailsClosed()
    {
        var constraints = await CreateSource(new StubPalletRepository())
            .ReadAsync(CancellationToken.None);

        Assert.Null(constraints.PalletSpecification);
    }

    [Fact]
    public async Task IncompleteSpecificationOnBaselineFailsClosed()
    {
        var repository = new StubPalletRepository(CreatePallet("A01", stackHeight: null));

        var constraints = await CreateSource(repository).ReadAsync(CancellationToken.None);

        Assert.Null(constraints.PalletSpecification);
    }

    [Fact]
    public async Task IncompleteSpecificationOnNonBaselineFailsClosed()
    {
        var repository = new StubPalletRepository(
            CreatePallet("A01"),
            CreatePallet("A02", load: null));

        var constraints = await CreateSource(repository).ReadAsync(CancellationToken.None);

        Assert.Null(constraints.PalletSpecification);
    }

    [Fact]
    public async Task MissingCoreCraftConstraintsFailsClosed()
    {
        var repository = new StubPalletRepository(CreatePallet("A01"));
        var options = ValidOptions();
        options.MinimumSupportRatio = null;

        var constraints = await CreateSource(repository, options).ReadAsync(CancellationToken.None);

        Assert.Null(constraints.PalletSpecification);
    }

    [Fact]
    public void CoreConstraintCheckIgnoresPalletSpecification()
    {
        // 托盘规格已改由主数据提供，IsCoreConstraintsConfigured 只校验工艺约束。
        // 若这里把托盘字段也算进核心校验，会导致移除 appsettings 托盘段后整体 Unconfigured。
        Assert.True(PalletBackedRecipeConstraintSource.IsCoreConstraintsConfigured(ValidOptions()));
    }
}
