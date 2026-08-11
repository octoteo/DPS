namespace Domec.DPS.Persistence.SqlSugar.Migrations;

public interface IBusinessDatabaseMigrator
{
    Task MigrateAsync(CancellationToken cancellationToken);

    Task ValidateAsync(CancellationToken cancellationToken);

    Task<BusinessSchemaStatus> GetStatusAsync(CancellationToken cancellationToken);
}

public sealed record BusinessSchemaStatus(string Version, bool Writable, string? DisabledReason);
