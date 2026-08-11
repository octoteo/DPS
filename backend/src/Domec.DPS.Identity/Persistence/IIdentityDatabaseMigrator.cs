namespace Domec.DPS.Identity.Persistence;

public interface IIdentityDatabaseMigrator
{
    Task MigrateAsync(CancellationToken cancellationToken);

    Task ValidateAsync(CancellationToken cancellationToken);

    Task<IdentitySchemaStatus> GetStatusAsync(CancellationToken cancellationToken);
}

public sealed record IdentitySchemaStatus(string Version, bool Writable, string? DisabledReason);
