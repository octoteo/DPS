using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Server.Hubs;
using Microsoft.EntityFrameworkCore;

namespace Domec.DPS.Server;

internal sealed class UserDisableCommandExecutor(
    IDbContextFactory<DpsIdentityDbContext> contextFactory,
    RuntimeHubConnectionRegistry hubConnections,
    TimeProvider timeProvider) : ISingleWriterCommandExecutor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.UserDisable;

    public async ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        UserDisablePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<UserDisablePayload>(command.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return CommandExecutionResult.Failed("InvalidUserDisablePayload", exception.Message);
        }

        if (payload is null || payload.UserId == Guid.Empty)
        {
            return CommandExecutionResult.Failed(
                "InvalidUserDisablePayload",
                "userId must identify a target user.");
        }

        if (Guid.TryParse(command.ActorUserId, out var actorUserId) && actorUserId == payload.UserId)
        {
            return CommandExecutionResult.Failed(
                "SelfDisableNotAllowed",
                "The current administrator cannot disable their own account.");
        }

        var now = timeProvider.GetUtcNow();
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var user = await context.Users
            .SingleOrDefaultAsync(item => item.Id == payload.UserId, cancellationToken)
            .ConfigureAwait(false);
        if (user is null)
        {
            return CommandExecutionResult.Failed("UserNotFound", $"User '{payload.UserId:D}' was not found.");
        }

        // 单向禁用保持 replay-safe：若进程在 identity.db 提交后、Command 终态落库前退出，
        // 恢复/人工重试不会重新启用账号，且仍会收敛所有残留 Session。
        user.IsDisabled = true;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.ConcurrencyStamp = Guid.NewGuid().ToString("N");
        var activeSessions = await context.Sessions
            .Where(session =>
                session.UserId == payload.UserId &&
                session.RevokedAt == null &&
                session.ExpiresAt > now)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var session in activeSessions)
        {
            session.RevokedAt = now;
            session.ReauthenticatedUntil = null;
            session.Version++;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        // Cookie 在下一次 HTTP 请求即由 identity.db 拒绝；已建立 SignalR 连接在提交后立即中断。
        hubConnections.AbortSession(payload.UserId.ToString("D"), sessionId: null);
        return CommandExecutionResult.Completed();
    }
}
