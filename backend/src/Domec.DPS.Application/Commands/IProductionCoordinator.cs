using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Application.Commands;

public interface IProductionCoordinator
{
    ValueTask<CommandReceipt> SubmitAsync(CommandSubmission submission, CancellationToken cancellationToken);

    ValueTask<ProductionCommand?> FindAsync(Guid commandId, CancellationToken cancellationToken);

    ValueTask<CommandExecutionResult> ExecuteCommandAsync(
        Guid commandId,
        CancellationToken cancellationToken);

    ValueTask RecordOutcomeAsync(
        Guid commandId,
        CommandExecutionResult result,
        CancellationToken cancellationToken);

    ValueTask RecordSideEffectResultAsync(
        SideEffectDispatchResult result,
        CancellationToken cancellationToken);
}
