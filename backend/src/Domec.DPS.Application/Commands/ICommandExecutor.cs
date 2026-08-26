using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Application.Commands;

public interface ICommandExecutor
{
    string CommandType { get; }

    ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken);
}

/// <summary>
/// 标记会提交生产或配置事实的 Executor。Runtime 必须只在 Production Single Writer 内调用它，
/// 实现不得执行设备或其他外部网络 I/O。
/// </summary>
public interface ISingleWriterCommandExecutor : ICommandExecutor
{
}

public interface ICommandExecutorCatalog
{
    bool TryGet(string commandType, out ICommandExecutor executor);

    IReadOnlyCollection<string> RegisteredCommandTypes { get; }
}
