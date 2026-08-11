namespace Domec.DPS.Server;

public enum DatabaseStartupMode
{
    ValidateOnly,
    Migrate,
}

public sealed class DatabaseStartupOptions
{
    public const string SectionName = "DatabaseStartup";

    public DatabaseStartupMode Mode { get; init; } = DatabaseStartupMode.ValidateOnly;
}
