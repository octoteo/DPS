namespace Domec.DPS.Identity;

public sealed class DpsIdentityOptions
{
    public const string SectionName = "Persistence:Identity";

    public string DatabasePath { get; init; } = "identity.db";

    public int PasswordRequiredLength { get; init; } = 12;

    public int MaxFailedAccessAttempts { get; init; } = 5;

    public int LockoutMinutes { get; init; } = 15;

    public int BusyTimeoutSeconds { get; init; } = 5;
}
