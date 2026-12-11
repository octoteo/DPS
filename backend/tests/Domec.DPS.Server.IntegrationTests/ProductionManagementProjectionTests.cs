using System.Net;
using System.Net.Http.Json;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Production;
using DomainPalletRouteDomain = Domec.DPS.Domain.Production.PalletRouteDomain;
using DomainLabelSource = Domec.DPS.Domain.Production.LabelSource;
using DomainPalletRoute = Domec.DPS.Domain.Production.PalletRoute;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// 生产管理列表必须显示「已分配托盘」与「目标箱位」：
/// 目标箱位来自本箱已提交的放料任务，未派发放料时保持为空。
/// </summary>
public sealed class ProductionManagementProjectionTests
{
    private const string UserName = "projection-operator";
    private const string Password = "Projection#2026";

    [Fact]
    public async Task LabelList_ShowsTargetBoxSequenceOnlyAfterPlaceTaskCommitted()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeInspectionRead: true);
        var client = await CreateClientAsync(factory);

        var inspection = factory.Services.GetRequiredService<IInspectionRepository>();
        var withPlaceTask = await SeedRoutedLabelAsync(inspection, "BOX-TARGET-1");
        var withoutPlaceTask = await SeedRoutedLabelAsync(inspection, "BOX-TARGET-2");
        await SeedPlaceTaskAsync(inspection, withPlaceTask, globalSequence: 3);

        var page = await client.GetFromJsonAsync<BarcodeLabelPageResponse>(
            $"/api/v1/labels?keyword={withPlaceTask}");

        Assert.NotNull(page);
        var shown = Assert.Single(page!.Items);
        Assert.Equal(3, shown.TargetBoxSequence);

        var otherPage = await client.GetFromJsonAsync<BarcodeLabelPageResponse>(
            $"/api/v1/labels?keyword={withoutPlaceTask}");

        Assert.NotNull(otherPage);
        var pending = Assert.Single(otherPage!.Items);
        Assert.Null(pending.TargetBoxSequence);
    }

    [Fact]
    public async Task UnauthenticatedLabelList_IsRejected()
    {
        using var factory = new DpsWebApplicationFactory();
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        var response = await client.GetAsync("/api/v1/labels");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task LabelList_ShowsPickStationBlockDetailWhenArrivalCycleBlocked()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeInspectionRead: true);
        var client = await CreateClientAsync(factory);

        var inspection = factory.Services.GetRequiredService<IInspectionRepository>();
        var barcode = await SeedRoutedLabelAsync(inspection, "BOX-BLOCKED-1");
        var cycleId = Guid.NewGuid();
        var cycle = ConveyorArrivalCycle.RecordDataReady(
            Guid.NewGuid(),
            "CONVEYOR-01",
            "Station3028.PickRequest",
            "3028",
            DomainPalletRoute.Upper,
            cycleId,
            barcode,
            grossWeightKg: 12m,
            netWeightKg: 11m,
            boxLengthMm: 600m,
            boxWidthMm: 400m,
            boxHeightMm: 300m,
            qualityFlag: null,
            DateTimeOffset.UtcNow);
        var stored = await inspection.UpsertArrivalDataAsync(cycle, CancellationToken.None);
        var expectedVersion = stored.Version;
        stored.Block(
            "PickPlanningBlocked",
            "PickBaselineFrameUnconfirmed: 抓取位「A 区」尚未确认定位面，请先在标定管理中完成定位面确认。",
            DateTimeOffset.UtcNow);
        await inspection.UpdateArrivalCycleAsync(stored, expectedVersion, CancellationToken.None);

        var page = await client.GetFromJsonAsync<BarcodeLabelPageResponse>(
            $"/api/v1/labels?keyword={barcode}");

        Assert.NotNull(page);
        var shown = Assert.Single(page!.Items);
        Assert.Contains("PickBaselineFrameUnconfirmed", shown.PickStationBlockDetail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LabelList_WithoutArrivalCycle_HasNoPickStationBlockDetail()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeInspectionRead: true);
        var client = await CreateClientAsync(factory);

        var inspection = factory.Services.GetRequiredService<IInspectionRepository>();
        var barcode = await SeedRoutedLabelAsync(inspection, "BOX-CLEAN-1");

        var page = await client.GetFromJsonAsync<BarcodeLabelPageResponse>(
            $"/api/v1/labels?keyword={barcode}");

        Assert.NotNull(page);
        var shown = Assert.Single(page!.Items);
        Assert.Null(shown.PickStationBlockDetail);
    }

    private static async Task<HttpClient> CreateClientAsync(DpsWebApplicationFactory factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        await SetAntiforgeryAsync(client);
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(UserName, Password));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        await SetAntiforgeryAsync(client);
        return client;
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        client.DefaultRequestHeaders.Remove(token!.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
    }

    private static async Task<string> SeedRoutedLabelAsync(IInspectionRepository inspection, string barcode)
    {
        var now = DateTimeOffset.UtcNow;
        var label = BarcodeLabel.CreatePreRegistered(barcode, DomainLabelSource.Manual, now, null, null, null);
        await inspection.BatchUpsertBarcodeLabelsAsync([label], [], Cursor(), CancellationToken.None);
        return barcode;
    }

    private static async Task SeedPlaceTaskAsync(
        IInspectionRepository inspection,
        string barcode,
        int globalSequence)
    {
        var flow = await inspection.FindBarcodeLabelAsync(barcode, CancellationToken.None);
        Assert.NotNull(flow);

        var placeTask = PlaceTask.Create(
            Guid.NewGuid(),
            barcode,
            DomainPalletRoute.Upper,
            "Robot1",
            "A101",
            DomainPalletRouteDomain.Upper,
            new PalletPositionSnapshot(
                globalSequence,
                LayerNumber: 1,
                PlacementId: Guid.NewGuid(),
                LayerSequence: globalSequence,
                XMm: 0m,
                YMm: 0m,
                ZMm: 0m,
                Rotation: Domec.DPS.Domain.Recipes.BoxRotation.Deg0,
                LabelFace: "Front"),
            DateTimeOffset.UtcNow);
        await inspection.TryCommitPlaceTaskAsync(
            placeTask, flow!, flow!.Version, Cursor(), CancellationToken.None);
    }

    private static int _sequence;
    // 直接仓储写入使用独立 epoch，避免与 Coordinator 的事件游标唯一索引冲突。
    private static RuntimeEventCursor Cursor()
    {
        var sequence = Interlocked.Increment(ref _sequence);
        return new RuntimeEventCursor($"projection-writes-{sequence}", sequence, sequence);
    }
}
