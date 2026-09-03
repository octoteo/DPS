using Domec.DPS.Domain.Commands;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Commands;

[SugarTable("command_records")]
internal sealed class CommandRecordEntity
{
    [SugarColumn(ColumnName = "command_id", IsPrimaryKey = true)]
    public string CommandId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "command_type")]
    public string CommandType { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "payload_json")]
    public string PayloadJson { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "payload_hash")]
    public string PayloadHash { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "actor_user_id")]
    public string ActorUserId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "correlation_id")]
    public string CorrelationId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "terminal_id", IsNullable = true)]
    public string? TerminalId { get; set; }

    [SugarColumn(ColumnName = "reason", IsNullable = true)]
    public string? Reason { get; set; }

    [SugarColumn(ColumnName = "expected_version", IsNullable = true)]
    public long? ExpectedVersion { get; set; }

    [SugarColumn(ColumnName = "status")]
    public string Status { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "version")]
    public long Version { get; set; }

    [SugarColumn(ColumnName = "created_at")]
    public string CreatedAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "failure_code", IsNullable = true)]
    public string? FailureCode { get; set; }

    [SugarColumn(ColumnName = "failure_detail", IsNullable = true)]
    public string? FailureDetail { get; set; }

    public static CommandRecordEntity FromDomain(ProductionCommand command) => new()
    {
        CommandId = command.Id.ToString("D"),
        CommandType = command.CommandType,
        PayloadJson = command.PayloadJson,
        PayloadHash = command.PayloadHash,
        ActorUserId = command.ActorUserId,
        CorrelationId = command.CorrelationId,
        TerminalId = command.TerminalId,
        Reason = command.Reason,
        ExpectedVersion = command.ExpectedVersion,
        Status = command.Status.ToString(),
        Version = command.Version,
        CreatedAt = command.CreatedAt.ToString("O"),
        UpdatedAt = command.UpdatedAt.ToString("O"),
        FailureCode = command.FailureCode,
        FailureDetail = command.FailureDetail,
    };

    public ProductionCommand ToDomain() => ProductionCommand.Rehydrate(
        Guid.Parse(CommandId),
        CommandType,
        PayloadJson,
        PayloadHash,
        ActorUserId,
        CorrelationId,
        Reason,
        ExpectedVersion,
        Enum.Parse<ProductionCommandStatus>(Status, ignoreCase: false),
        Version,
        DateTimeOffset.Parse(CreatedAt, System.Globalization.CultureInfo.InvariantCulture),
        DateTimeOffset.Parse(UpdatedAt, System.Globalization.CultureInfo.InvariantCulture),
        FailureCode,
        FailureDetail,
        TerminalId);
}
