using System.Text.Json;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Commands;

namespace Domec.DPS.Persistence.SqlSugar.Commands;

internal static class CommandRealtimeOutboxFactory
{
    public static OutboxEventEntity Create(
        ProductionCommand command,
        string eventType,
        RuntimeEventCursor cursor,
        object? extension = null) => new()
    {
        EventId = Guid.NewGuid().ToString("D"),
        AggregateId = command.Id.ToString("D"),
        AggregateType = "ProductionCommand",
        EventType = eventType,
        PayloadJson = SerializePayload(command, extension),
        OccurredAt = command.UpdatedAt.ToString("O"),
        ServerEpoch = cursor.ServerEpoch,
        SnapshotVersion = cursor.SnapshotVersion,
        StreamSequence = cursor.StreamSequence,
        Attempts = 0,
    };

    private static string SerializePayload(ProductionCommand command, object? extension) =>
        extension is null
            ? JsonSerializer.Serialize(new
            {
                commandId = command.Id,
                command.CommandType,
                status = command.Status.ToString(),
                command.Version,
                updatedAt = command.UpdatedAt,
                command.CorrelationId,
                command.FailureCode,
                command.FailureDetail,
            })
            : JsonSerializer.Serialize(new
            {
                commandId = command.Id,
                command.CommandType,
                status = command.Status.ToString(),
                command.Version,
                updatedAt = command.UpdatedAt,
                command.CorrelationId,
                command.FailureCode,
                command.FailureDetail,
                extension,
            });
}
