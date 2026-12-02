using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Materials;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class BomApiTests
{
    [Fact]
    public async Task BomCrudConflictMigrationBatchRemoveAndMaterialDeleteGuardWorkEndToEnd()
    {
        using var factory = new DpsWebApplicationFactory();
        using var anonymous = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/boms")).StatusCode);

        // 1. 只读用户只有 Bom.Read：可读列表，但提交命令被 403 PermissionDenied 拒绝
        const string readerName = "bom-reader";
        const string readerPwd = "Bom-Reader-Passw0rd!";
        await factory.SeedOperatorAsync(readerName, readerPwd, includeProductionRead: false,
            includeSystemRead: false, includeBomRead: true, includeBomEdit: false);
        using var reader = Client(factory);
        await LoginAsync(reader, readerName, readerPwd);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/v1/boms?page=1&pageSize=20")).StatusCode);
        await SetAntiforgeryAsync(reader);
        using var forbiddenResp = await reader.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.BomCreateHeader}",
            Request(Guid.NewGuid(), null, new BomCreateHeaderPayload(Guid.NewGuid(), "BOM-DENIED", 10)));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);

        // 2. BOM 编辑 + 物料编辑用户准备纸箱与成品物料
        const string editorName = "bom-editor";
        const string editorPwd = "Bom-Editor-Passw0rd!";
        await factory.SeedOperatorAsync(editorName, editorPwd, includeProductionRead: false,
            includeSystemRead: false, includeMaterialRead: true, includeMaterialEdit: true,
            includeBomRead: true, includeBomEdit: true);
        using var editor = Client(factory);
        await LoginAsync(editor, editorName, editorPwd);
        await SetAntiforgeryAsync(editor);

        var pkg1 = await CreateMaterialAsync(editor, "PKG-540", "540纸箱", MaterialKind.Packaging, MaterialStatus.Active, 540, 360, 465, 1.2m);
        var pkg2 = await CreateMaterialAsync(editor, "PKG-420", "420纸箱", MaterialKind.Packaging, MaterialStatus.Active, 420, 300, 350, 0.9m);
        var fg1 = await CreateMaterialAsync(editor, "FG-101", "直通三通", MaterialKind.FinishedGoods, MaterialStatus.Active, null, null, null, null);
        var fg2 = await CreateMaterialAsync(editor, "FG-102", "弯头配件", MaterialKind.FinishedGoods, MaterialStatus.Inactive, null, null, null, null);

        // 3. 创建三个 BOM 方案头部（其中两个共用 pkg1 但不同装箱数/重量）
        var createH1 = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.BomCreateHeader}",
            Request(createH1, null, new BomCreateHeaderPayload(pkg1.Id, "BOM-PKG-540", 20, 12.5m, 11.3m, true, "主纸箱20装")))).StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, createH1)).State);

        var createH1B = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.BomCreateHeader}",
            Request(createH1B, null, new BomCreateHeaderPayload(pkg1.Id, "BOM-PKG-540-30", 30, 18.0m, 16.8m, true, "主纸箱30装")))).StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, createH1B)).State);

        var createH2 = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.BomCreateHeader}",
            Request(createH2, null, new BomCreateHeaderPayload(pkg2.Id, null, 10, 8.0m, 7.1m, true, null)))).StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, createH2)).State);

        var bomPage = await editor.GetFromJsonAsync<BomHeaderPageResponse>("/api/v1/boms?page=1&pageSize=20");
        Assert.NotNull(bomPage);
        Assert.Equal(3, bomPage.Items.Count);
        var bom1 = bomPage.Items.Single(x => x.BomCode == "BOM-PKG-540");
        var bom2 = bomPage.Items.Single(x => x.PackagingMaterialCode == "PKG-420");
        Assert.Equal("BOM-PKG-420", bom2.BomCode);
        Assert.Equal(10, bom2.PackQuantity);

        // 4. 在 bom1 添加成品 fg1，然后尝试向 bom2 添加同一启用成品（不勾选迁移）被拒绝，勾选迁移后改箱成功
        var addItem1 = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.BomAddItem}",
            Request(addItem1, null, new BomAddItemPayload(bom1.BomId, fg1.Id, true, "适用主纸箱")))).StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, addItem1)).State);

        using var conflictAddResp = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.BomAddItem}",
            Request(Guid.NewGuid(), null, new BomAddItemPayload(bom2.BomId, fg1.Id, true, null, ReassignFromConflict: false)));
        Assert.Equal(HttpStatusCode.Conflict, conflictAddResp.StatusCode);
        Assert.Equal("BomFinishedMaterialConflict", await ProblemCodeAsync(conflictAddResp));

        var reassignCmd = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.BomAddItem}",
            Request(reassignCmd, null, new BomAddItemPayload(bom2.BomId, fg1.Id, true, "迁移过来", ReassignFromConflict: true)))).StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, reassignCmd)).State);

        // 验证解析端点（含 Inspection.Read 用户也允许访问）
        const string inspectorName = "inspection-reader";
        const string inspectorPwd = "Inspection-Passw0rd!";
        await factory.SeedOperatorAsync(inspectorName, inspectorPwd, includeProductionRead: false,
            includeSystemRead: false, includeInspectionRead: true);
        using var inspector = Client(factory);
        await LoginAsync(inspector, inspectorName, inspectorPwd);
        var resolved = await inspector.GetFromJsonAsync<ResolvedMaterialBomResponse>("/api/v1/boms/resolve/FG-101");
        Assert.NotNull(resolved);
        Assert.Equal("PKG-420", resolved.PackagingMaterialCode);
        Assert.Equal(10, resolved.PackQuantity);

        // 5. Excel 批量导入包含停用成品 fg2（参数与 BOM-PKG-540 一致，自动归组到 bom1）-> 自动置为停用
        var importCmd = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.BomBatchImport}",
            Request(importCmd, null, new BomBatchImportPayload(
                [new BomImportItemPayload("PKG-540", "FG-102", 20, 12.5m, 11.3m, true, "导入停用料")],
                BomImportConflictStrategy.Fail)))).StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, importCmd)).State);

        var detail1 = await editor.GetFromJsonAsync<BomDetailResponse>($"/api/v1/boms/{bom1.BomId:D}");
        Assert.NotNull(detail1);
        Assert.Contains(detail1.Items, i => i.FinishedMaterialCode == "FG-102" && !i.IsEnabled);

        // 6. 物理删除尚有启用明细的 bom2 应被拦截；批删停用并物理清理后可删除
        using var blockedDeleteHeader = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.BomDeleteHeader}",
            Request(Guid.NewGuid(), bom2.Version, new BomDeleteHeaderPayload(bom2.BomId, PhysicalDelete: true)));
        Assert.Equal(HttpStatusCode.Conflict, blockedDeleteHeader.StatusCode);
        Assert.Equal("BomHeaderHasEnabledItems", await ProblemCodeAsync(blockedDeleteHeader));

        var detail2 = await editor.GetFromJsonAsync<BomDetailResponse>($"/api/v1/boms/{bom2.BomId:D}");
        var fg1InBom2 = Assert.Single(detail2!.Items);

        var batchRemoveItemsCmd = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.BomBatchRemoveItems}",
            Request(batchRemoveItemsCmd, null, new BomBatchRemoveItemsPayload(
                bom2.BomId,
                [new BomBatchRemoveItemEntryPayload(fg1InBom2.ItemId, fg1InBom2.Version)],
                PhysicalDelete: true,
                Reason: "清理测试")))).StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, batchRemoveItemsCmd)).State);

        var deleteBom2Cmd = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.BomDeleteHeader}",
            Request(deleteBom2Cmd, bom2.Version, new BomDeleteHeaderPayload(bom2.BomId, PhysicalDelete: true)))).StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, deleteBom2Cmd)).State);

        Assert.Equal(HttpStatusCode.NotFound, (await editor.GetAsync($"/api/v1/boms/{bom2.BomId:D}")).StatusCode);
    }

    [Fact]
    public async Task SuperAdminBootstrapReturnsAllPermissionsIncludingBomWithoutExplicitDbClaims()
    {
        using var factory = new DpsWebApplicationFactory();
        const string superName = "superadmin";
        const string superPwd = "SuperAdmin-Passw0rd!";
        await factory.SeedOperatorAsync(superName, superPwd, includeProductionRead: false, includeSystemRead: false);
        using var client = Client(factory);
        await LoginAsync(client, superName, superPwd);

        using var bootstrapResp = await client.GetAsync("/api/v1/bootstrap");
        Assert.Equal(HttpStatusCode.OK, bootstrapResp.StatusCode);
        using var doc = JsonDocument.Parse(await bootstrapResp.Content.ReadAsStringAsync());
        var perms = doc.RootElement
            .GetProperty("currentUser")
            .GetProperty("permissions")
            .EnumerateArray()
            .Select(x => x.GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains(Domec.DPS.Contracts.Permissions.BomRead, perms);
        Assert.Contains(Domec.DPS.Contracts.Permissions.BomEdit, perms);
    }

    private static async Task<MaterialResponse> CreateMaterialAsync(
        HttpClient client,
        string code,
        string name,
        MaterialKind kind,
        MaterialStatus status,
        decimal? length,
        decimal? width,
        decimal? height,
        decimal? tareWeight)
    {
        var cmdId = Guid.NewGuid();
        var payload = new MaterialSavePayload(
            null, code, name, kind, status, length, width, height,
            kind == MaterialKind.Packaging ? "box" : "piece",
            null, null, tareWeight, false, null);
        using var resp = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.MaterialSave}", Request(cmdId, null, payload));
        Assert.Equal(HttpStatusCode.Accepted, resp.StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, cmdId)).State);

        var page = await client.GetFromJsonAsync<MaterialPageResponse>($"/api/v1/materials?page=1&pageSize=20&search={Uri.EscapeDataString(code)}");
        return page!.Items.Single(m => m.Code == code);
    }

    private static CommandRequest Request<T>(Guid commandId, long? expectedVersion, T payload) =>
        new(commandId, expectedVersion, null, DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(payload));

    private static HttpClient Client(DpsWebApplicationFactory factory) => factory.CreateClient(new WebApplicationFactoryClientOptions
    { AllowAutoRedirect = false, HandleCookies = true });

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        await SetAntiforgeryAsync(client);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password))).StatusCode);
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Remove(token.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
    }

    private static async Task<CommandStatusResponse> WaitForTerminalAsync(HttpClient client, Guid commandId)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var status = await client.GetFromJsonAsync<CommandStatusResponse>($"/api/v1/commands/{commandId:D}");
            if (status?.State is CommandState.Completed or CommandState.Failed or CommandState.Unknown) return status;
            await Task.Delay(10);
        }
        throw new TimeoutException($"Command {commandId} did not reach a terminal state.");
    }

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return problem.RootElement.GetProperty("code").GetString();
    }
}
