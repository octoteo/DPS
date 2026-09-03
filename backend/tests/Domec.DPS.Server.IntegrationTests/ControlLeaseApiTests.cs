using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Production;
using Domec.DPS.Contracts.Auth;
using Domec.DPS.Contracts.Commands;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Server.IntegrationTests;

/// <summary>
/// R9 控制权 API 测试：租约互斥、Owner 专属操作、Dead-man 过期、
/// ForceTakeover 先阻断旧 Owner、RemoteControlPolicy 关闭拒绝新 Acquire、
/// 客户端自报 TerminalId 被拒（SEC-017）。
/// </summary>
public sealed class ControlLeaseApiTests
{
    private static readonly JsonSerializerOptions IntentOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Http_commands_use_stable_session_terminal_identity_separate_from_correlation()
    {
        using var factory = CreateFactory();
        const string userName = "terminal-trust-operator";
        const string password = "Terminal-Trust-Passw0rd!";
        await factory.SeedOperatorAsync(userName, password, includeProductionRead: false, includeSystemRead: true);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password))).StatusCode);
        token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Remove(token.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);

        var first = await PostPingAsync(factory, client);
        var second = await PostPingAsync(factory, client);

        Assert.False(string.IsNullOrWhiteSpace(first.TerminalId));
        Assert.Equal(first.TerminalId, second.TerminalId);
        Assert.NotEqual(first.CorrelationId, second.CorrelationId);
        Assert.NotEqual(first.CorrelationId, first.TerminalId);
    }

    [Fact]
    public async Task Second_acquire_is_rejected_while_first_owner_holds_the_lease()
    {
        using var factory = CreateFactory();
        var owner = "owner-1";
        var intruder = "owner-2";

        await AcquireAsync(factory, owner, "sess-owner");
        var second = await TryAcquireAsync(factory, intruder, "sess-intruder");

        Assert.Equal(ProductionCommandStatus.Failed, second.Status);
        Assert.Equal("ControlLeaseConflict", second.FailureCode);
    }

    [Fact]
    public async Task Heartbeat_and_release_require_the_owner()
    {
        using var factory = CreateFactory();
        await AcquireAsync(factory, "owner-1", "sess-owner");

        // 非 Owner 心跳被拒。
        var foreign = await SubmitHeartbeatAsync(factory, "intruder", "sess-other");
        Assert.Equal(ProductionCommandStatus.Failed, foreign.Status);
        Assert.Equal("ControlLeaseOwnerMismatch", foreign.FailureCode);

        // Owner 心跳成功。
        var own = await SubmitHeartbeatAsync(factory, "owner-1", "sess-owner");
        Assert.Equal(ProductionCommandStatus.Completed, own.Status);
    }

    [Fact]
    public async Task Expired_lease_rejects_owner_heartbeat_until_new_acquire()
    {
        using var factory = CreateFactoryWithTimeout(1);
        var repository = factory.Services.GetRequiredService<IControlLeaseRepository>();
        await AcquireAsync(factory, "owner-1", "sess-owner");

        // Dead-man：timeout=1s → 等待超过心跳窗口后读时判定过期。
        await Task.Delay(1500);
        var heartbeat = await SubmitHeartbeatAsync(factory, "owner-1", "sess-owner");
        Assert.Equal(ProductionCommandStatus.Failed, heartbeat.Status);
        Assert.Equal("ControlLeaseExpired", heartbeat.FailureCode);

        // 过期后新 Acquire 成功（惰性过期腾出目标）。
        var reacquire = await TryAcquireAsync(factory, "owner-2", "sess-owner-2");
        Assert.Equal(ProductionCommandStatus.Completed, reacquire.Status);
        var lease = await repository.FindCurrentLeaseAsync(CancellationToken.None);
        Assert.NotNull(lease);
        Assert.Equal("owner-2", lease!.OwnerUserId);
    }

    [Fact]
    public async Task Force_takeover_blocks_the_previous_owner()
    {
        using var factory = CreateFactory();
        await AcquireAsync(factory, "owner-1", "sess-owner");

        // 新 Owner 强制接管。
        var takeover = await SubmitForceTakeoverAsync(factory, "owner-2", "sess-owner-2");
        Assert.Equal(ProductionCommandStatus.Completed, takeover.Status);

        // 旧 Owner 心跳被拒（先阻断旧 Owner，MTHMI-009）。
        var oldOwner = await SubmitHeartbeatAsync(factory, "owner-1", "sess-owner");
        Assert.Equal(ProductionCommandStatus.Failed, oldOwner.Status);

        // 新 Owner 心跳成功。
        var newOwner = await SubmitHeartbeatAsync(factory, "owner-2", "sess-owner-2");
        Assert.Equal(ProductionCommandStatus.Completed, newOwner.Status);
    }

    [Fact]
    public async Task Disabled_remote_control_rejects_new_acquire()
    {
        using var factory = CreateFactory();
        await SubmitSetEnabledAsync(factory, false);

        var acquire = await TryAcquireAsync(factory, "owner-1", "sess-owner");
        Assert.Equal(ProductionCommandStatus.Failed, acquire.Status);
        Assert.Equal("RemoteControlDisabled", acquire.FailureCode);
    }

    [Fact]
    public async Task Control_lease_snapshot_requires_production_control_permission()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        using var anonymous = await client.GetAsync("/api/v1/control-lease");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task Control_lease_snapshot_reflects_held_lease_and_dead_man_expiry()
    {
        using var factory = CreateFactoryWithTimeout(1);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        const string userName = "control-authority";
        const string password = "Control-Authority-Passw0rd!";
        await factory.SeedOperatorAsync(
            userName,
            password,
            includeProductionRead: false,
            includeSystemRead: false,
            includeProductionControl: true);
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync(
                "/api/v1/auth/login",
                new LoginRequest(userName, password))).StatusCode);

        // 空 Lease + 策略默认（迁移默认 Enabled=1）。
        var empty = await client.GetFromJsonAsync<JsonElement>("/api/v1/control-lease");
        Assert.False(empty.GetProperty("lease").ValueKind is JsonValueKind.Object);
        Assert.True(empty.GetProperty("remoteControlEnabled").GetBoolean());

        // Acquire 后快照反映 Held 与 Owner。
        await AcquireAsync(factory, "owner-1", "sess-owner");
        var held = await client.GetFromJsonAsync<JsonElement>("/api/v1/control-lease");
        Assert.Equal("Held", held.GetProperty("lease").GetProperty("status").GetString());
        Assert.Equal("owner-1", held.GetProperty("lease").GetProperty("ownerUserId").GetString());
        Assert.Equal("production-control", held.GetProperty("lease").GetProperty("target").GetString());

        // Dead-man：timeout=1s → GET 投影判定 Expired（判定权在 Server，无副作用落库）。
        await Task.Delay(1500);
        var expired = await client.GetFromJsonAsync<JsonElement>("/api/v1/control-lease");
        Assert.Equal("Expired", expired.GetProperty("lease").GetProperty("status").GetString());
        var repository = factory.Services.GetRequiredService<IControlLeaseRepository>();
        var persisted = await repository.FindCurrentLeaseAsync(CancellationToken.None);
        Assert.NotNull(persisted);
        Assert.Equal(ControlLeaseStatus.Held, persisted!.Status);
    }

    [Fact]
    public async Task Client_reported_terminal_id_is_rejected()
    {
        using var factory = CreateFactory();
        var coordinator = factory.Services.GetRequiredService<IProductionCoordinator>();

        // SEC-017：客户端自报 TerminalId 不被信任——executor 显式拒绝。
        var receipt = await coordinator.SubmitAsync(
            new CommandSubmission(
                Guid.NewGuid(),
                CommandTypes.ControlLeaseAcquire,
                null,
                "acquire with forged terminal",
                DateTimeOffset.UtcNow,
                JsonSerializer.Serialize(
                    new { target = "production-control", clientTerminalId = "forged-terminal" },
                    IntentOptions),
                "operator-1",
                "corr-forged-terminal",
                "sess-owner"),
            CancellationToken.None);
        var command = await WaitForTerminalAsync(coordinator, receipt.CommandId);
        Assert.Equal(ProductionCommandStatus.Failed, command.Status);
        Assert.Equal("TerminalTrustRejected", command.FailureCode);
    }

    private static DpsWebApplicationFactory CreateFactory() => new(
        extraConfiguration: new Dictionary<string, string?>
        {
            ["Inspection:OrchestrationEnabled"] = "false",
        });

    private static DpsWebApplicationFactory CreateFactoryWithTimeout(int seconds) => new(
        extraConfiguration: new Dictionary<string, string?>
        {
            ["Inspection:OrchestrationEnabled"] = "false",
            ["ControlLease:HeartbeatTimeoutSeconds"] = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });

    private static async Task AcquireAsync(
        DpsWebApplicationFactory factory, string actor, string sessionTerminalId)
    {
        var result = await TryAcquireAsync(factory, actor, sessionTerminalId);
        Assert.True(
            ProductionCommandStatus.Completed == result.Status,
            $"acquire failed: {result.FailureCode} / {result.FailureDetail}");
    }

    private static async Task<ProductionCommand> TryAcquireAsync(
        DpsWebApplicationFactory factory, string actor, string sessionTerminalId) =>
        await SubmitAsync(factory, CommandTypes.ControlLeaseAcquire, actor, sessionTerminalId, null);

    private static async Task<ProductionCommand> SubmitHeartbeatAsync(
        DpsWebApplicationFactory factory, string actor, string sessionTerminalId) =>
        await SubmitAsync(factory, CommandTypes.ControlLeaseHeartbeat, actor, sessionTerminalId, null);

    private static async Task<ProductionCommand> SubmitForceTakeoverAsync(
        DpsWebApplicationFactory factory, string actor, string sessionTerminalId) =>
        await SubmitAsync(factory, CommandTypes.ControlLeaseForceTakeover, actor, sessionTerminalId, "operator takeover");

    private static async Task<ProductionCommand> SubmitSetEnabledAsync(
        DpsWebApplicationFactory factory, bool enabled) =>
        await SubmitAsync(
            factory, CommandTypes.RemoteControlSetEnabled, "supervisor", "sess-supervisor",
            "policy change", enabled: enabled);

    private static async Task<ProductionCommand> SubmitAsync(
        DpsWebApplicationFactory factory,
        string commandType,
        string actor,
        string sessionTerminalId,
        string? reason,
        bool? enabled = null,
        string? reasonOverride = null)
    {
        var coordinator = factory.Services.GetRequiredService<IProductionCoordinator>();
        var attempt = 0;
        var payload = enabled is null
            ? JsonSerializer.Serialize(new { target = "production-control" }, IntentOptions)
            : JsonSerializer.Serialize(new { target = "production-control", enabled }, IntentOptions);
        CommandReceipt receipt;
        while (true)
        {
            try
            {
                receipt = await coordinator.SubmitAsync(
                    new CommandSubmission(
                        Guid.NewGuid(),
                        commandType,
                        null,
                        reasonOverride ?? reason,
                        DateTimeOffset.UtcNow,
                        payload,
                        actor,
                        $"corr-{Guid.NewGuid():N}",
                        sessionTerminalId),
                    CancellationToken.None);
                break;
            }
            catch (TaskCanceledException) when (attempt < 5)
            {
                attempt++;
                await Task.Delay(200);
            }
        }
        return await WaitForTerminalAsync(coordinator, receipt.CommandId);
    }

    private static async Task<ProductionCommand> WaitForTerminalAsync(
        IProductionCoordinator coordinator, Guid commandId)
    {
        for (var attempt = 0; attempt < 1500; attempt++)
        {
            var command = await coordinator.FindAsync(commandId, CancellationToken.None);
            if (command is not null && command.Status is not
                (ProductionCommandStatus.Accepted or ProductionCommandStatus.Executing))
            {
                return command;
            }
            await Task.Delay(10);
        }
        throw new TimeoutException($"Command {commandId} did not reach a terminal state.");
    }

    private static async Task<ProductionCommand> PostPingAsync(
        DpsWebApplicationFactory factory,
        HttpClient client)
    {
        var commandId = Guid.NewGuid();
        using var response = await client.PostAsJsonAsync(
            $"/api/v1/commands/{CommandTypes.SystemPing}",
            new CommandRequest(
                commandId,
                null,
                null,
                DateTimeOffset.UtcNow,
                JsonSerializer.SerializeToElement(new { })));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return await WaitForTerminalAsync(
            factory.Services.GetRequiredService<IProductionCoordinator>(),
            commandId);
    }
}
