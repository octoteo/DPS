namespace Domec.DPS.Persistence.SqlSugar;

public sealed class DpsDatabaseOptions
{
    public const string SectionName = "Persistence:Dps";

    public const string CanonicalFileName = "production.db";

    public const string LegacyFileName = "dps.db";

    public const string TelemetryFileName = "telemetry.db";

    public string DatabasePath { get; init; } = CanonicalFileName;

    public string TelemetryDatabasePath { get; init; } = TelemetryFileName;

    public int BusyTimeoutSeconds { get; init; } = 5;
}
