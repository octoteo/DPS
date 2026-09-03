using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Domec.DPS.Server.Security;

internal sealed class UserDisableGateEvidenceProvider(
    IDbContextFactory<DpsIdentityDbContext> contextFactory) : ICommandTargetGateEvidenceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string CommandType => CommandTypes.UserDisable;

    public async ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken)
    {
        UserDisablePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<UserDisablePayload>(request.PayloadJson, JsonOptions);
        }
        catch (JsonException exception)
        {
            return Deny("InvalidUserDisablePayload", exception.Message);
        }

        if (payload is null || payload.UserId == Guid.Empty)
        {
            return Deny("InvalidUserDisablePayload", "userId must identify a target user.");
        }

        if (Guid.TryParse(request.ActorUserId, out var actorUserId) && actorUserId == payload.UserId)
        {
            return Deny("SelfDisableNotAllowed", "The current administrator cannot disable their own account.");
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var target = await context.Users
            .AsNoTracking()
            .Where(user => user.Id == payload.UserId)
            .Select(user => new { user.IsDisabled })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (target is null)
        {
            return Deny("UserNotFound", $"User '{payload.UserId:D}' was not found.");
        }

        if (target.IsDisabled)
        {
            return Deny("UserAlreadyDisabled", $"User '{payload.UserId:D}' is already disabled.");
        }

        return CommandTargetGateEvidence.NotRequired;
    }

    private static CommandTargetGateEvidence Deny(string code, string reason) => new(
        GoodFreshDeviceEvidence: true,
        TargetStateEvidence: false,
        Code: code,
        DisabledReason: reason,
        RecoveryHint: "Reload the authoritative user projection and submit a new CommandId.");
}
