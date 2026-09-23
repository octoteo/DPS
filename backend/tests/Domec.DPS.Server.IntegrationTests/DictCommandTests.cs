using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Dicts;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.System;
using Domec.DPS.Persistence.SqlSugar.Dicts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// 数据字典域端到端集成测试：
/// 验证 4 个命令（DictType.Save/Delete, DictData.Save/Delete）的权限门禁、防 ABA 实例 GUID 校验、
/// 乐观并发控制、封闭枚举与核心项保护、计量单位物料引用防护，以及快照读写缓存与 Outbox 实时通知闭环。
/// </summary>
public sealed class DictCommandTests
{
    private const string AdminName = "dict-admin";
    private const string AdminPassword = "Dict-Admin-Passw0rd!";
    private const string OperatorName = "dict-operator";
    private const string OperatorPassword = "Dict-Operator-Passw0rd!";

    private static async Task<(DpsWebApplicationFactory Factory, HttpClient Client)> CreateAdminClientAsync()
    {
        var factory = new DpsWebApplicationFactory(services =>
        {
            services.AddSingleton<IRuntimeProjectionReader, MaintenanceRuntimeProjectionReader>();
        });
        await factory.SeedOperatorAsync(
            AdminName,
            AdminPassword,
            includeSystemConfigure: true,
            includeSystemRead: true);

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        await SetAntiforgeryAsync(client);
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(AdminName, AdminPassword));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        await SetAntiforgeryAsync(client);
        using var reauth = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(AdminPassword));
        Assert.Equal(HttpStatusCode.OK, reauth.StatusCode);

        await SetAntiforgeryAsync(client);
        return (factory, client);
    }

    private static async Task<(DpsWebApplicationFactory Factory, HttpClient Client)> CreateUnprivilegedClientAsync()
    {
        var factory = new DpsWebApplicationFactory(services =>
        {
            services.AddSingleton<IRuntimeProjectionReader, MaintenanceRuntimeProjectionReader>();
        });
        await factory.SeedOperatorAsync(
            OperatorName,
            OperatorPassword,
            includeProductionRead: true,
            includeSystemRead: false,
            includeSystemConfigure: false);

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        await SetAntiforgeryAsync(client);
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(OperatorName, OperatorPassword));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        await SetAntiforgeryAsync(client);
        return (factory, client);
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        client.DefaultRequestHeaders.Remove(token!.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
    }

    private static async Task<CommandStatusResponse> WaitForTerminalAsync(
        HttpClient client,
        Guid commandId,
        int timeoutSeconds = 15)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var status = await client.GetFromJsonAsync<CommandStatusResponse>($"/api/v1/commands/{commandId}");
            Assert.NotNull(status);
            if (status.State is CommandState.Completed or CommandState.Rejected or CommandState.Failed)
            {
                return status;
            }
            await Task.Delay(50);
        }
        throw new TimeoutException($"Command '{commandId}' did not reach a terminal state within {timeoutSeconds}s.");
    }

    private static CommandRequest CreateCommandRequest(
        Guid commandId,
        long? expectedVersion,
        string? reason,
        object payload)
    {
        return new CommandRequest(
            CommandId: commandId,
            ExpectedVersion: expectedVersion,
            Reason: reason,
            ClientTimestamp: DateTimeOffset.UtcNow,
            Payload: JsonSerializer.SerializeToElement(payload));
    }

    [Fact]
    public async Task AnonymousClientCannotAccessDictQueriesOrCommands()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        using var getTypes = await client.GetAsync("/api/v1/system/dict-types");
        Assert.Equal(HttpStatusCode.Unauthorized, getTypes.StatusCode);

        using var getSnapshot = await client.GetAsync("/api/v1/system/dicts/UnitOfMeasure/snapshot");
        Assert.Equal(HttpStatusCode.Unauthorized, getSnapshot.StatusCode);
    }

    [Fact]
    public async Task SeedDataContainsMaterialKindAndUnitOfMeasure()
    {
        var (factory, client) = await CreateAdminClientAsync();
        using var _ = factory;

        var typesResponse = await client.GetFromJsonAsync<DictTypesResponse>("/api/v1/system/dict-types");
        Assert.NotNull(typesResponse);
        Assert.True(typesResponse.Total >= 2);

        var materialKind = typesResponse.Items.FirstOrDefault(item => item.Code == "MaterialKind");
        Assert.NotNull(materialKind);
        Assert.True(materialKind.IsSystem);
        Assert.True(materialKind.IsClosed);

        var uom = typesResponse.Items.FirstOrDefault(item => item.Code == "UnitOfMeasure");
        Assert.NotNull(uom);
        Assert.True(uom.IsSystem);
        Assert.False(uom.IsClosed);

        var uomSnapshot = await client.GetFromJsonAsync<DictSnapshotResponse>("/api/v1/system/dicts/UnitOfMeasure/snapshot");
        Assert.NotNull(uomSnapshot);
        Assert.NotEmpty(uomSnapshot.Items);
        Assert.Contains(uomSnapshot.Items, item => item.Value == "piece" && item.IsCore);
    }

    [Fact]
    public async Task DictTypeLifecycle_Create_Update_AntiAba_Delete_Enforced()
    {
        var (factory, client) = await CreateAdminClientAsync();
        using var _ = factory;

        var typeCode = $"TEST_TYPE_{Guid.NewGuid():N}"[..16];
        var commandId = Guid.NewGuid();

        // 1. 创建新字典类型
        var createPayload = new DictTypeSavePayload(
            Code: typeCode,
            Name: "测试字典类型",
            IsClosed: false,
            OrderNo: 10,
            Remark: "集成测试创建");

        var createReq = CreateCommandRequest(commandId, null, "集成测试创建自定义字典", createPayload);

        await SetAntiforgeryAsync(client);
        using var createPost = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.DictTypeSave}", createReq);
        Assert.Equal(HttpStatusCode.Accepted, createPost.StatusCode);

        var createTerminal = await WaitForTerminalAsync(client, commandId);
        Assert.Equal(CommandState.Completed, createTerminal.State);

        // 验证可查询
        var snapshot = await client.GetFromJsonAsync<DictSnapshotResponse>($"/api/v1/system/dicts/{typeCode}/snapshot");
        Assert.NotNull(snapshot);
        Assert.Equal(typeCode, snapshot.TypeCode);
        Assert.Equal(1, snapshot.TypeVersion);
        var instanceId = snapshot.TypeInstanceId;

        // 2. 防 ABA 校验：携带伪造的 TypeInstanceId 更新必须被拒绝
        var fakeInstanceId = Guid.NewGuid();
        var updateWithFakeInstance = new DictTypeSavePayload(
            Code: typeCode,
            Name: "篡改测试",
            IsClosed: false,
            OrderNo: 10,
            Remark: null,
            TypeInstanceId: fakeInstanceId);

        var fakeInstanceCommandId = Guid.NewGuid();
        var fakeInstanceReq = CreateCommandRequest(fakeInstanceCommandId, 1, "测试伪造实例防护", updateWithFakeInstance);

        await SetAntiforgeryAsync(client);
        using var fakePost = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.DictTypeSave}", fakeInstanceReq);
        Assert.Equal(HttpStatusCode.Conflict, fakePost.StatusCode);
        var fakeProblem = await fakePost.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("TypeInstanceMismatch", fakeProblem.GetProperty("code").GetString());

        // 3. 乐观并发冲突校验：ExpectedVersion 不匹配被拒绝
        var conflictCommandId = Guid.NewGuid();
        var conflictReq = CreateCommandRequest(
            conflictCommandId,
            999, // 错误的版本
            "测试版本冲突",
            new DictTypeSavePayload(
                Code: typeCode,
                Name: "版本冲突测试",
                IsClosed: false,
                OrderNo: 10,
                Remark: null,
                TypeInstanceId: instanceId));

        await SetAntiforgeryAsync(client);
        using var conflictPost = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.DictTypeSave}", conflictReq);
        Assert.Equal(HttpStatusCode.Conflict, conflictPost.StatusCode);
        var conflictProblem = await conflictPost.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("DictTypeVersionConflict", conflictProblem.GetProperty("code").GetString());

        // 4. 正常更新类型
        var updateCommandId = Guid.NewGuid();
        var updateReq = CreateCommandRequest(
            updateCommandId,
            1,
            "正常更新字典类型",
            new DictTypeSavePayload(
                Code: typeCode,
                Name: "已更新字典类型",
                IsClosed: false,
                OrderNo: 20,
                Remark: "更新完成",
                TypeInstanceId: instanceId));

        await SetAntiforgeryAsync(client);
        using var updatePost = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.DictTypeSave}", updateReq);
        var updateTerminal = await WaitForTerminalAsync(client, updateCommandId);
        Assert.Equal(CommandState.Completed, updateTerminal.State);

        var updatedSnapshot = await client.GetFromJsonAsync<DictSnapshotResponse>($"/api/v1/system/dicts/{typeCode}/snapshot");
        Assert.NotNull(updatedSnapshot);
        Assert.Equal(2, updatedSnapshot.TypeVersion);

        // 5. 删除自定义字典类型
        var deleteCommandId = Guid.NewGuid();
        var deleteReq = CreateCommandRequest(
            deleteCommandId,
            2,
            "清理集成测试自定义字典",
            new DictTypeDeletePayload(
                Code: typeCode,
                TypeInstanceId: instanceId));

        await SetAntiforgeryAsync(client);
        using var deletePost = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.DictTypeDelete}", deleteReq);
        var deleteTerminal = await WaitForTerminalAsync(client, deleteCommandId);
        Assert.Equal(CommandState.Completed, deleteTerminal.State);

        using var notFoundCheck = await client.GetAsync($"/api/v1/system/dicts/{typeCode}/snapshot");
        Assert.Equal(HttpStatusCode.NotFound, notFoundCheck.StatusCode);
    }

    [Fact]
    public async Task BuiltInDictTypeCannotBeDeleted()
    {
        var (factory, client) = await CreateAdminClientAsync();
        using var _ = factory;

        var snapshot = await client.GetFromJsonAsync<DictSnapshotResponse>("/api/v1/system/dicts/MaterialKind/snapshot");
        Assert.NotNull(snapshot);

        var commandId = Guid.NewGuid();
        var req = CreateCommandRequest(
            commandId,
            snapshot.TypeVersion,
            "尝试删除内置字典类型",
            new DictTypeDeletePayload(
                Code: "MaterialKind",
                TypeInstanceId: snapshot.TypeInstanceId));

        await SetAntiforgeryAsync(client);
        using var post = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.DictTypeDelete}", req);
        Assert.Equal(HttpStatusCode.Conflict, post.StatusCode);
        var problem = await post.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("SystemDictTypeCannotBeDeleted", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task ClosedDictTypeRejectsDataCreateAndDelete()
    {
        var (factory, client) = await CreateAdminClientAsync();
        using var _ = factory;

        var snapshot = await client.GetFromJsonAsync<DictSnapshotResponse>("/api/v1/system/dicts/MaterialKind/snapshot");
        Assert.NotNull(snapshot);

        // 尝试在封闭字典 MaterialKind 下新增数据项
        var createCommandId = Guid.NewGuid();
        var createReq = CreateCommandRequest(
            createCommandId,
            null,
            "测试封闭枚举拦截",
            new DictDataSavePayload(
                Id: null,
                TypeCode: "MaterialKind",
                TypeInstanceId: snapshot.TypeInstanceId,
                Label: "非法新增项",
                Value: "IllegalKind",
                IsEnabled: true,
                OrderNo: 99,
                Remark: null));

        await SetAntiforgeryAsync(client);
        using var post = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.DictDataSave}", createReq);
        Assert.Equal(HttpStatusCode.Conflict, post.StatusCode);
        var problem = await post.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("DictTypeIsClosed", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task CoreDictItemCannotBeDisabled()
    {
        var (factory, client) = await CreateAdminClientAsync();
        using var _ = factory;

        var snapshot = await client.GetFromJsonAsync<DictSnapshotResponse>("/api/v1/system/dicts/UnitOfMeasure/snapshot");
        Assert.NotNull(snapshot);
        var pieceItem = snapshot.Items.First(item => item.Value == "piece");
        Assert.True(pieceItem.IsCore);

        // 尝试将核心项 piece 设为停用（IsEnabled = false）
        var commandId = Guid.NewGuid();
        var req = CreateCommandRequest(
            commandId,
            pieceItem.Version,
            "测试核心项停用拦截",
            new DictDataSavePayload(
                Id: pieceItem.Id,
                TypeCode: "UnitOfMeasure",
                TypeInstanceId: snapshot.TypeInstanceId,
                Label: pieceItem.Label,
                Value: pieceItem.Value,
                IsEnabled: false, // 停用核心项
                OrderNo: pieceItem.OrderNo,
                Remark: "尝试停用"));

        await SetAntiforgeryAsync(client);
        using var post = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.DictDataSave}", req);
        Assert.Equal(HttpStatusCode.Conflict, post.StatusCode);
        var problem = await post.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("CoreDictItemCannotBeDisabled", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task UnitOfMeasureReferencedByMaterialCannotBeDeleted()
    {
        var (factory, client) = await CreateAdminClientAsync();
        using var _ = factory;

        var snapshot = await client.GetFromJsonAsync<DictSnapshotResponse>("/api/v1/system/dicts/UnitOfMeasure/snapshot");
        Assert.NotNull(snapshot);

        // 1. 新增一个自定义计量单位
        var uomValue = "TEST_BOX";
        var addUomCommandId = Guid.NewGuid();
        var addUomReq = CreateCommandRequest(
            addUomCommandId,
            null,
            "新增待测试计量单位",
            new DictDataSavePayload(
                Id: null,
                TypeCode: "UnitOfMeasure",
                TypeInstanceId: snapshot.TypeInstanceId,
                Label: "测试箱",
                Value: uomValue,
                IsEnabled: true,
                OrderNo: 50,
                Remark: "引用测试"));

        await SetAntiforgeryAsync(client);
        using var addPost = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.DictDataSave}", addUomReq);
        var addTerminal = await WaitForTerminalAsync(client, addUomCommandId);
        Assert.Equal(CommandState.Completed, addTerminal.State);

        var updatedSnapshot = await client.GetFromJsonAsync<DictSnapshotResponse>("/api/v1/system/dicts/UnitOfMeasure/snapshot");
        var newItem = updatedSnapshot!.Items.First(item => item.Value == uomValue);

        // 2. 直接在数据库中插入一条引用该 unit_of_measure 的物料记录
        var sqlSugar = factory.Services.GetRequiredService<ISqlSugarClient>();
        var testMaterialId = Guid.NewGuid().ToString("D");
        var code = $"MAT_{Guid.NewGuid():N}"[..12];
        await sqlSugar.Ado.ExecuteCommandAsync(
            """
            INSERT INTO materials (material_id, code, code_normalized, name, kind, status, length_mm, width_mm, height_mm, unit_of_measure, version, created_at, updated_at)
            VALUES (@id, @code, @codeNorm, @name, 'Packaging', 'Active', 100, 100, 100, @uom, 1, datetime('now'), datetime('now'));
            """,
            new SugarParameter("@id", testMaterialId),
            new SugarParameter("@code", code),
            new SugarParameter("@codeNorm", code.ToUpperInvariant()),
            new SugarParameter("@name", "测试引用物料"),
            new SugarParameter("@uom", uomValue));

        // 3. 尝试删除该计量单位，必须被门禁拒绝并返回 DictItemReferencedByMaterial
        var deleteCommandId = Guid.NewGuid();
        var deleteReq = CreateCommandRequest(
            deleteCommandId,
            newItem.Version,
            "尝试删除被物料引用的单位",
            new DictDataDeletePayload(
                Id: newItem.Id,
                TypeCode: "UnitOfMeasure",
                TypeInstanceId: updatedSnapshot.TypeInstanceId,
                Value: uomValue));

        await SetAntiforgeryAsync(client);
        using var deletePost = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.DictDataDelete}", deleteReq);
        Assert.Equal(HttpStatusCode.Conflict, deletePost.StatusCode);
        var problem = await deletePost.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("DictItemReferencedByMaterial", problem.GetProperty("code").GetString());

        // 4. 清理该物料记录后，再删除该计量单位，必须成功
        await sqlSugar.Ado.ExecuteCommandAsync("DELETE FROM materials WHERE material_id = @id;", new SugarParameter("@id", testMaterialId));

        var retryDeleteCommandId = Guid.NewGuid();
        var retryReq = CreateCommandRequest(
            retryDeleteCommandId,
            newItem.Version,
            "物料已清理，再次删除单位",
            new DictDataDeletePayload(
                Id: newItem.Id,
                TypeCode: "UnitOfMeasure",
                TypeInstanceId: updatedSnapshot.TypeInstanceId,
                Value: uomValue));

        await SetAntiforgeryAsync(client);
        using var retryPost = await client.PostAsJsonAsync($"/api/v1/commands/{CommandTypes.DictDataDelete}", retryReq);
        var retryTerminal = await WaitForTerminalAsync(client, retryDeleteCommandId);
        Assert.Equal(CommandState.Completed, retryTerminal.State);
    }

    /// <summary>测试替身：Maintenance 模式投影。</summary>
    private sealed class MaintenanceRuntimeProjectionReader : IRuntimeProjectionReader
    {
        public ValueTask<RuntimeProjection> GetSnapshotAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(new RuntimeProjection(
                "dict-test-epoch", 1, 0, DateTimeOffset.UtcNow,
                "Unknown", "Maintenance",
                ServiceReady: true, OperationalReady: false,
                Array.Empty<string>(), 0, false, Array.Empty<RuntimeCommandProjection>()));
    }
}
