using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Pallets;
using Domec.DPS.Contracts.System;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class PalletMasterDataApiTests
{
    [Fact]
    public async Task PalletQueryAndSaveDeleteEnforceAuthorizationOptimisticLockingAndBusinessRules()
    {
        using var factory = new DpsWebApplicationFactory();
        using var anonymous = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/pallets")).StatusCode);

        const string readerName = "pallet-reader";
        const string readerPassword = "Pallet-Reader-Passw0rd!";
        await factory.SeedOperatorAsync(
            readerName,
            readerPassword,
            includeProductionRead: false,
            includeSystemRead: false,
            includePalletRead: true);
        using var reader = Client(factory);
        await LoginAsync(reader, readerName, readerPassword);

        var initialPage = await reader.GetFromJsonAsync<PalletPageResponse>("/api/v1/pallets?page=1&pageSize=50");
        Assert.NotNull(initialPage);
        Assert.Equal(20, initialPage.Total);
        Assert.Equal(20, initialPage.Items.Count);
        var a01 = initialPage.Items.First(item => item.Code == "A01");
        Assert.Equal(PalletStatus.Inactive, a01.Status);
        Assert.Null(a01.LengthMm);
        Assert.Null(a01.MaxLoadKg);

        var detail = await reader.GetFromJsonAsync<PalletResponse>($"/api/v1/pallets/{a01.Id}");
        Assert.NotNull(detail);
        Assert.Equal("A01", detail.Code);

        await SetAntiforgeryAsync(reader);
        using var forbiddenSave = await reader.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.PalletSave}",
            SaveRequest(Guid.NewGuid(), a01.Version, new PalletSavePayload(
                a01.Id, "A01", "A区01号托盘", "A", PalletStatus.Active, 1200m, 1000m, 150m, 1500m, 2000m, null)));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenSave.StatusCode);

        const string editorName = "pallet-editor";
        const string editorPassword = "Pallet-Editor-Passw0rd!";
        await factory.SeedOperatorAsync(
            editorName,
            editorPassword,
            includeProductionRead: false,
            includeSystemRead: true,
            includePalletRead: true,
            includePalletChange: true);
        using var editor = Client(factory);
        await LoginAsync(editor, editorName, editorPassword);
        await SetAntiforgeryAsync(editor);

        // 1. 未补齐尺寸与最大载重时拒绝启用为 Active
        using var incompleteActive = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.PalletSave}",
            SaveRequest(Guid.NewGuid(), a01.Version, new PalletSavePayload(
                a01.Id, "A01", "A区01号托盘", "A", PalletStatus.Active, null, null, null, null, null, null)));
        Assert.Equal(HttpStatusCode.Conflict, incompleteActive.StatusCode);
        Assert.Equal("PalletSpecificationIncomplete", await ProblemCodeAsync(incompleteActive));

        // 2. 补齐完整正数长宽高与最大载重后启用成功
        var activateId = Guid.NewGuid();
        using var activateResp = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.PalletSave}",
            SaveRequest(activateId, a01.Version, new PalletSavePayload(
                a01.Id, "A01", "A区01号标准托盘", "A", PalletStatus.Active, 1200m, 1000m, 150m, 1500m, 2000m, "现场确认规格")));
        Assert.Equal(HttpStatusCode.Accepted, activateResp.StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, activateId)).State);

        var updatedA01 = await editor.GetFromJsonAsync<PalletResponse>($"/api/v1/pallets/{a01.Id}");
        Assert.NotNull(updatedA01);
        Assert.Equal(2, updatedA01.Version);
        Assert.Equal(PalletStatus.Active, updatedA01.Status);
        Assert.Equal(1200m, updatedA01.LengthMm);
        Assert.Equal(1500m, updatedA01.MaxLoadKg);

        // 3. 编码创建后不可修改
        using var immutableCode = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.PalletSave}",
            SaveRequest(Guid.NewGuid(), updatedA01.Version, new PalletSavePayload(
                updatedA01.Id, "A99", "A区01号标准托盘", "A", PalletStatus.Active, 1200m, 1000m, 150m, 1500m, 2000m, null)));
        Assert.Equal(HttpStatusCode.Conflict, immutableCode.StatusCode);
        Assert.Equal("PalletCodeImmutable", await ProblemCodeAsync(immutableCode));

        // 4. 乐观锁冲突
        using var versionConflict = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.PalletSave}",
            SaveRequest(Guid.NewGuid(), 1, new PalletSavePayload(
                updatedA01.Id, "A01", "过期更新", "A", PalletStatus.Active, 1200m, 1000m, 150m, 1500m, 2000m, null)));
        Assert.Equal(HttpStatusCode.Conflict, versionConflict.StatusCode);
        Assert.Equal("PalletVersionConflict", await ProblemCodeAsync(versionConflict));

        // 5. 启用状态的托盘不可直接删除
        using var deleteActive = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.PalletDelete}",
            DeleteRequest(Guid.NewGuid(), updatedA01.Version, updatedA01.Id));
        Assert.Equal(HttpStatusCode.Conflict, deleteActive.StatusCode);
        Assert.Equal("ActivePalletCannotBeDeleted", await ProblemCodeAsync(deleteActive));

        // 6. 新建托盘禁止携带 expectedVersion
        using var createWithVersion = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.PalletSave}",
            SaveRequest(Guid.NewGuid(), 1, new PalletSavePayload(
                null, "B99", "B区99号托盘", "B", PalletStatus.Inactive, null, null, null, null, null, null)));
        Assert.Equal(HttpStatusCode.Conflict, createWithVersion.StatusCode);
        Assert.Equal("PalletCreateVersionNotAllowed", await ProblemCodeAsync(createWithVersion));

        // 7. 正常新建 B99 并物理删除
        var createB99Id = Guid.NewGuid();
        using var createB99 = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.PalletSave}",
            SaveRequest(createB99Id, null, new PalletSavePayload(
                null, "B99", "B区99号托盘", "B", PalletStatus.Inactive, null, null, null, null, null, "临时新增")));
        Assert.Equal(HttpStatusCode.Accepted, createB99.StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, createB99Id)).State);

        var b99Page = await editor.GetFromJsonAsync<PalletPageResponse>("/api/v1/pallets?search=B99");
        var b99 = Assert.Single(b99Page!.Items);

        var deleteB99Id = Guid.NewGuid();
        using var deleteB99 = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.PalletDelete}",
            DeleteRequest(deleteB99Id, b99.Version, b99.Id));
        Assert.Equal(HttpStatusCode.Accepted, deleteB99.StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(editor, deleteB99Id)).State);

        Assert.Equal(HttpStatusCode.NotFound, (await editor.GetAsync($"/api/v1/pallets/{b99.Id}")).StatusCode);
    }

    [Fact]
    public async Task PalletAreaDictionarySupportsExtensionDeactivationRetentionAndReferenceProtection()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.AddSingleton<IRuntimeProjectionReader, MaintenanceRuntimeProjectionReader>();
        });

        const string adminName = "pallet-dict-admin";
        const string adminPassword = "Pallet-Dict-Admin-Passw0rd!";
        await factory.SeedOperatorAsync(
            adminName,
            adminPassword,
            includeSystemRead: true,
            includeSystemConfigure: true,
            includePalletRead: true,
            includePalletChange: true);

        using var client = Client(factory);
        await LoginAsync(client, adminName, adminPassword);
        await SetAntiforgeryAsync(client);
        using var reauth = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(adminPassword));
        Assert.Equal(HttpStatusCode.OK, reauth.StatusCode);
        await SetAntiforgeryAsync(client);

        // 1. 在 PalletArea 字典中新增区域 C
        var areaSnapshot = await client.GetFromJsonAsync<DictSnapshotResponse>("/api/v1/system/dicts/PalletArea/snapshot");
        Assert.NotNull(areaSnapshot);

        var addAreaCmdId = Guid.NewGuid();
        using var addAreaPost = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DictDataSave}",
            new CommandRequest(
                addAreaCmdId,
                null,
                "新增扩展区域C",
                DateTimeOffset.UtcNow,
                JsonSerializer.SerializeToElement(new DictDataSavePayload(
                    Id: null,
                    TypeCode: "PalletArea",
                    TypeInstanceId: areaSnapshot.TypeInstanceId,
                    Label: "C区",
                    Value: "C",
                    IsEnabled: true,
                    OrderNo: 30,
                    Remark: "C区扩展"))));
        Assert.Equal(HttpStatusCode.Accepted, addAreaPost.StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, addAreaCmdId)).State);

        var updatedAreaSnapshot = await client.GetFromJsonAsync<DictSnapshotResponse>("/api/v1/system/dicts/PalletArea/snapshot");
        var areaCItem = updatedAreaSnapshot!.Items.Single(item => item.Value == "C");

        // 2. 新建并启用 C01 托盘
        var createC01Id = Guid.NewGuid();
        await SetAntiforgeryAsync(client);
        using var createC01 = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.PalletSave}",
            SaveRequest(createC01Id, null, new PalletSavePayload(
                null, "C01", "C区01号托盘", "C", PalletStatus.Active, 1200m, 1000m, 150m, 1200m, 2000m, null)));
        Assert.Equal(HttpStatusCode.Accepted, createC01.StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, createC01Id)).State);

        var c01 = Assert.Single((await client.GetFromJsonAsync<PalletPageResponse>("/api/v1/pallets?area=C"))!.Items);

        // 3. 尝试删除已被 C01 引用的 C 区域字典项 -> 拒绝并返回 DictItemReferencedByPallet
        await SetAntiforgeryAsync(client);
        using var deleteAreaC = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DictDataDelete}",
            new CommandRequest(
                Guid.NewGuid(),
                areaCItem.Version,
                "尝试删除被托盘引用的C区",
                DateTimeOffset.UtcNow,
                JsonSerializer.SerializeToElement(new DictDataDeletePayload(
                    Id: areaCItem.Id,
                    TypeCode: "PalletArea",
                    TypeInstanceId: updatedAreaSnapshot.TypeInstanceId,
                    Value: "C"))));
        Assert.Equal(HttpStatusCode.Conflict, deleteAreaC.StatusCode);
        Assert.Equal("DictItemReferencedByPallet", await ProblemCodeAsync(deleteAreaC));

        // 4. 停用 C 区域字典项
        var disableAreaCmdId = Guid.NewGuid();
        await SetAntiforgeryAsync(client);
        using var disableAreaPost = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DictDataSave}",
            new CommandRequest(
                disableAreaCmdId,
                areaCItem.Version,
                "停用C区字典项",
                DateTimeOffset.UtcNow,
                JsonSerializer.SerializeToElement(new DictDataSavePayload(
                    Id: areaCItem.Id,
                    TypeCode: "PalletArea",
                    TypeInstanceId: updatedAreaSnapshot.TypeInstanceId,
                    Label: "C区",
                    Value: "C",
                    IsEnabled: false,
                    OrderNo: 30,
                    Remark: "C区已停用"))));
        Assert.Equal(HttpStatusCode.Accepted, disableAreaPost.StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, disableAreaCmdId)).State);

        // 5. C 区停用后，原属于 C 区的 C01 托盘仍允许正常停用（保留原 Area = "C"）
        var deactivateC01Id = Guid.NewGuid();
        await SetAntiforgeryAsync(client);
        using var deactivateC01 = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.PalletSave}",
            SaveRequest(deactivateC01Id, c01.Version, new PalletSavePayload(
                c01.Id, "C01", "C区01号托盘", "C", PalletStatus.Inactive, 1200m, 1000m, 150m, 1200m, 2000m, "随区域停用")));
        Assert.Equal(HttpStatusCode.Accepted, deactivateC01.StatusCode);
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, deactivateC01Id)).State);

        var inactiveC01 = await client.GetFromJsonAsync<PalletResponse>($"/api/v1/pallets/{c01.Id}");
        Assert.Equal(PalletStatus.Inactive, inactiveC01!.Status);

        // 6. C 区停用状态下，拒绝将 C01 重新启用为 Active（返回 InvalidPalletArea）
        await SetAntiforgeryAsync(client);
        using var reactivateC01 = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.PalletSave}",
            SaveRequest(Guid.NewGuid(), inactiveC01.Version, new PalletSavePayload(
                c01.Id, "C01", "C区01号托盘", "C", PalletStatus.Active, 1200m, 1000m, 150m, 1200m, 2000m, null)));
        Assert.Equal(HttpStatusCode.Conflict, reactivateC01.StatusCode);
        Assert.Equal("InvalidPalletArea", await ProblemCodeAsync(reactivateC01));
    }

    private static CommandRequest SaveRequest(Guid commandId, long? expectedVersion, PalletSavePayload payload) =>
        new(commandId, expectedVersion, "测试保存托盘", DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(payload));

    private static CommandRequest DeleteRequest(Guid commandId, long expectedVersion, Guid palletId) =>
        new(commandId, expectedVersion, "测试删除托盘", DateTimeOffset.UtcNow, JsonSerializer.SerializeToElement(new PalletDeletePayload(palletId)));

    private static HttpClient Client(DpsWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        await SetAntiforgeryAsync(client);
        Assert.Equal(
            HttpStatusCode.OK,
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
            if (status?.State is CommandState.Completed or CommandState.Failed or CommandState.Unknown)
            {
                return status;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException($"Command {commandId} did not reach a terminal state.");
    }

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return problem.RootElement.GetProperty("code").GetString();
    }

    private sealed class MaintenanceRuntimeProjectionReader : IRuntimeProjectionReader
    {
        public ValueTask<RuntimeProjection> GetSnapshotAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(new RuntimeProjection(
                "pallet-dict-test-epoch",
                1,
                0,
                DateTimeOffset.UtcNow,
                "Unknown",
                "Maintenance",
                ServiceReady: true,
                OperationalReady: false,
                Array.Empty<string>(),
                0,
                false,
                Array.Empty<RuntimeCommandProjection>()));
    }
}
