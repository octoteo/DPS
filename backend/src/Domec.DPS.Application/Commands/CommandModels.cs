using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Application.Commands;

public sealed record CommandSubmission(
    Guid CommandId,
    string CommandType,
    long? ExpectedVersion,
    string? Reason,
    DateTimeOffset ClientTimestamp,
    string PayloadJson,
    string ActorUserId,
    string CorrelationId,
    string? TerminalId = null)
{
    public bool CancelBeforeAcceptance { get; init; }
}

public sealed record CommandReceipt(
    Guid CommandId,
    string CorrelationId,
    ProductionCommandStatus State,
    DateTimeOffset AcceptedAt,
    long Version,
    bool Duplicate);

public sealed record CommandExecutionResult(
    ProductionCommandStatus FinalState,
    string? FailureCode = null,
    string? FailureDetail = null,
    ProductionSideEffectPlan? SideEffectPlan = null)
{
    public static CommandExecutionResult Completed() => new(ProductionCommandStatus.Completed);

    public static CommandExecutionResult Failed(string code, string detail) =>
        new(ProductionCommandStatus.Failed, code, detail);

    public static CommandExecutionResult TimedOut(string detail) =>
        new(ProductionCommandStatus.TimedOut, "CommandTimedOut", detail);

    public static CommandExecutionResult Unknown(string detail) =>
        new(ProductionCommandStatus.Unknown, "CommandOutcomeUnknown", detail);

    public static CommandExecutionResult RequiresDispatch(ProductionSideEffectPlan plan) =>
        new(ProductionCommandStatus.Executing, SideEffectPlan: plan);
}

public enum CommandAcceptanceKind
{
    Created,
    Duplicate,
    Conflict,
}

public sealed record CommandAcceptance(CommandAcceptanceKind Kind, ProductionCommand Command);
