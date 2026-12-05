using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Bootstrap;
using Domec.DPS.Contracts.Calibration;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.System;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// 对抗性安全与门禁实证挑战套件：
/// 严格验证未授权拒绝、读写权限隔离、二次认证、运行模式门禁（仅限 Manual）、运行状态门禁及载荷安全包络
/// </summary>
public sealed class CalibrationSecurityAndGateChallengerTests
{
    // =========================================================================
    // 1. 未授权匿名访问全面拒绝 (401 Unauthorized)
    // =========================================================================

    [Fact]
    public async Task AnonymousAccess_DeniedWith401_OnAllCalibrationEndpoints()
    {
        using var factory = CreateFactory("Manual", "Ready");
        using var client = CreateClient(factory);

        // 1. 全量快照查询
        var snapshotResponse = await client.GetAsync("/api/v1/calibration");
        Assert.Equal(HttpStatusCode.Unauthorized, snapshotResponse.StatusCode);

        // 2. 单工位查询
        var stationResponse = await client.GetAsync("/api/v1/calibration/stations/A101");
        Assert.Equal(HttpStatusCode.Unauthorized, stationResponse.StatusCode);

        // 3. 单抓取点查询
        var pickResponse = await client.GetAsync("/api/v1/calibration/pick-points/A");
        Assert.Equal(HttpStatusCode.Unauthorized, pickResponse.StatusCode);

        // 4. 保存标定命令
        var saveResponse = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            CreateCommandRequest(Guid.NewGuid(), 1, "A101", 100m, 200m, 300m, 0m));
        Assert.Equal(HttpStatusCode.Unauthorized, saveResponse.StatusCode);
    }

    // =========================================================================
    // 2. 缺少 Calibration.Read 权限时全面拒绝 (403 Forbidden)
    // =========================================================================

    [Fact]
    public async Task AuthenticatedUserWithoutCalibrationRead_DeniedWith403_OnAllQueryEndpoints()
    {
        using var factory = CreateFactory("Manual", "Ready");
        const string userName = "operator-no-calib-read";
        const string password = "OperatorNoCalib-Passw0rd!";

        // 仅具有生产查看权限，未分配 Calibration.Read
        await factory.SeedOperatorAsync(
            userName,
            password,
            includeProductionRead: true,
            includeCalibrationRead: false);

        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);

        // 1. 查询标定快照必须被 403 拦截
        var snapshotResponse = await client.GetAsync("/api/v1/calibration");
        Assert.Equal(HttpStatusCode.Forbidden, snapshotResponse.StatusCode);

        // 2. 查询单工位必须被 403 拦截
        var stationResponse = await client.GetAsync("/api/v1/calibration/stations/A101");
        Assert.Equal(HttpStatusCode.Forbidden, stationResponse.StatusCode);

        // 3. 查询抓取点必须被 403 拦截
        var pickResponse = await client.GetAsync("/api/v1/calibration/pick-points/A");
        Assert.Equal(HttpStatusCode.Forbidden, pickResponse.StatusCode);
    }

    // =========================================================================
    // 3. 仅有 Calibration.Read 但无 Calibration.Edit 权限时拒绝写命令 (403 Forbidden)
    // =========================================================================

    [Fact]
    public async Task AuthenticatedUserWithoutCalibrationEdit_CannotExecuteSaveCommand()
    {
        using var factory = CreateFactory("Manual", "Ready");
        const string userName = "calib-readonly-user";
        const string password = "CalibReadOnly-Passw0rd!";

        await factory.SeedOperatorAsync(
            userName,
            password,
            includeCalibrationRead: true,
            includeCalibrationEdit: false);

        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);
        await SetAntiforgeryAsync(client);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            CreateCommandRequest(Guid.NewGuid(), 1, "A101", 100m, 200m, 300m, 0m));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var code = await ReadProblemCodeAsync(response);
        Assert.Equal("PermissionDenied", code);
    }

    // =========================================================================
    // 4. 有 Calibration.Edit 但未进行二次重认证时拒绝 (403 RecentReauthenticationRequired)
    // =========================================================================

    [Fact]
    public async Task AuthenticatedUserWithCalibrationEdit_MustPerformRecentReauthentication()
    {
        using var factory = CreateFactory("Manual", "Ready");
        const string userName = "calib-editor-unreauthenticated";
        const string password = "CalibEditorUnreauth-Passw0rd!";

        await factory.SeedOperatorAsync(
            userName,
            password,
            includeCalibrationRead: true,
            includeCalibrationEdit: true);

        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);
        await SetAntiforgeryAsync(client);

        // 未调用 /api/v1/auth/reauthenticate 即发送高风险命令
        var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            CreateCommandRequest(Guid.NewGuid(), 1, "A101", 100m, 200m, 300m, 0m));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var code = await ReadProblemCodeAsync(response);
        Assert.Equal("RecentReauthenticationRequired", code);
    }

    // =========================================================================
    // 5. 运行模式门禁测试：Automatic 模式下绝对禁止修改标定 (409 OperatingModeNotAllowed)
    // =========================================================================

    [Fact]
    public async Task OperatingModeEnforcement_AutomaticMode_RejectsCalibrationSave()
    {
        // 模拟运行模式为 Automatic
        using var factory = CreateFactory("Automatic", "Ready");
        const string userName = "editor-auto-mode";
        const string password = "EditorAutoMode-Passw0rd!";

        await factory.SeedOperatorAsync(
            userName,
            password,
            includeCalibrationRead: true,
            includeCalibrationEdit: true);

        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);
        await ReauthenticateAsync(client, password);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            CreateCommandRequest(Guid.NewGuid(), 1, "A101", 100m, 200m, 300m, 0m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var code = await ReadProblemCodeAsync(response);
        Assert.Equal("OperatingModeNotAllowed", code);
    }

    // =========================================================================
    // 6. 运行模式门禁测试：Unknown 模式下拒绝修改标定 (409 OperatingModeNotAllowed)
    // =========================================================================

    [Fact]
    public async Task OperatingModeEnforcement_UnknownMode_RejectsCalibrationSave()
    {
        // 模拟运行模式为 Unknown（未就绪状态）
        using var factory = CreateFactory("Unknown", "Ready");
        const string userName = "editor-unknown-mode";
        const string password = "EditorUnknownMode-Passw0rd!";

        await factory.SeedOperatorAsync(
            userName,
            password,
            includeCalibrationRead: true,
            includeCalibrationEdit: true);

        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);
        await ReauthenticateAsync(client, password);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            CreateCommandRequest(Guid.NewGuid(), 1, "A101", 100m, 200m, 300m, 0m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var code = await ReadProblemCodeAsync(response);
        Assert.Equal("OperatingModeNotAllowed", code);
    }

    // =========================================================================
    // 7. 运行状态门禁测试：Faulted 故障状态下禁止标定 (409 RuntimeStateNotAllowed)
    // =========================================================================

    [Fact]
    public async Task RuntimeStateEnforcement_FaultedState_RejectsCalibrationSave()
    {
        // 即使在 Manual 模式，但 RuntimeState 为 Faulted 时也不允许标定
        using var factory = CreateFactory("Manual", "Faulted");
        const string userName = "editor-faulted-state";
        const string password = "EditorFaulted-Passw0rd!";

        await factory.SeedOperatorAsync(
            userName,
            password,
            includeCalibrationRead: true,
            includeCalibrationEdit: true);

        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);
        await ReauthenticateAsync(client, password);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            CreateCommandRequest(Guid.NewGuid(), 1, "A101", 100m, 200m, 300m, 0m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var code = await ReadProblemCodeAsync(response);
        Assert.Equal("RuntimeStateNotAllowed", code);
    }

    // =========================================================================
    // 8. 审计原因强制门禁：缺少 Reason 拒绝提交 (400 CommandReasonRequired)
    // =========================================================================

    [Fact]
    public async Task CalibrationSave_EmptyReason_RejectsWith400()
    {
        using var factory = CreateFactory("Manual", "Ready");
        const string userName = "editor-no-reason";
        const string password = "EditorNoReason-Passw0rd!";

        await factory.SeedOperatorAsync(
            userName,
            password,
            includeCalibrationRead: true,
            includeCalibrationEdit: true);

        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);
        await ReauthenticateAsync(client, password);

        // Reason 为空
        var request = new CommandRequest(
            CommandId: Guid.NewGuid(),
            ExpectedVersion: 1,
            Reason: "   ",
            ClientTimestamp: DateTimeOffset.UtcNow,
            Payload: JsonSerializer.SerializeToElement(new CalibrationSavePayload(
                CalibrationTargetType.Station,
                "A101",
                100m, 200m, 300m, 0m,
                "无原因测试")));

        var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var code = await ReadProblemCodeAsync(response);
        Assert.Equal("CommandReasonRequired", code);
    }

    // =========================================================================
    // 9. CAS 版本控制门禁：缺少 ExpectedVersion 拒绝提交 (400 ExpectedVersionRequired)
    // =========================================================================

    [Fact]
    public async Task CalibrationSave_MissingExpectedVersion_RejectsWith400()
    {
        using var factory = CreateFactory("Manual", "Ready");
        const string userName = "editor-no-version";
        const string password = "EditorNoVersion-Passw0rd!";

        await factory.SeedOperatorAsync(
            userName,
            password,
            includeCalibrationRead: true,
            includeCalibrationEdit: true);

        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);
        await ReauthenticateAsync(client, password);

        // ExpectedVersion 为 null
        var request = new CommandRequest(
            CommandId: Guid.NewGuid(),
            ExpectedVersion: null,
            Reason: "缺少版本号测试",
            ClientTimestamp: DateTimeOffset.UtcNow,
            Payload: JsonSerializer.SerializeToElement(new CalibrationSavePayload(
                CalibrationTargetType.Station,
                "A101",
                100m, 200m, 300m, 0m,
                "测试")));

        var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var code = await ReadProblemCodeAsync(response);
        Assert.Equal("ExpectedVersionRequired", code);
    }

    // =========================================================================
    // 10. 载荷业务防呆安全拦截实证：非法工位、非法区域、越界坐标与角度全面防呆
    // =========================================================================

    [Theory]
    [InlineData("C101", "InvalidStationId")]
    [InlineData("A100", "InvalidStationId")]
    [InlineData("A111", "InvalidStationId")]
    [InlineData("B100", "InvalidStationId")]
    [InlineData("B111", "InvalidStationId")]
    public async Task CalibrationSave_InvalidStationId_RejectedByTargetGate(string stationId, string expectedCode)
    {
        using var factory = CreateFactory("Manual", "Ready");
        const string userName = "editor-bad-station";
        const string password = "EditorBadStation-Passw0rd!";

        await factory.SeedOperatorAsync(
            userName,
            password,
            includeCalibrationRead: true,
            includeCalibrationEdit: true);

        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);
        await ReauthenticateAsync(client, password);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            CreateCommandRequest(Guid.NewGuid(), 1, stationId, 100m, 200m, 300m, 0m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var code = await ReadProblemCodeAsync(response);
        Assert.Equal(expectedCode, code);
    }

    [Theory]
    [InlineData(20000.0, 0.0, 0.0, 0.0, "CoordinateOutOfRange")]  // X 超越安全包络
    [InlineData(0.0, -15000.0, 0.0, 0.0, "CoordinateOutOfRange")] // Y 超越安全包络
    [InlineData(0.0, 0.0, -50.0, 0.0, "CoordinateOutOfRange")]    // Z 负值（低于基准面）
    [InlineData(0.0, 0.0, 0.0, 720.0, "RotationOutOfRange")]      // R 角度超出范围
    public async Task CalibrationSave_OutOfRangeCoordinates_RejectedByTargetGate(
        double x, double y, double z, double r, string expectedCode)
    {
        using var factory = CreateFactory("Manual", "Ready");
        const string userName = "editor-bad-coord";
        const string password = "EditorBadCoord-Passw0rd!";

        await factory.SeedOperatorAsync(
            userName,
            password,
            includeCalibrationRead: true,
            includeCalibrationEdit: true);

        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);
        await ReauthenticateAsync(client, password);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            CreateCommandRequest(Guid.NewGuid(), 1, "A101", (decimal)x, (decimal)y, (decimal)z, (decimal)r));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var code = await ReadProblemCodeAsync(response);
        Assert.Equal(expectedCode, code);
    }

    // =========================================================================
    // 辅助工具方法
    // =========================================================================

    private static DpsWebApplicationFactory CreateFactory(string operatingMode, string runtimeState) =>
        new(
            extraConfiguration: new Dictionary<string, string?>
            {
                ["Runtime:Projection:OperatingMode"] = operatingMode,
                ["Runtime:Projection:RuntimeState"] = runtimeState,
            });

    private static HttpClient CreateClient(DpsWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        await SetAntiforgeryAsync(client);
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(userName, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task ReauthenticateAsync(HttpClient client, string password)
    {
        await SetAntiforgeryAsync(client);
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await SetAntiforgeryAsync(client);
    }

    private static async Task SetAntiforgeryAsync(HttpClient client)
    {
        var antiforgery = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(antiforgery);
        client.DefaultRequestHeaders.Remove(antiforgery.HeaderName);
        client.DefaultRequestHeaders.Add(antiforgery.HeaderName, antiforgery.RequestToken);
    }

    private static CommandRequest CreateCommandRequest(
        Guid commandId,
        long? expectedVersion,
        string targetId,
        decimal x,
        decimal y,
        decimal z,
        decimal r) =>
        new(
            commandId,
            expectedVersion,
            Reason: "对抗性安全实证测试",
            ClientTimestamp: DateTimeOffset.UtcNow,
            Payload: JsonSerializer.SerializeToElement(new CalibrationSavePayload(
                CalibrationTargetType.Station,
                targetId,
                x, y, z, r,
                "对抗性测试更新")));

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(content);
        return doc.RootElement.TryGetProperty("code", out var prop) ? prop.GetString() : null;
    }

    // =========================================================================
    // 8. 全局二次重认证开关测试 (security.reauthentication.enabled)
    // =========================================================================

    [Fact]
    public async Task ReauthenticationSystemConfig_ControlsBootstrapAndCommandEnforcement()
    {
        using var factory = CreateFactory("Manual", "Ready");
        const string userName = "calib-editor-config-toggle";
        const string password = "CalibEditorToggle-Passw0rd!";

        await factory.SeedOperatorAsync(
            userName,
            password,
            includeCalibrationRead: true,
            includeCalibrationEdit: true);

        using var client = CreateClient(factory);
        await LoginAsync(client, userName, password);
        await SetAntiforgeryAsync(client);

        // 1. 默认启用二次重认证：Bootstrap 返回 true，未重认证时提交被拒
        var initialBootstrap = await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap");
        Assert.NotNull(initialBootstrap);
        Assert.True(initialBootstrap.ReauthenticationEnabled);

        var blocked = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            CreateCommandRequest(Guid.NewGuid(), 1, "A101", 100.125m, 200.25m, 300.5m, -15.75m));
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);

        // 2. 通过系统参数禁用全局二次重认证 (security.reauthentication.enabled = false)
        var configStore = factory.Services.GetRequiredService<ISystemConfigStore>();
        var existing = await configStore.FindAsync("security.reauthentication.enabled", CancellationToken.None);
        Assert.NotNull(existing);
        var updated = await configStore.UpdateAsync(
            existing.Code,
            existing.Name,
            "false",
            existing.GroupCode,
            existing.OrderNo,
            existing.Remark,
            "test:admin",
            existing.Version,
            CancellationToken.None);

        var disabledBootstrap = await client.GetFromJsonAsync<BootstrapResponse>("/api/v1/bootstrap");
        Assert.NotNull(disabledBootstrap);
        Assert.False(disabledBootstrap.ReauthenticationEnabled);

        // 无需调用 /api/v1/auth/reauthenticate，直接支持小数坐标提交成功 (202 Accepted)
        var accepted = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            CreateCommandRequest(Guid.NewGuid(), 1, "A101", 100.125m, 200.25m, 300.5m, -15.75m));
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);

        // 3. 重新开启全局二次重认证，策略立即恢复阻断
        await configStore.UpdateAsync(
            updated.Code,
            updated.Name,
            "true",
            updated.GroupCode,
            updated.OrderNo,
            updated.Remark,
            "test:admin",
            updated.Version,
            CancellationToken.None);

        var reenabledBlocked = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.CalibrationSave}",
            CreateCommandRequest(Guid.NewGuid(), 1, "A102", 10m, 20m, 30m, 0m));
        Assert.Equal(HttpStatusCode.Forbidden, reenabledBlocked.StatusCode);
        Assert.Equal("RecentReauthenticationRequired", await ReadProblemCodeAsync(reenabledBlocked));
    }
}
