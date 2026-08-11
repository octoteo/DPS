using Domec.DPS.Application.Commands;
using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Runtime.Commands;

internal sealed class SystemPingCommandExecutor : ICommandExecutor
{
    public string CommandType => CommandTypes.SystemPing;

    public ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(CommandExecutionResult.Completed());
    }
}
