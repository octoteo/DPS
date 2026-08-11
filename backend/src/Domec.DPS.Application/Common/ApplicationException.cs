namespace Domec.DPS.Application.Common;

public abstract class DpsApplicationException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class CommandConflictException(string message)
    : DpsApplicationException("CommandIdPayloadMismatch", message);

public sealed class CommandNotFoundException(Guid commandId)
    : DpsApplicationException("CommandNotFound", $"Command '{commandId}' was not found.");

public sealed class QueueCapacityExceededException()
    : DpsApplicationException("QueueCapacityExceeded", "The production command queue is full.");

public sealed class UnsupportedCommandException(string commandType)
    : DpsApplicationException("UnsupportedCommandType", $"Command type '{commandType}' is not registered.");
