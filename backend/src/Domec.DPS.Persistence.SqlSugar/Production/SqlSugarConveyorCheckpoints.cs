using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Production;
using Domec.DPS.Domain.Commands;
using Domec.DPS.Persistence.SqlSugar.Commands;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Production;

internal sealed class SqlSugarConveyorCheckpoints(ISqlSugarClient database) : IConveyorCheckpointReader
{
    private const string Prefix = "conveyor-edge/";

    // 调用方持有命令受理事务，边沿与可恢复命令一起提交。
    internal static void Record(ISqlSugarClient client, ProductionCommand command)
    {
        if (command.CommandType != CommandTypes.InspectionProcessSignal || command.ActorUserId != "system:inspection")
        {
            return;
        }

        using var payload = JsonDocument.Parse(command.PayloadJson);
        if (payload.RootElement.ValueKind != JsonValueKind.Object || !payload.RootElement.TryGetProperty("conveyorPoint", out var point))
        {
            return;
        }

        var key = Prefix + point.GetString();
        var seq = payload.RootElement.GetProperty("seq").GetInt64();
        var high = payload.RootElement.GetProperty("kind").GetString() != InspectionSignalKinds.ConveyorReset;
        // 相同周期先受理高再受理低，低电平归档后旧请求无法重新打开周期。
        var position = checked(seq * 2 + (high ? 0 : 1));
        client.Ado.ExecuteCommand("""
            INSERT INTO inspection_seq_cursors(cursor_key, last_seq, updated_at)
            VALUES (@key, @position, @at)
            ON CONFLICT(cursor_key) DO UPDATE SET last_seq = excluded.last_seq, updated_at = excluded.updated_at
            WHERE excluded.last_seq > inspection_seq_cursors.last_seq
            """, new { key, position, at = command.CreatedAt.ToString("O") });
    }

    public ValueTask<bool> HasWritebackAsync(Guid requestId, Guid resultId, string intentType, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // 称重身份拒绝会由请求命令直接回写；采集成功路径由结果命令回写。
        string[] commands = [requestId.ToString("D"), resultId.ToString("D")];
        return ValueTask.FromResult(database.Queryable<ProductionIntentEntity>().Any(intent =>
            commands.Contains(intent.CommandId) && intent.IntentType == intentType && intent.Status == "Completed"));
    }

    public ValueTask<IReadOnlyList<ConveyorCheckpoint>> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rows = database.Queryable<InspectionSeqCursorEntity>().Where(row => row.CursorKey.StartsWith(Prefix)).ToList();
        return ValueTask.FromResult<IReadOnlyList<ConveyorCheckpoint>>(rows.Select(row =>
            new ConveyorCheckpoint(row.CursorKey[Prefix.Length..], row.LastSeq / 2, row.LastSeq % 2 == 0)).ToArray());
    }
}
