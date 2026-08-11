using Domec.DPS.Application.Commands;

namespace Domec.DPS.Runtime.Commands;

internal sealed class CommandExecutorCatalog(IEnumerable<ICommandExecutor> executors) : ICommandExecutorCatalog
{
    private readonly IReadOnlyDictionary<string, ICommandExecutor> _executors = executors.ToDictionary(
        executor => executor.CommandType,
        StringComparer.Ordinal);

    public IReadOnlyCollection<string> RegisteredCommandTypes => _executors.Keys.ToArray();

    public bool TryGet(string commandType, out ICommandExecutor executor) =>
        _executors.TryGetValue(commandType, out executor!);
}
