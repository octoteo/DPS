namespace Domec.DPS.Server.Security;

public enum TransportMode
{
    HttpLan,
    Https,
}

public sealed class SecurityTransportOptions
{
    public const string SectionName = "Security";

    public TransportMode TransportMode { get; init; } = TransportMode.HttpLan;

    public string DataProtectionKeysPath { get; init; } = "data-protection-keys";

    public int SessionLifetimeMinutes { get; init; }

    public TimeSpan SessionLifetime => TimeSpan.FromMinutes(SessionLifetimeMinutes);
}
