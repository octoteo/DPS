using System.Net;
using System.Net.Http.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Production;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// R12 原型对齐只读查询：单箱追溯（Trace.Read）与角色权限投影（Role.Manage）。
/// </summary>
public sealed class TraceSystemApiTests
{
    [Fact]
    public async Task Trace_query_requires_trace_read_permission()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        using var anonymous = await client.GetAsync("/api/v1/trace/BOX-ANY");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task Trace_returns_404_for_unknown_barcode_without_a_success_shell()
    {
        using var factory = new DpsWebApplicationFactory();
        var client = await LoginAsync(factory, "trace-reader", includeTraceRead: true);

        using var missing = await client.GetAsync("/api/v1/trace/BOX-UNKNOWN-TR");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Trace_aggregates_flow_pick_and_place_tasks_for_a_placed_box()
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
        await ProductionFullFlowTests.StartCycleAsync(production, "P01", recipe, batch);
        await ProductionFullFlowTests.DriveBoxAsync(factory, production, inspection, "BOX-TRACE-1", 7000);

        var client = await LoginAsync(factory, "trace-reader", includeTraceRead: true);
        using var response = await client.GetAsync("/api/v1/trace/BOX-TRACE-1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var trace = await response.Content.ReadFromJsonAsync<TraceDetailResponse>();

        Assert.NotNull(trace);
        Assert.Equal("BOX-TRACE-1", trace!.Label.Barcode);
        Assert.Equal(LinePassStage.Placed, trace.Label.LineStage);
        var pick = Assert.Single(trace.PickTasks);
        Assert.Equal(RobotTaskStatus.Done, pick.Status);
        Assert.Equal("Robot1", pick.RobotId);
        var place = Assert.Single(trace.PlaceTasks);
        Assert.Equal(RobotTaskStatus.Done, place.Status);
        Assert.Equal("P01", place.PalletStationId);
    }

    [Fact]
    public async Task Roles_projection_requires_role_manage_permission()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        using var anonymous = await client.GetAsync("/api/v1/system/roles");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task Roles_projection_lists_roles_with_permission_claims()
    {
        using var factory = new DpsWebApplicationFactory();
        var client = await LoginAsync(factory, "role-reader", includeRoleManage: true);

        using var response = await client.GetAsync("/api/v1/system/roles");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var roles = await response.Content.ReadFromJsonAsync<SystemRolesResponse>();

        Assert.NotNull(roles);
        var own = Assert.Single(roles!.Items, role => role.Name.StartsWith("TestRole-", StringComparison.Ordinal));
        Assert.Contains("Role.Manage", own.Permissions, StringComparer.Ordinal);
        Assert.Equal(1, own.UserCount);
        Assert.True(own.IsSystemRole);
    }

    private static async Task<HttpClient> LoginAsync(
        DpsWebApplicationFactory factory,
        string userName,
        bool includeTraceRead = false,
        bool includeRoleManage = false)
    {
        const string password = "Trace-System-Passw0rd!";
        await factory.SeedOperatorAsync(
            userName,
            password,
            includeProductionRead: false,
            includeSystemRead: false,
            includeTraceRead: includeTraceRead,
            includeRoleManage: includeRoleManage);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password))).StatusCode);
        return client;
    }
}
