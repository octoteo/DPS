using System.Globalization;
using Domec.DPS.Application.Auditing;
using Domec.DPS.Domain.Commands;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Auditing;

internal sealed class SqlSugarCommandAuditReader(ISqlSugarClient database) : ICommandAuditReader
{
    public ValueTask<CommandAuditPage> ReadPageAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, 200);

        var offset = checked((long)(page - 1) * pageSize);
        var total = database.Ado.GetInt("SELECT COUNT(*) FROM command_records;");
        var rows = database.Ado.SqlQuery<CommandAuditRow>(
            """
            SELECT
                command_id AS CommandId,
                command_type AS CommandType,
                status AS State,
                actor_user_id AS ActorUserId,
                reason AS Reason,
                expected_version AS ExpectedVersion,
                version AS Version,
                created_at AS CreatedAt,
                updated_at AS UpdatedAt,
                correlation_id AS CorrelationId,
                failure_code AS FailureCode
            FROM command_records
            ORDER BY updated_at DESC, command_id DESC
            LIMIT @PageSize OFFSET @Offset;
            """,
            new SugarParameter("@PageSize", pageSize),
            new SugarParameter("@Offset", offset));

        IReadOnlyList<CommandAuditItem> items = rows.Select(Map).ToArray();
        return ValueTask.FromResult(new CommandAuditPage(items, page, pageSize, total));
    }

    private static CommandAuditItem Map(CommandAuditRow row)
    {
        if (!Enum.TryParse<ProductionCommandStatus>(row.State, ignoreCase: false, out var state))
        {
            state = ProductionCommandStatus.Unknown;
        }

        return new CommandAuditItem(
            Guid.Parse(row.CommandId),
            row.CommandType,
            state,
            row.ActorUserId,
            row.Reason,
            row.ExpectedVersion,
            row.Version,
            DateTimeOffset.Parse(row.CreatedAt, CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(row.UpdatedAt, CultureInfo.InvariantCulture),
            row.CorrelationId,
            row.FailureCode);
    }

    private sealed class CommandAuditRow
    {
        public string CommandId { get; set; } = string.Empty;
        public string CommandType { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string ActorUserId { get; set; } = string.Empty;
        public string? Reason { get; set; }
        public long? ExpectedVersion { get; set; }
        public long Version { get; set; }
        public string CreatedAt { get; set; } = string.Empty;
        public string UpdatedAt { get; set; } = string.Empty;
        public string CorrelationId { get; set; } = string.Empty;
        public string? FailureCode { get; set; }
    }
}
