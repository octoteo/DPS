namespace Domec.DPS.Domain.Commands;

public enum ProductionCommandStatus
{
    Requested,
    Validating,
    Accepted,
    Executing,
    Completed,
    Rejected,
    Failed,
    TimedOut,
    Cancelled,
    Unknown,
}
