namespace Domec.DPS.Persistence.SqlSugar;

public sealed class DpsDatabaseOptions
{
    public const string SectionName = "Persistence:Dps";

    public string DatabasePath { get; init; } = "dps.db";

    public int BusyTimeoutSeconds { get; init; } = 5;
}
