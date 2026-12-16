using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Calibration;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.System;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class CalibrationApiTests
{
    [Fact]
    public async Task CalibrationEndpointsAndCommandsEnforceAuthorizationValidationAndCas()
    {
        using var factory = new DpsWebApplicationFactory(
            extraConfiguration: new Dictionary<string, string?>
            {
                ["Runtime:Projection:OperatingMode"] = "Manual",
                ["Runtime:Projection:RuntimeState"] = "Ready",
            });
        using var anonymous = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/calibration")).StatusCode);

        const string readerName = "calibration-reader";
        const string readerPassword = "Calibration-Reader-Passw0rd!";
        await factory.SeedOperatorAsync(
            readerName,
            readerPassword,
            includeProductionRead: false,
            includeSystemRead: false,
            includeCalibrationRead: true);
        using var reader = Client(factory);
        await LoginAsync(reader, readerName, readerPassword);

        // 1. 获取标定快照
        var snapshot = await reader.GetFromJsonAsync<CalibrationSnapshotResponse>("/api/v1/calibration");
        Assert.NotNull(snapshot);
        Assert.Equal(20, snapshot.Stations.Count);
        Assert.Equal(2, snapshot.PickPoints.Count);

        var a101 = snapshot.Stations.First(s => s.StationId == "A101");
        Assert.Equal("A", a101.Area);
        Assert.Equal(101, a101.StationIndex);
        Assert.Equal(1, a101.Version);

        // 2. 单工位查询
        var a101Detail = await reader.GetFromJsonAsync<PalletStationCalibrationResponse>("/api/v1/calibration/stations/A101");
        Assert.NotNull(a101Detail);
        Assert.Equal("A101", a101Detail.StationId);

        // 3. 抓取点查询
        var pickA = await reader.GetFromJsonAsync<PickPointCalibrationResponse>("/api/v1/calibration/pick-points/A");
        Assert.NotNull(pickA);
        Assert.Equal("A", pickA.Area);
        Assert.Equal(1, pickA.Version);

        // 4. 不存在的目标返回 404
        var notFoundStation = await reader.GetAsync("/api/v1/calibration/stations/A999");
        Assert.Equal(HttpStatusCode.NotFound, notFoundStation.StatusCode);

        // 5. 仅具有读权限的用户尝试保存标定被 403 Forbidden 拦截
        await SetAntiforgeryAsync(reader);
        using var forbiddenSave = await reader.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            Request(Guid.NewGuid(), a101.Version, new CalibrationSavePayload(
                CalibrationTargetType.Station,
                "A101",
                100m, 200m, 300m, 45m, "更新测试")));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenSave.StatusCode);

        // 6. 具有 CalibrationEdit 权限的操作员
        const string editorName = "calibration-editor";
        const string editorPassword = "Calibration-Editor-Passw0rd!";
        await factory.SeedOperatorAsync(
            editorName,
            editorPassword,
            includeProductionRead: false,
            includeSystemRead: false,
            includeCalibrationRead: true,
            includeCalibrationEdit: true);
        using var editor = Client(factory);
        await LoginAsync(editor, editorName, editorPassword);
        await SetAntiforgeryAsync(editor);

        // 6.1 尚未二次重认证时，尝试保存高风险工程命令被 403 拦截 (RecentReauthenticationRequired)
        using var noReauth = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            Request(Guid.NewGuid(), a101.Version, new CalibrationSavePayload(
                CalibrationTargetType.Station,
                "A101",
                1250.5m, -340.2m, 850.0m, 90.0m, "未认证提交")));
        Assert.Equal(HttpStatusCode.Forbidden, noReauth.StatusCode);

        // 6.2 执行二次重认证
        using var reauth = await editor.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(editorPassword));
        Assert.Equal(HttpStatusCode.OK, reauth.StatusCode);
        await SetAntiforgeryAsync(editor);

        // 7. 正确保存工位标定 (CAS 乐观锁)
        var saveCmdId = Guid.NewGuid();
        var saveResponse = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            Request(saveCmdId, a101.Version, new CalibrationSavePayload(
                CalibrationTargetType.Station,
                "A101",
                1250.5m, -340.2m, 850.0m, 90.0m, "示教校准")));
        Assert.Equal(HttpStatusCode.Accepted, saveResponse.StatusCode);

        var dispatch = await saveResponse.Content.ReadFromJsonAsync<CommandAcceptedResponse>();
        Assert.NotNull(dispatch);
        Assert.Equal(saveCmdId, dispatch.CommandId);

        // 等待 Single Writer 执行完成
        var finalStatus = await WaitForTerminalAsync(editor, saveCmdId);
        Assert.Equal(CommandState.Completed, finalStatus.State);

        // 8. 重新查询验证坐标与版本更新 (Version 从 1 升至 2)
        var updatedA101 = await editor.GetFromJsonAsync<PalletStationCalibrationResponse>("/api/v1/calibration/stations/A101");
        Assert.NotNull(updatedA101);
        Assert.Equal(2, updatedA101.Version);
        Assert.Equal(1250.5m, updatedA101.OriginX);
        Assert.Equal(-340.2m, updatedA101.OriginY);
        Assert.Equal(850.0m, updatedA101.OriginZ);
        Assert.Equal(90.0m, updatedA101.OriginR);
        Assert.Equal("示教校准", updatedA101.Notes);

        // 9. 使用陈旧的版本号提交保存触发冲突拒绝 (ExpectedVersion 仍为 1，但当前已经是 2)
        var staleCmdId = Guid.NewGuid();
        var staleResponse = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            Request(staleCmdId, 1 /* 陈旧版本 */, new CalibrationSavePayload(
                CalibrationTargetType.Station,
                "A101",
                100m, 200m, 300m, 0m, "冲突测试")));
        // 门禁在网关层校验 ExpectedVersion 时直接返回 409 Conflict 或 400 Bad Request
        Assert.True(staleResponse.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity);
    }

    /// <summary>
    /// 定位面确认入口：页面必须能提交两个箱内方向与入口姿态，并在快照中回显确认状态。
    /// 未确认的历史示教点不得阻止页面完成确认（否则命令 5 永远被拦）。
    /// </summary>
    [Fact]
    public async Task PickPointLocatingFacesCanBeConfirmedThroughThePagePayload()
    {
        using var factory = new DpsWebApplicationFactory(
            extraConfiguration: new Dictionary<string, string?>
            {
                ["Runtime:Projection:OperatingMode"] = "Manual",
                ["Runtime:Projection:RuntimeState"] = "Ready",
            });
        const string editorName = "calibration-locating-editor";
        const string editorPassword = "Calibration-Locating-Passw0rd!";
        await factory.SeedOperatorAsync(
            editorName,
            editorPassword,
            includeProductionRead: false,
            includeSystemRead: false,
            includeCalibrationRead: true,
            includeCalibrationEdit: true);
        using var editor = Client(factory);
        await LoginAsync(editor, editorName, editorPassword);
        await SetAntiforgeryAsync(editor);
        using var reauth = await editor.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(editorPassword));
        Assert.Equal(HttpStatusCode.OK, reauth.StatusCode);
        await SetAntiforgeryAsync(editor);

        var before = await editor.GetFromJsonAsync<PickPointCalibrationResponse>("/api/v1/calibration/pick-points/A");
        Assert.NotNull(before);
        // 升级后原有记录属于历史示教点，页面据此显示「未确认」。
        Assert.Equal(PickFrameKind.LegacyTeachPoint, before.FrameKind);

        var commandId = Guid.NewGuid();
        var response = await editor.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            Request(commandId, before.Version, new CalibrationSavePayload(
                CalibrationTargetType.PickPoint,
                "A",
                1000m, 2000m, 850m, 0m,
                "现场按挡停面与侧靠面确认",
                PickFrameKind.LocatingFaces,
                0m, 90m, 0m, false)));
        var responseBody = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Accepted, responseBody);

        var finalStatus = await WaitForTerminalAsync(editor, commandId);
        Assert.Equal(CommandState.Completed, finalStatus.State);

        var confirmed = await editor.GetFromJsonAsync<PickPointCalibrationResponse>("/api/v1/calibration/pick-points/A");
        Assert.NotNull(confirmed);
        Assert.Equal(PickFrameKind.LocatingFaces, confirmed.FrameKind);
        Assert.Equal(0m, confirmed.InwardUDeg);
        Assert.Equal(90m, confirmed.InwardVDeg);
        Assert.Equal(0m, confirmed.ApproachRDeg);
        Assert.False(confirmed.EntrySwapLengthWidth);
    }

    private static HttpClient Client(DpsWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        await SetAntiforgeryAsync(client);
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(userName, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var antiforgery = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(antiforgery);
        client.DefaultRequestHeaders.Remove(antiforgery.HeaderName);
        client.DefaultRequestHeaders.Add(antiforgery.HeaderName, antiforgery.RequestToken);
    }

    private static CommandRequest Request(
        Guid commandId,
        long? expectedVersion,
        CalibrationSavePayload payload) =>
        new(
            commandId,
            expectedVersion,
            Reason: "标定测试更新",
            ClientTimestamp: DateTimeOffset.UtcNow,
            Payload: JsonSerializer.SerializeToElement(payload));

    private static async Task<CommandStatusResponse> WaitForTerminalAsync(HttpClient client, Guid commandId)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var status = await client.GetFromJsonAsync<CommandStatusResponse>($"/api/v1/commands/{commandId:D}");
            if (status?.State is CommandState.Completed or CommandState.Failed or CommandState.Unknown)
            {
                return status;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException($"Command {commandId} did not reach a terminal state.");
    }
}
