using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Communication.Abstractions.Auditing;
using Domec.DPS.Communication.Abstractions.Devices;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Devices;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// 设备台账（Task 11）集成测试：草稿保存/激活走 Command Contract（权限/审计/ExpectedVersion）、
/// 非法 Binding 拒绝激活且不影响其他设备、device_write_audit 落库、Health 含设备检查。
/// </summary>
public sealed class DeviceLedgerApiTests
{
    private const string UserName = "device-engineer";
    private const string Password = "Device-Engineer-Passw0rd!";
    private const string ReaderName = "device-observer";
    private const string ReaderPassword = "Device-Observer-Passw0rd!";

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task DeviceLedgerQueryRejectsAnonymousAndSaveEnforcesPermissionReasonAndVersion()
    {
        using var factory = new DpsWebApplicationFactory();
        using var anonymous = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/devices")).StatusCode);

        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true, includeDeviceConfigure: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);

        var seeded = await client.GetFromJsonAsync<DeviceLedgerPageResponse>("/api/v1/devices");
        Assert.NotNull(seeded);
        Assert.Equal(6, seeded.Total);

        await SetAntiforgeryAsync(client);
        using (var missingReason = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerSave}",
            Request(Guid.NewGuid(), null, null, SavePayload("CONVEYOR-TEST-01"))))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingReason.StatusCode);
            Assert.Equal("CommandReasonRequired", await ProblemCodeAsync(missingReason));
        }

        var saveId = Guid.NewGuid();
        using (var saved = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerSave}",
            Request(saveId, null, "add test conveyor", SavePayload("CONVEYOR-TEST-01"))))
        {
            Assert.Equal(HttpStatusCode.Accepted, saved.StatusCode);
        }
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, saveId)).State);

        var page = await client.GetFromJsonAsync<DeviceLedgerPageResponse>("/api/v1/devices");
        Assert.NotNull(page);
        Assert.Equal(7, page.Total);
        var item = Assert.Single(page.Items, d => d.DeviceId == "CONVEYOR-TEST-01");
        Assert.Equal("CONVEYOR-TEST-01", item.DeviceId);
        Assert.Equal(1, item.Revision);
        Assert.Null(item.ActiveRevision);

        using (var versionConflict = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerSave}",
            Request(Guid.NewGuid(), 999, "stale update", SavePayload("CONVEYOR-TEST-01"))))
        {
            Assert.Equal(HttpStatusCode.Conflict, versionConflict.StatusCode);
            Assert.Equal("DeviceVersionConflict", await ProblemCodeAsync(versionConflict));
        }

        // 未授予 Device.Configure 的账户：查询可读（Device.Read），命令被拒（403 PermissionDenied）。
        await factory.SeedOperatorAsync(
            ReaderName, ReaderPassword, includeProductionRead: false, includeDeviceRead: true);
        using var reader = Client(factory);
        await LoginAsync(reader, ReaderName, ReaderPassword);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/v1/devices")).StatusCode);
        await SetAntiforgeryAsync(reader);
        using (var forbidden = await reader.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerSave}",
            Request(Guid.NewGuid(), null, "unauthorized save", SavePayload("CONVEYOR-TEST-01"))))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            Assert.Equal("PermissionDenied", await ProblemCodeAsync(forbidden));
        }
    }

    [Fact]
    public async Task DeviceLedgerActivateCompilesBindingAndLeavesOtherDevicesUntouched()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true, includeDeviceConfigure: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);
        await SetAntiforgeryAsync(client);

        // 设备 A：合法 CustomTcp 绑定；设备 B：缺点位（缺 Speed）的非法绑定。
        var validId = Guid.NewGuid();
        using (var saved = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerSave}",
            Request(validId, null, "valid conveyor draft", SavePayload("CONVEYOR-TEST-01"))))
        {
            Assert.Equal(HttpStatusCode.Accepted, saved.StatusCode);
        }
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, validId)).State);

        var invalidId = Guid.NewGuid();
        using (var saved = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerSave}",
            Request(invalidId, null, "invalid conveyor draft", SavePayload("CONVEYOR-TEST-02", removeSpeedPoint: true))))
        {
            Assert.Equal(HttpStatusCode.Accepted, saved.StatusCode);
        }
        Assert.Equal(CommandState.Completed, (await WaitForTerminalAsync(client, invalidId)).State);

        // 激活要求 Recent Reauthentication（High 风险）。
        using (var noReauth = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerActivate}",
            Request(Guid.NewGuid(), 1, "activate invalid binding", new { deviceId = "CONVEYOR-TEST-02" })))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noReauth.StatusCode);
            Assert.Equal("RecentReauthenticationRequired", await ProblemCodeAsync(noReauth));
        }

        using (var reauthenticate = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest(Password)))
        {
            Assert.Equal(HttpStatusCode.OK, reauthenticate.StatusCode);
        }
        await SetAntiforgeryAsync(client);

        // 非法 Binding：Gate 干跑编译拒绝（409），不激活。
        using (var invalidActivate = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerActivate}",
            Request(Guid.NewGuid(), 1, "activate invalid binding", new { deviceId = "CONVEYOR-TEST-02" })))
        {
            Assert.Equal(HttpStatusCode.Conflict, invalidActivate.StatusCode);
            Assert.Equal("DeviceBindingCompilationFailed", await ProblemCodeAsync(invalidActivate));
        }

        var page = await client.GetFromJsonAsync<DeviceLedgerPageResponse>("/api/v1/devices");
        var invalidDevice = page!.Items.Single(item => item.DeviceId == "CONVEYOR-TEST-02");
        Assert.Null(invalidDevice.ActiveRevision);
        Assert.Null(invalidDevice.ConfigurationSha256);

        // 合法设备激活成功：Revision N+1 + ConfigurationSha256，其他设备不受影响。
        var validActivateId = Guid.NewGuid();
        using (var validActivate = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerActivate}",
            Request(validActivateId, 1, "activate conveyor", new { deviceId = "CONVEYOR-TEST-01" })))
        {
            Assert.Equal(HttpStatusCode.Accepted, validActivate.StatusCode);
        }
        Assert.Equal(
            CommandState.Completed,
            (await WaitForTerminalAsync(client, validActivateId, timeoutSeconds: 60)).State);

        page = await client.GetFromJsonAsync<DeviceLedgerPageResponse>("/api/v1/devices");
        var activated = page!.Items.Single(item => item.DeviceId == "CONVEYOR-TEST-01");
        Assert.Equal(2, activated.Revision);
        Assert.Equal(2, activated.ActiveRevision);
        Assert.False(string.IsNullOrWhiteSpace(activated.ConfigurationSha256));
        invalidDevice = page.Items.Single(item => item.DeviceId == "CONVEYOR-TEST-02");
        Assert.Null(invalidDevice.ActiveRevision);
    }

    [Fact]
    public async Task DeviceWriteAuditRecordPersistsWithExpectedFields()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);

        var recorder = factory.Services.GetRequiredService<IDeviceWriteAuditRecorder>();
        var requestedAt = new DateTimeOffset(2026, 8, 14, 1, 2, 3, TimeSpan.Zero);
        var completedAt = requestedAt.AddMilliseconds(37);
        await recorder.AppendAsync(
            new DeviceWriteAuditEntry(
                "CONVEYOR-01", "Speed", "Write", "12.5", "CustomTcp",
                "corr-test-1", "cmd-test-1", "engineer-1",
                requestedAt, completedAt, 37, "ProtocolSucceeded", "ok"),
            CancellationToken.None);

        await using var connection = new SqliteConnection(
            $"Data Source={Path.Combine(factory.DataRoot, "dps.db")};Mode=ReadOnly");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT device_id, logical_key, operation_kind, value_summary, protocol, correlation_id,
                   command_id, user, requested_at_utc, completed_at_utc, duration_ms,
                   result_transport_status, protocol_status
            FROM device_write_audit WHERE command_id = 'cmd-test-1';
            """;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal("CONVEYOR-01", reader.GetString(0));
        Assert.Equal("Speed", reader.GetString(1));
        Assert.Equal("Write", reader.GetString(2));
        Assert.Equal("12.5", reader.GetString(3));
        Assert.Equal("CustomTcp", reader.GetString(4));
        Assert.Equal("corr-test-1", reader.GetString(5));
        Assert.Equal("cmd-test-1", reader.GetString(6));
        Assert.Equal("engineer-1", reader.GetString(7));
        Assert.Equal(requestedAt.ToString("O"), reader.GetString(8));
        Assert.Equal(completedAt.ToString("O"), reader.GetString(9));
        Assert.Equal(37, reader.GetInt32(10));
        Assert.Equal("ProtocolSucceeded", reader.GetString(11));
        Assert.Equal("ok", reader.GetString(12));
    }

    [Fact]
    public async Task HealthEndpointsIncludeDeviceRuntimeCheckAndEmptyLedgerStaysHealthy()
    {
        using var factory = new DpsWebApplicationFactory();
        using var client = factory.CreateClient();

        // HTTP 端点：空台账时 ready 与 operational 均 Healthy（0 设备不阻塞就绪）。
        foreach (var path in new[] { "/health/service-ready", "/health/operational" })
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // 结构化断言：ready/operational 聚合包含 device-runtime 检查及其全局统计（无敏感字段）。
        var healthService = factory.Services.GetRequiredService<HealthCheckService>();
        foreach (var tag in new[] { "ready", "operational" })
        {
            var report = await healthService.CheckHealthAsync(
                registration => registration.Tags.Contains(tag));
            var entry = Assert.Single(report.Entries, pair => pair.Key == "device-runtime");
            Assert.Equal(HealthStatus.Healthy, entry.Value.Status);
            Assert.Equal(
                0,
                Convert.ToInt32(entry.Value.Data?["totalDevices"], System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(
                0,
                Convert.ToInt32(entry.Value.Data?["readyDevices"], System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public async Task DeviceLedgerQuery_SanitizesSensitiveFieldsInConnectionProfileJson()
    {
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true, includeDeviceConfigure: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);
        await SetAntiforgeryAsync(client);

        var payload = SavePayload("SENSITIVE-DEV-01");
        var connectionProfile = payload["connectionProfile"]!.AsObject();
        var extra = connectionProfile["extraOptions"]!.AsObject();
        extra["password"] = "TopSecretPassword999!";
        extra["token"] = "sensitive_bearer_token";

        var saveId = Guid.NewGuid();
        using var saveResponse = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerSave}",
            Request(saveId, null, "save device with secrets", payload));
        Assert.Equal(HttpStatusCode.Accepted, saveResponse.StatusCode);

        var terminal = await WaitForTerminalAsync(client, saveId);
        Assert.Equal(CommandState.Completed, terminal.State);

        // 查询台账，断言返回的 JSON 中敏感凭据已被脱敏为掩码，绝不泄露明文
        var page = await client.GetFromJsonAsync<DeviceLedgerPageResponse>("/api/v1/devices");
        Assert.NotNull(page);
        var item = Assert.Single(page.Items, d => d.DeviceId == "SENSITIVE-DEV-01");

        Assert.DoesNotContain("TopSecretPassword999!", item.ConnectionProfile);
        Assert.DoesNotContain("sensitive_bearer_token", item.ConnectionProfile);
        Assert.Contains("******", item.ConnectionProfile);
    }

    [Fact]
    public async Task DeviceLedgerQuery_SanitizesDuplicateKeysInConnectionProfileJson_FailClosed()
    {
        // 1. 单元边界验证：重复键脱敏与畸形 JSON 严格 Fail-Closed
        const string duplicateKeysJson = """
        {
            "host": "192.168.1.100",
            "password": "PasswordAlpha!",
            "password": "PasswordBeta!",
            "token": "sensitive-token-123"
        }
        """;
        var sanitizedUnit = Domec.DPS.Server.Endpoints.DeviceEndpoints.SanitizeJson(duplicateKeysJson);
        Assert.DoesNotContain("PasswordAlpha!", sanitizedUnit);
        Assert.DoesNotContain("PasswordBeta!", sanitizedUnit);
        Assert.DoesNotContain("sensitive-token-123", sanitizedUnit);
        Assert.Contains("192.168.1.100", sanitizedUnit);
        Assert.Contains("******", sanitizedUnit);

        // 畸形损坏 JSON 必须 Fail-Closed 返回兜底 "{}"，严禁泄露明文
        const string malformedJson = "{ unclosed bracket, password: \"SecretInMalformedJson\" ";
        var failClosedResult = Domec.DPS.Server.Endpoints.DeviceEndpoints.SanitizeJson(malformedJson);
        Assert.Equal("{}", failClosedResult);
        Assert.DoesNotContain("SecretInMalformedJson", failClosedResult);

        // 2. 端到端 HTTP API 验证：保存含重复键的 ConnectionProfile 并通过查询接口读取
        using var factory = new DpsWebApplicationFactory();
        await factory.SeedOperatorAsync(UserName, Password, includeDeviceRead: true, includeDeviceConfigure: true);
        using var client = Client(factory);
        await LoginAsync(client, UserName, Password);
        await SetAntiforgeryAsync(client);

        var saveId = Guid.NewGuid();
        var rawSaveRequestJson = $$"""
        {
            "commandId": "{{saveId}}",
            "expectedVersion": null,
            "reason": "test duplicate json keys",
            "requestedAt": "{{DateTimeOffset.UtcNow:O}}",
            "payload": {
                "deviceId": "DUPKEY-DEV-01",
                "name": "测试重复键脱敏设备",
                "deviceType": "Conveyor",
                "deviceProfile": "Conveyor.V1",
                "protocol": "CustomTcp",
                "connectionProfile": {
                    "protocol": "CustomTcp",
                    "host": "127.0.0.1",
                    "port": 502,
                    "extraOptions": {
                        "password": "FirstSecret123!",
                        "password": "SecondSecret456!"
                    }
                },
                "bindingProfile": {
                    "profileId": "Conveyor.V1.CustomTcp",
                    "protocol": "CustomTcp",
                    "points": {
                        "Speed": { "kind": "Point", "source": "speed" }
                    },
                    "operations": {}
                },
                "timingProfile": {
                    "requestTimeoutMs": 500,
                    "pollIntervalMs": 200
                },
                "enabled": false,
                "criticality": "Normal"
            }
        }
        """;

        using var content = new StringContent(rawSaveRequestJson, System.Text.Encoding.UTF8, "application/json");
        using var saveResponse = await client.PostAsync(
            $"/api/v1/commands/{CommandTypes.DeviceLedgerSave}",
            content);
        Assert.Equal(HttpStatusCode.Accepted, saveResponse.StatusCode);

        var terminal = await WaitForTerminalAsync(client, saveId);
        Assert.Equal(CommandState.Completed, terminal.State);

        // 查询台账，断言重复 password 均被彻底掩码，无泄露
        var page = await client.GetFromJsonAsync<DeviceLedgerPageResponse>("/api/v1/devices");
        Assert.NotNull(page);
        var item = Assert.Single(page.Items, d => d.DeviceId == "DUPKEY-DEV-01");

        Assert.DoesNotContain("FirstSecret123!", item.ConnectionProfile);
        Assert.DoesNotContain("SecondSecret456!", item.ConnectionProfile);
        Assert.Contains("******", item.ConnectionProfile);
    }

    private static JsonObject SavePayload(
        string deviceId = "CONVEYOR-01",
        bool removeSpeedPoint = false) => new JsonObject
    {
        ["deviceId"] = deviceId,
        ["name"] = $"测试输送线 {deviceId}",
        ["deviceType"] = "Conveyor",
        ["deviceProfile"] = "Conveyor.V1",
        ["protocol"] = "CustomTcp",
        ["connectionProfile"] = new JsonObject
        {
            ["protocol"] = "CustomTcp",
            ["host"] = "127.0.0.1",
            ["port"] = 502,
            ["extraOptions"] = new JsonObject(),
        },
        ["bindingProfile"] = BindingProfileNode(removeSpeedPoint),
        ["timingProfile"] = new JsonObject
        {
            ["requestTimeoutMs"] = 500,
            ["pollIntervalMs"] = 200,
        },
        ["enabled"] = false,
        ["criticality"] = "Normal",
    };

    private static JsonObject BindingProfileNode(bool removeSpeedPoint)
    {
        var points = new JsonObject();
        foreach (var point in ConveyorProfile.Descriptor.Points)
        {
            points[point.Key] = new JsonObject { ["kind"] = "Point", ["source"] = point.Key.ToLowerInvariant() };
        }
        if (removeSpeedPoint)
        {
            points.Remove("Speed");
        }
        return new JsonObject
        {
            ["profileId"] = "Conveyor.V1.CustomTcp",
            ["protocol"] = "CustomTcp",
            ["points"] = points,
            ["operations"] = new JsonObject
            {
                ["Command.Start"] = new JsonObject { ["kind"] = "Operation", ["command"] = "do.start" },
                ["Command.Stop"] = new JsonObject { ["kind"] = "Operation", ["command"] = "do.stop" },
                ["Command.Reset"] = new JsonObject { ["kind"] = "Operation", ["command"] = "do.reset" },
            },
        };
    }

    private static CommandRequest Request<T>(
        Guid commandId,
        long? expectedVersion,
        string? reason,
        T payload) => new(
            commandId,
            expectedVersion,
            reason,
            DateTimeOffset.UtcNow,
            JsonSerializer.SerializeToElement(payload, WebJson));

    private static HttpClient Client(DpsWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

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

    private static async Task<CommandStatusResponse> WaitForTerminalAsync(
        HttpClient client,
        Guid commandId,
        int timeoutSeconds = 20)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        while (true)
        {
            var status = await client.GetFromJsonAsync<CommandStatusResponse>($"/api/v1/commands/{commandId:D}");
            if (status?.State is CommandState.Completed or CommandState.Failed or CommandState.Unknown) return status;
            await Task.Delay(10, timeout.Token);
        }
    }

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return problem.RootElement.GetProperty("code").GetString();
    }
}
