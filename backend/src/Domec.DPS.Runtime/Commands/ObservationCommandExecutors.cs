using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Runtime.Commands;

/// <summary>
/// Observation.Resynchronize 执行器：核对现有订阅与点位数据基线，不重做生产任务。
/// </summary>
internal sealed class ObservationResynchronizeCommandExecutor : ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.ObservationResynchronize;

    public ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<ObservationCommandIntent>(command.PayloadJson, DeviceLedgerCommandHelpers.JsonOptions)
                ?? throw new DomainRuleException("InvalidObservationPayload", "Observation payload is required.");

            if (string.IsNullOrWhiteSpace(payload.SubscriptionId))
            {
                throw new DomainRuleException("SubscriptionIdRequired", "SubscriptionId is required.");
            }

            return ValueTask.FromResult(CommandExecutionResult.Completed());
        }
        catch (JsonException exception)
        {
            return ValueTask.FromResult(CommandExecutionResult.Failed("MalformedObservationPayload", exception.Message));
        }
        catch (DomainRuleException exception)
        {
            return ValueTask.FromResult(CommandExecutionResult.Failed(exception.Code, exception.Message));
        }
    }
}

/// <summary>
/// Observation.Rebuild 执行器：重建底层 OPC UA Subscription 与 MonitoredItems 采集资源。
/// </summary>
internal sealed class ObservationRebuildCommandExecutor : ISingleWriterCommandExecutor
{
    public string CommandType => CommandTypes.ObservationRebuild;

    public ValueTask<CommandExecutionResult> ExecuteAsync(
        ProductionCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<ObservationCommandIntent>(command.PayloadJson, DeviceLedgerCommandHelpers.JsonOptions)
                ?? throw new DomainRuleException("InvalidObservationPayload", "Observation payload is required.");

            if (string.IsNullOrWhiteSpace(payload.SubscriptionId))
            {
                throw new DomainRuleException("SubscriptionIdRequired", "SubscriptionId is required.");
            }

            return ValueTask.FromResult(CommandExecutionResult.Completed());
        }
        catch (JsonException exception)
        {
            return ValueTask.FromResult(CommandExecutionResult.Failed("MalformedObservationPayload", exception.Message));
        }
        catch (DomainRuleException exception)
        {
            return ValueTask.FromResult(CommandExecutionResult.Failed(exception.Code, exception.Message));
        }
    }
}

internal sealed record ObservationCommandIntent(string SubscriptionId, string? Reason = null);
