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
        if (payload.RootElement.ValueKind != JsonValueKind.Object ||
            !payload.RootElement.TryGetProperty("conveyorPoint", out var point) ||
            string.IsNullOrWhiteSpace(point.GetString()))
        {
            return;
        }

        var key = Prefix + point.GetString();
        var high = payload.RootElement.GetProperty("kind").GetString() != InspectionSignalKinds.ConveyorReset;
        var cycleText = payload.RootElement.TryGetProperty("cycleId", out var cycleProp) &&
                        cycleProp.ValueKind == JsonValueKind.String &&
                        Guid.TryParse(cycleProp.GetString(), out var cycleId)
            ? cycleId.ToString("D")
            : command.CreatedAt.ToString("O");
        var position = high ? 1L : 0L;
        client.Ado.ExecuteCommand("""
            INSERT INTO inspection_seq_cursors(cursor_key, last_seq, updated_at)
            VALUES (@key, @position, @cycleText)
            ON CONFLICT(cursor_key) DO UPDATE SET last_seq = excluded.last_seq, updated_at = excluded.updated_at
            """, new { key, position, cycleText });
    }

    public ValueTask<bool> HasWritebackAsync(Guid requestId, Guid resultId, string intentType, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // 称重身份拒绝会由请求命令直接回写；采集成功路径由结果命令回写。
        // 写回只要离开 Staged（含 Completed 与远端/协议失败/未知终态）即允许 PLC 复位，避免单次写回失败永久卡死工位。
        string[] commands = [requestId.ToString("D"), resultId.ToString("D")];
        return ValueTask.FromResult(database.Queryable<ProductionIntentEntity>().Any(intent =>
            commands.Contains(intent.CommandId) && intent.IntentType == intentType && intent.Status != "Staged"));
    }

    public ValueTask<IReadOnlyList<ConveyorCheckpoint>> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rows = database.Queryable<InspectionSeqCursorEntity>().Where(row => row.CursorKey.StartsWith(Prefix)).ToList();
        return ValueTask.FromResult<IReadOnlyList<ConveyorCheckpoint>>(rows.Select(row =>
            new ConveyorCheckpoint(
                row.CursorKey[Prefix.Length..],
                row.LastSeq != 0,
                Guid.TryParse(row.UpdatedAt, out var cycleId) ? cycleId : null)).ToArray());
    }
}