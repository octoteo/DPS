using Domec.DPS.Domain.Commands;
using Domec.DPS.Application.Runtime;

namespace Domec.DPS.Application.Commands;

public interface ICommandStore
{
    ValueTask<CommandAcceptance> AcceptAsync(
        ProductionCommand command,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask UpdateAsync(
        ProductionCommand command,
        string eventType,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken);

    ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken);

    ValueTask<ActiveCommandPage> GetActiveAsync(int limit, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<ProductionCommand>> GetRecoveryCandidatesAsync(
        int batchSize,
        CancellationToken cancellationToken);
}

public sealed record ActiveCommandPage(
    IReadOnlyList<ProductionCommand> Commands,
    int TotalCount)
{
    public bool Truncated => Commands.Count < TotalCount;
}
