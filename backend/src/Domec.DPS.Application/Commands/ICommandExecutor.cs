using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Application.Commands;

public interface ICommandExecutor
{
    string CommandType { get; }

    ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken);
}

public interface ICommandExecutorCatalog
{
    bool TryGet(string commandType, out ICommandExecutor executor);

    IReadOnlyCollection<string> RegisteredCommandTypes { get; }
}
