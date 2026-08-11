using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domec.DPS.Contracts.Audit;
using Domec.DPS.Contracts.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class CommandAuditHistoryTests
{
    [Fact]
    public async Task CommandAuditHistoryRequiresPermissionAndReturnsStableSanitizedPages()
    {
        using var factory = new DpsWebApplicationFactory();
        using var anonymous = CreateClient(factory);
        _ = await anonymous.GetStringAsync("/api/v1/bootstrap");
        await SeedCommandsAsync(factory);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.GetAsync("/api/v1/audit/commands?page=1&pageSize=2")).StatusCode);

        const string noPermissionUser = "audit-denied";
        const string noPermissionPassword = "Audit-Denied-Passw0rd!";
        await factory.SeedOperatorAsync(
            noPermissionUser,
            noPermissionPassword,
            includeProductionRead: false,
            includeSystemRead: false);
        using var denied = CreateClient(factory);
        await LoginAsync(denied, noPermissionUser, noPermissionPassword);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await denied.GetAsync("/api/v1/audit/commands?page=1&pageSize=2")).StatusCode);

        const string auditorUser = "audit-reader";
        const string auditorPassword = "Audit-Reader-Passw0rd!";
        await factory.SeedOperatorAsync(
            auditorUser,
            auditorPassword,
            includeProductionRead: false,
            includeSystemRead: false,
            includeAuditRead: true);
        using var auditor = CreateClient(factory);
        await LoginAsync(auditor, auditorUser, auditorPassword);

        using var firstResponse = await auditor.GetAsync("/api/v1/audit/commands?page=1&pageSize=2");
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        var firstJson = await firstResponse.Content.ReadAsStringAsync();
        var first = JsonSerializer.Deserialize<CommandAuditPageResponse>(firstJson, WebJson);
        Assert.NotNull(first);
        Assert.Equal(3, first.Total);
        Assert.Equal(2, first.Items.Count);
        Assert.Equal("audit-correlation-3", first.Items[0].CorrelationId);
        Assert.DoesNotContain("DO-NOT-EXPOSE", firstJson, StringComparison.Ordinal);
        Assert.DoesNotContain("raw-device-detail", firstJson, StringComparison.Ordinal);
        Assert.DoesNotContain("payload", firstJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("failureDetail", firstJson, StringComparison.OrdinalIgnoreCase);

        var second = await auditor.GetFromJsonAsync<CommandAuditPageResponse>(
            "/api/v1/audit/commands?page=2&pageSize=2",
            WebJson);
        Assert.NotNull(second);
        Assert.Single(second.Items);
        Assert.Empty(first.Items.Select(item => item.CommandId).Intersect(second.Items.Select(item => item.CommandId)));

        var defaultPage = await auditor.GetFromJsonAsync<CommandAuditPageResponse>(
            "/api/v1/audit/commands",
            WebJson);
        Assert.Equal(1, defaultPage?.Page);
        Assert.Equal(50, defaultPage?.PageSize);

        using var invalid = await auditor.GetAsync("/api/v1/audit/commands?page=0&pageSize=201");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("application/problem+json", invalid.Content.Headers.ContentType?.MediaType);
    }

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private static HttpClient CreateClient(DpsWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryTokenResponse>("/api/v1/security/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Remove(token.HeaderName);
        client.DefaultRequestHeaders.Add(token.HeaderName, token.RequestToken);
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(userName, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task SeedCommandsAsync(DpsWebApplicationFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ISqlSugarClient>();
        for (var index = 1; index <= 3; index++)
        {
            database.Ado.ExecuteCommand(
                """
                INSERT INTO command_records(
                    command_id, command_type, payload_json, payload_hash, actor_user_id,
                    correlation_id, reason, expected_version, status, version, created_at,
                    updated_at, failure_code, failure_detail)
                VALUES (
                    @CommandId, 'System.Ping', @Payload, 'HASH', 'source-user',
                    @CorrelationId, 'scheduled audit proof', NULL, 'Completed', 3, @CreatedAt,
                    @UpdatedAt, NULL, @FailureDetail);
                """,
                new SugarParameter("@CommandId", Guid.NewGuid().ToString("D")),
                new SugarParameter("@Payload", $"{{\"secret\":\"DO-NOT-EXPOSE-{index}\"}}"),
                new SugarParameter("@CorrelationId", $"audit-correlation-{index}"),
                new SugarParameter("@CreatedAt", $"2026-08-11T00:00:0{index}.0000000+00:00"),
                new SugarParameter("@UpdatedAt", $"2026-08-11T00:00:0{index}.0000000+00:00"),
                new SugarParameter("@FailureDetail", $"raw-device-detail-{index}"));
        }
    }
}
