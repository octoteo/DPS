using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class InspectionApiTests
{
    private static readonly JsonSerializerOptions SignalOptions = new(JsonSerializerDefaults.Web);
    private static long _cursorSequence;

    [Fact]
    public async Task System_only_command_is_structurally_blocked_on_the_http_channel()
    {
        using var factory = CreateFactory();
        const string userName = "inspection-auditor";
        const string password = "Inspection-Auditor-Passw0rd!";
        await factory.SeedOperatorAsync(userName, password);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        await SetAntiforgeryAsync(client);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/v1/auth/login", new { userName, password })).StatusCode);
        await SetAntiforgeryAsync(client);

        // 即使是已认证账户，系统命令也不在 HTTP 门禁目录中 → UnsupportedCommandType。
        using var response = await client.PostAsJsonAsync(
            "/api/v1/commands/Inspection.ProcessSignal",
            new { commandId = Guid.NewGuid(), payload = new { kind = "QrRequest", seq = 1 } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("UnsupportedCommandType", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Box_flow_projection_requires_inspection_read_permission()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        using var anonymous = await client.GetAsync("/api/v1/box-flows");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task Duplicate_qr_request_seq_never_triggers_the_camera_twice()
    {
        using var factory = CreateFactory();
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();

        // 无 Active Batch：首次请求登记拒绝；回写目标设备不存在 → DispatchedButUnknown（INS-010）。
        var first = await SubmitSignalAsync(factory, new InspectionSignalIntent(InspectionSignalKinds.QrRequest, 42));
        Assert.Equal(ProductionCommandStatus.Unknown, first.Status);
        // 同 Seq 重放：拒绝事实已存在，不再产生新副作用。
        var second = await SubmitSignalAsync(factory, new InspectionSignalIntent(InspectionSignalKinds.QrRequest, 42));
        Assert.Equal(ProductionCommandStatus.Completed, second.Status);
        // 幂等提交行为：游标未推进过的新 Seq 才被接受。
        Assert.True(await repository.TryCommitQrTriggerAsync(43, Cursor(factory), CancellationToken.None));
    }

    [Fact]
    public async Task Qr_identity_requires_an_active_batch_and_persists_before_writeback()
    {
        using var factory = CreateFactory();
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();

        // 无 Active Batch：读码结果不能建立身份（读码成功 ≠ 身份有效）。回写不可派发 → Unknown。
        var command = await SubmitSignalAsync(
            factory, Signal(InspectionSignalKinds.QrResult, 7, code: "BOX-1001"));
        Assert.Equal(ProductionCommandStatus.Unknown, command.Status);
        Assert.Null(await repository.FindBoxFlowAsync("BOX-1001", CancellationToken.None));

        // 拒绝事件登记后，同 Seq 重放不会重复分配回写序号（拒绝幂等）。
        var replay = await SubmitSignalAsync(
            factory, Signal(InspectionSignalKinds.QrResult, 7, code: "BOX-1001"));
        Assert.Equal(ProductionCommandStatus.Completed, replay.Status);
        Assert.Null(await repository.FindBoxFlowAsync("BOX-1001", CancellationToken.None));
    }

    [Fact]
    public async Task Unconfigured_weight_policy_blocks_the_box_flow_fail_closed()
    {
        using var factory = CreateFactory();
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();

        var flow = await CreateIdentifiedFlowAsync(factory, "BOX-BLOCK-1");
        flow.BeginWeighing(9, DateTimeOffset.UtcNow);
        Assert.True(await repository.TryCommitScaleRequestAsync(
            flow, 1, 9, Cursor(factory), CancellationToken.None));

        var command = await SubmitSignalAsync(
            factory,
            Signal(
                InspectionSignalKinds.ScaleResult,
                9,
                barcode: "BOX-BLOCK-1",
                weightKg: 10.1m,
                weightUnit: "kg",
                quality: "Good",
                freshness: "Fresh",
                stable: true));

        Assert.Equal(ProductionCommandStatus.Completed, command.Status);
        var blocked = await repository.FindBoxFlowAsync("BOX-BLOCK-1", CancellationToken.None);
        Assert.NotNull(blocked);
        Assert.Equal(BoxFlowStage.Blocked, blocked!.Stage);
        Assert.Equal(BoxFlowBlockReason.WeightPolicyUnconfigured, blocked.BlockedReason);
        Assert.Null(blocked.Verdict);
    }

    [Fact]
    public async Task Scale_identity_mismatch_rejects_without_touching_the_scale()
    {
        using var factory = CreateFactory();
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();

        // PLC 上报未知 Barcode：不称重，拒绝并分配回写序号（INS-004/008）；回写不可派发 → Unknown。
        var command = await SubmitSignalAsync(
            factory,
            Signal(InspectionSignalKinds.ScaleRequest, 12, barcode: "BOX-UNKNOWN"));

        Assert.Equal(ProductionCommandStatus.Unknown, command.Status);
        Assert.Null(await repository.FindBoxFlowAsync("BOX-UNKNOWN", CancellationToken.None));
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Remove(token.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
    }

    private static DpsWebApplicationFactory CreateFactory() => new(
        extraConfiguration: new Dictionary<string, string?>
        {
            ["Inspection:OrchestrationEnabled"] = "false",
            ["Inspection:WeightPolicy:PolicyVersion"] = null,
        });

    private static InspectionSignalIntent Signal(
        string kind,
        long seq,
        string? barcode = null,
        string? code = null,
        string? quality = null,
        string? freshness = null,
        bool? stable = null,
        decimal? weightKg = null,
        string? weightUnit = null) =>
        new(kind, seq, Barcode: barcode, Code: code, Quality: quality, Freshness: freshness,
            Stable: stable, WeightKg: weightKg, WeightUnit: weightUnit);

    private static async Task<ProductionCommand> SubmitSignalAsync(
        DpsWebApplicationFactory factory,
        InspectionSignalIntent intent)
    {
        var coordinator = factory.Services.GetRequiredService<IProductionCoordinator>();
        var payload = JsonSerializer.Serialize(intent, SignalOptions);
        var receipt = await coordinator.SubmitAsync(
            new CommandSubmission(
                Guid.NewGuid(),
                CommandTypes.InspectionProcessSignal,
                null,
                $"S1 inspection signal {intent.Kind} seq {intent.Seq}",
                DateTimeOffset.UtcNow,
                payload,
                "system:inspection",
                Guid.NewGuid().ToString("N")),
            CancellationToken.None);
        for (var attempt = 0; attempt < 1500; attempt++)
        {
            var command = await coordinator.FindAsync(receipt.CommandId, CancellationToken.None);
            if (command is not null && command.Status is not
                (ProductionCommandStatus.Accepted or ProductionCommandStatus.Executing))
            {
                return command;
            }
            await Task.Delay(10);
        }
        throw new TimeoutException($"Inspection signal {intent.Kind}/{intent.Seq} did not reach a terminal state.");
    }

    private static async Task<BoxFlow> CreateIdentifiedFlowAsync(
        DpsWebApplicationFactory factory,
        string barcode)
    {
        var repository = factory.Services.GetRequiredService<IInspectionRepository>();
        var flow = BoxFlow.Create(barcode, null, PublishedSnapshot(), 5, DateTimeOffset.UtcNow);
        await repository.CommitBoxFlowIdentityAsync(flow, Cursor(factory), CancellationToken.None);
        return (await repository.FindBoxFlowAsync(barcode, CancellationToken.None))!;
    }

    private static RuntimeEventCursor Cursor(DpsWebApplicationFactory factory)
    {
        // 直接仓储写入使用独立 epoch，避免与 Coordinator 的事件游标唯一索引冲突。
        var sequence = Interlocked.Increment(ref _cursorSequence);
        return new RuntimeEventCursor("inspection-direct-writes", sequence + 100, sequence);
    }

    private static RecipeProductionSnapshot PublishedSnapshot()
    {
        var finishedId = Guid.NewGuid();
        var packagingId = Guid.NewGuid();
        var definition = new RecipeDefinition(
            "RCP-INSPECT-API",
            "Inspection API recipe",
            finishedId,
            packagingId,
            10m,
            [new LayerPattern("A", [new BoxPlacement(Guid.NewGuid(), 1, 200, 150, BoxRotation.Deg0, "Front")])],
            new LayerRule(LayerRuleKind.SinglePatternRepeat, "A", null, 2));
        var dependencies = new RecipeDependencySnapshot(
            new MaterialRevisionSnapshot(finishedId, 1, "FG-API", "Finished", "FinishedGoods", "Active"),
            new PackagingMaterialRevisionSnapshot(
                packagingId, 1, "PKG-API", "Carton", "Packaging", "Active", 400, 300, 250, true),
            new CapabilityRevisionSnapshot(Guid.NewGuid(), 1, 1, "AxisLocked", 1, 1000, 1, 1000, 1, 1000));
        var constraints = new RecipeSiteConstraints(
            "gripper-rules/1", ["Front"], 0.5m, 500m,
            new PalletSpecificationSnapshot("pallet/1", 1400, 1200, 3000, 2000));
        var compilation = RecipeCompiler.Compile(definition, dependencies, constraints, "recipe-rules/1");
        var recipe = RecipeVersion.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), 1, definition, "test", DateTimeOffset.UtcNow);
        recipe.SaveDraft(definition, RecipeLifecycle.ReviewReady, DateTimeOffset.UtcNow);
        recipe.SaveDraft(definition, RecipeLifecycle.Approved, DateTimeOffset.UtcNow);
        recipe.Publish(compilation, "publisher", "verified", DateTimeOffset.UtcNow);
        return RecipeProductionSnapshot.Capture(recipe);
    }
}
