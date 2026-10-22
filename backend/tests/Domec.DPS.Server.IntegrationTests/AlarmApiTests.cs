using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Contracts.Runtime;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// 报警命令集成测试（R14 第一批）：Acknowledge / Reset 生命周期、
/// 权限门禁、报警不存在、未确认先复位拒绝，以及 Snapshot 投影。
/// </summary>
public sealed class AlarmApiTests
{
    private static AlarmRecord ActiveAlarm(string alarmId, string code = "SideEffectUnknown") => new(
        alarmId, code, "Critical", "Dispatch outcome unknown: no detail", "PLC-01",
        DateTimeOffset.UtcNow, null, null, null, null, AlarmStates.Active, 1);

    private static async Task<AlarmRecord> SeedAlarmAsync(DpsWebApplicationFactory factory, string alarmId)
    {
        var store = factory.Services.GetRequiredService<IAlarmStore>();
        var versionClock = factory.Services.GetRequiredService<IRuntimeVersionClock>();
        var (snapshotVersion, streamSequence) = versionClock.Advance();
        var alarm = ActiveAlarm(alarmId);
        await store.RaiseAsync(alarm, new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence), CancellationToken.None);
        return alarm;
    }

    private static async Task<HttpClient> CreateOperatorClientAsync(
        DpsWebApplicationFactory factory,
        string userName,
        string password,
        bool includeAlarmAcknowledge,
        bool includeAlarmReset)
    {
        await factory.SeedOperatorAsync(userName, password, includeAlarmAcknowledge: includeAlarmAcknowledge, includeAlarmReset: includeAlarmReset);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        await SetAntiforgeryAsync(client);
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(userName, password));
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

    private static async Task<CommandStatusResponse> WaitForTerminalAsync(
        HttpClient client,
        string commandId)
    {
        for (var attempt = 0; attempt < 300; attempt++)
        {
            var status = await client.GetFromJsonAsync<CommandStatusResponse>($"/api/v1/commands/{commandId}");
            if (status is not null && status.State is not
                (CommandState.Accepted or CommandState.Executing or CommandState.Requested or CommandState.Validating))
            {
                return status;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException($"Command {commandId} did not reach a terminal state.");
    }

    private static object AcknowledgeBody(string alarmId) => new
    {
        commandId = Guid.NewGuid(),
        clientTimestamp = DateTimeOffset.UtcNow,
        reason = "operator acknowledge",
        payload = new AlarmAcknowledgePayload(alarmId),
    };

    private static object ResetBody(string alarmId, long expectedVersion) => new
    {
        commandId = Guid.NewGuid(),
        clientTimestamp = DateTimeOffset.UtcNow,
        expectedVersion,
        reason = "fault repaired",
        payload = new AlarmResetPayload(alarmId),
    };

    [Fact]
    public async Task Acknowledge_requires_alarm_acknowledge_permission()
    {
        using var factory = new DpsWebApplicationFactory();
        await SeedAlarmAsync(factory, "ALM-PERM-1");
        // 调用者无 Alarm.Acknowledge 权限。
        var client = await CreateOperatorClientAsync(
            factory, "alarm-operator", "Alarm-Operator-Passw0rd!",
            includeAlarmAcknowledge: false, includeAlarmReset: false);

        using var denied = await client.PostAsJsonAsync(
            "/api/v1/commands/Alarm.Acknowledge",
            AcknowledgeBody("ALM-PERM-1"));

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task Acknowledge_unknown_alarm_is_rejected_at_the_gate()
    {
        using var factory = new DpsWebApplicationFactory();
        var client = await CreateOperatorClientAsync(
            factory, "alarm-ack-operator", "Alarm-Ack-Operator-Passw0rd!",
            includeAlarmAcknowledge: true, includeAlarmReset: false);

        // 目标态证据拒绝在 HTTP 门禁层发生（409 Conflict），不创建命令。
        using var response = await client.PostAsJsonAsync(
            "/api/v1/commands/Alarm.Acknowledge",
            AcknowledgeBody("ALM-MISSING"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("AlarmNotFound", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Acknowledge_advances_active_alarm_to_acknowledged_state()
    {
        using var factory = new DpsWebApplicationFactory();
        var alarm = await SeedAlarmAsync(factory, "ALM-ACK-1");
        var client = await CreateOperatorClientAsync(
            factory, "alarm-ack-op2", "Alarm-Ack-Op2-Passw0rd!",
            includeAlarmAcknowledge: true, includeAlarmReset: false);

        using var accepted = await client.PostAsJsonAsync(
            "/api/v1/commands/Alarm.Acknowledge",
            AcknowledgeBody(alarm.AlarmId));
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);

        var store = factory.Services.GetRequiredService<IAlarmStore>();
        var deadline = DateTime.UtcNow.AddSeconds(15);
        AlarmRecord? current;
        do
        {
            await Task.Delay(100);
            current = await store.FindAsync(alarm.AlarmId, CancellationToken.None);
        }
        while ((current is null || current.Version <= alarm.Version) && DateTime.UtcNow < deadline);

        Assert.NotNull(current);
        Assert.Equal(AlarmStates.Acknowledged, current!.State);
        Assert.NotNull(current.AcknowledgedAt);
    }

    [Fact]
    public async Task Acknowledge_is_idempotent_for_already_acknowledged_alarm()
    {
        using var factory = new DpsWebApplicationFactory();
        var alarm = await SeedAlarmAsync(factory, "ALM-ACK-2");
        var store = factory.Services.GetRequiredService<IAlarmStore>();
        await store.UpdateAsync(
            alarm with { State = AlarmStates.Acknowledged, AcknowledgedAt = DateTimeOffset.UtcNow, Version = alarm.Version + 1 },
            alarm.Version, new RuntimeEventCursor("test", 1, 1), CancellationToken.None);
        var client = await CreateOperatorClientAsync(
            factory, "alarm-ack-op3", "Alarm-Ack-Op3-Passw0rd!",
            includeAlarmAcknowledge: true, includeAlarmReset: false);

        using var replay = await client.PostAsJsonAsync(
            "/api/v1/commands/Alarm.Acknowledge",
            AcknowledgeBody(alarm.AlarmId));
        Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);

        var receipt = await replay.Content.ReadFromJsonAsync<JsonElement>();
        var terminal = await WaitForTerminalAsync(
            client, receipt.GetProperty("commandId").GetString()!);
        Assert.Equal(CommandState.Completed, terminal.State);
    }

    private sealed class ManualRuntimeProjectionReader : IRuntimeProjectionReader
    {
        public ValueTask<RuntimeProjection> GetSnapshotAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(new RuntimeProjection(
                "alarm-test-epoch", 1, 0, DateTimeOffset.UtcNow,
                OperatingMode.Manual.ToString(), RuntimeState.Ready.ToString(),
                ServiceReady: true, OperationalReady: false,
                ["alarm-test"], 0, false, []));
    }

    [Fact]
    public async Task Reset_of_active_alarm_is_rejected_as_not_acknowledged()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IRuntimeProjectionReader>();
            services.AddSingleton<IRuntimeProjectionReader, ManualRuntimeProjectionReader>();
        });
        var alarm = await SeedAlarmAsync(factory, "ALM-RST-1");
        var client = await CreateOperatorClientAsync(
            factory, "alarm-reset-op1", "Alarm-Reset-Op1-Passw0rd!",
            includeAlarmAcknowledge: true, includeAlarmReset: true);
        await SetAntiforgeryAsync(client);
        using var reauthentication = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest("Alarm-Reset-Op1-Passw0rd!"));
        Assert.Equal(HttpStatusCode.OK, reauthentication.StatusCode);

        // 门禁目标态证据在命令创建前拒绝（409），报警保持 Active 不变。
        using var response = await client.PostAsJsonAsync(
            "/api/v1/commands/Alarm.Reset",
            ResetBody(alarm.AlarmId, alarm.Version));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("AlarmNotAcknowledged", problem.GetProperty("code").GetString());

        var store = factory.Services.GetRequiredService<IAlarmStore>();
        var current = (await store.FindAsync(alarm.AlarmId, CancellationToken.None))!;
        Assert.Equal(AlarmStates.Active, current.State);
    }

    [Fact]
    public async Task Reset_of_acknowledged_alarm_completes_and_removes_it_from_active_projection()
    {
        using var factory = new DpsWebApplicationFactory(services =>
        {
            services.RemoveAll<IRuntimeProjectionReader>();
            services.AddSingleton<IRuntimeProjectionReader, ManualRuntimeProjectionReader>();
        });
        var alarm = await SeedAlarmAsync(factory, "ALM-RST-2");
        var store = factory.Services.GetRequiredService<IAlarmStore>();
        await store.UpdateAsync(
            alarm with { State = AlarmStates.Acknowledged, AcknowledgedAt = DateTimeOffset.UtcNow, Version = alarm.Version + 1 },
            alarm.Version, new RuntimeEventCursor("test", 1, 1), CancellationToken.None);
        var client = await CreateOperatorClientAsync(
            factory, "alarm-reset-op2", "Alarm-Reset-Op2-Passw0rd!",
            includeAlarmAcknowledge: true, includeAlarmReset: true);
        await SetAntiforgeryAsync(client);
        using var reauthentication = await client.PostAsJsonAsync(
            "/api/v1/auth/reauthenticate",
            new ReauthenticateRequest("Alarm-Reset-Op2-Passw0rd!"));
        Assert.Equal(HttpStatusCode.OK, reauthentication.StatusCode);

        using var accepted = await client.PostAsJsonAsync(
            "/api/v1/commands/Alarm.Reset",
            ResetBody(alarm.AlarmId, alarm.Version + 1));
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);

        var deadline = DateTime.UtcNow.AddSeconds(15);
        AlarmRecord? current;
        do
        {
            await Task.Delay(100);
            current = await store.FindAsync(alarm.AlarmId, CancellationToken.None);
        }
        while ((current is null || current.Version <= alarm.Version + 1) && DateTime.UtcNow < deadline);

        Assert.NotNull(current);
        Assert.Equal(AlarmStates.Reset, current!.State);
        Assert.Equal(alarm.Version + 2, current.Version);
    }

    [Fact]
    public async Task Active_alarms_are_projected_into_the_runtime_snapshot()
    {
        using var factory = new DpsWebApplicationFactory();
        await SeedAlarmAsync(factory, "ALM-SNAP-1");
        var client = await CreateOperatorClientAsync(
            factory, "alarm-snap-operator", "Alarm-Snap-Operator-Passw0rd!",
            includeAlarmAcknowledge: false, includeAlarmReset: false);

        var store = factory.Services.GetRequiredService<IAlarmStore>();
        var seeded = await store.FindAsync("ALM-SNAP-1", CancellationToken.None);
        Assert.NotNull(seeded);
        var viaStore = await store.ListActiveAsync(50, CancellationToken.None);
        Assert.True(viaStore.Count == 1, $"store active count {viaStore.Count}");
        var allStores = factory.Services.GetServices<IAlarmStore>().ToArray();
        Assert.True(allStores.Length == 1, $"IAlarmStore registrations {allStores.Length}: {string.Join(",", allStores.Select(item => item.GetType().Name))}");

        var snapshot = await client.GetFromJsonAsync<JsonElement>("/api/v1/runtime/snapshot");
        var alarms = snapshot.GetProperty("activeAlarms");
        Assert.True(alarms.GetArrayLength() == 1, $"snapshot alarms {alarms.GetArrayLength()}");
        var first = alarms[0];
        Assert.Equal("ALM-SNAP-1", first.GetProperty("alarmId").GetString());
        Assert.Equal("SideEffectUnknown", first.GetProperty("code").GetString());
        Assert.False(first.GetProperty("acknowledged").GetBoolean());
    }

    [Fact]
    public async Task History_endpoint_returns_filtered_alarms()
    {
        using var factory = new DpsWebApplicationFactory();
        await SeedAlarmAsync(factory, "ALM-HIST-1");
        var client = await CreateOperatorClientAsync(
            factory, "alarm-hist-operator", "Alarm-Hist-Operator-Passw0rd!",
            includeAlarmAcknowledge: false, includeAlarmReset: false);

        // 1. 无参全量查询
        var doc = await client.GetFromJsonAsync<JsonElement>("/api/v1/alarms/history");
        Assert.Equal(JsonValueKind.Array, doc.ValueKind);
        Assert.True(doc.GetArrayLength() >= 1);

        // 2. 匹配查询
        var filteredDoc = await client.GetFromJsonAsync<JsonElement>("/api/v1/alarms/history?keyword=ALM-HIST-1");
        Assert.Equal(JsonValueKind.Array, filteredDoc.ValueKind);
        Assert.Equal(1, filteredDoc.GetArrayLength());
        Assert.Equal("ALM-HIST-1", filteredDoc[0].GetProperty("alarmId").GetString());
        Assert.Equal("PLC-01", filteredDoc[0].GetProperty("source").GetString());
    }
}
