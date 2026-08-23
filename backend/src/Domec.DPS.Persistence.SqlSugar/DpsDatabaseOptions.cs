namespace Domec.DPS.Persistence.SqlSugar;

public sealed class DpsDatabaseOptions
{
    public const string SectionName = "Persistence:Dps";

    public const string CanonicalFileName = "production.db";

    public const string LegacyFileName = "dps.db";

    public string DatabasePath { get; init; } = CanonicalFileName;

    public int BusyTimeoutSeconds { get; init; } = 5;
}
