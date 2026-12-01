using System.Diagnostics;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// R11 性能基线（工程值，不作现场承诺）：逐箱驱动 S1 身份 → 称重 → S2 路由 →
/// Pick → Place 全链路，统计每箱端到端时延 P50/P95/P99 并输出供分析。
/// 规则与 PerformanceBenchmarkTests / PaginationPerformanceTests 一致：
/// 不设硬性能断言（唯一 sanity 为 P99 &lt; 10s 防挂死）；模拟器数据不作为现场性能承诺，
/// 真实基线必须由 HIL/FAT 性能数据确认（架构文档 #61）。
/// </summary>
public sealed class ProductionFlowPerformanceTests(ITestOutputHelper output)
{
    private const int BoxCount = 8;

    [Fact]
    public async Task Per_box_pipeline_latency_baseline_outputs_percentiles()
    {
        using var factory = new DpsWebApplicationFactory(
            configureTestServices: services =>
                services.AddSingleton<IDeviceSideEffectDispatcher>(new ScriptedDeviceSideEffectDispatcher()),
            extraConfiguration: ProductionFullFlowTests.FlowConfiguration("Upper"));
        var production = factory.Services.GetRequiredService<IProductionRepository>();
        var inspection = factory.Services.GetRequiredService<IInspectionRepository>();
        var recipes = factory.Services.GetRequiredService<IRecipeRepository>();

        var recipe = await ProductionFullFlowTests.SeedPublishedRecipeAsync(recipes);
        var batch = await ProductionFullFlowTests.StartActiveBatchAsync(production, recipe);

        // 4 个工位 × 每周期 2 箱（Layer1/Layer2 各一），共 8 箱全链路。
        var stations = new[] { "P01", "P02", "P03", "P04" };
        var durations = new List<double>(BoxCount);
        var boxIndex = 0;
        foreach (var stationId in stations)
        {
            await ProductionFullFlowTests.StartCycleAsync(production, stationId, recipe, batch);
            for (var boxInCycle = 0; boxInCycle < 2; boxInCycle++)
            {
                boxIndex++;
                var barcode = $"BOX-PERF-{boxIndex:00}";
                var stopwatch = Stopwatch.StartNew();
                var box = await ProductionFullFlowTests.DriveBoxAsync(
                    factory, production, inspection, barcode, 10_000L * boxIndex);
                stopwatch.Stop();
                Assert.Equal(LinePassStage.Placed, box.LineStage);
                durations.Add(stopwatch.Elapsed.TotalMilliseconds);
            }
        }

        durations.Sort();
        double Percentile(double p)
        {
            var index = (int)Math.Ceiling(p / 100d * durations.Count) - 1;
            return durations[Math.Clamp(index, 0, durations.Count - 1)];
        }

        output.WriteLine($"boxes={durations.Count}");
        output.WriteLine($"min={durations[0]:F0}ms p50={Percentile(50):F0}ms p95={Percentile(95):F0}ms p99={Percentile(99):F0}ms max={durations[^1]:F0}ms");

        // sanity：P99 < 10s 仅防挂死，不构成性能承诺（NFR-RC 保留 HIL 冻结）。
        Assert.True(Percentile(99) < 10_000, $"p99 {Percentile(99):F0}ms exceeded the 10s sanity bound.");
    }
}
