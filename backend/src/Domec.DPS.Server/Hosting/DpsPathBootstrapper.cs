using Domec.DPS.Identity;
using Domec.DPS.Persistence.SqlSugar;
using Domec.DPS.Server.Security;

namespace Domec.DPS.Server.Hosting;

internal static class DpsPathBootstrapper
{
    private const string DataRootKey = "Paths:DataRoot";

    public static void Resolve(IConfiguration configuration, IHostEnvironment environment)
    {
        var dataRoot = ResolveDataRoot(configuration[DataRootKey], environment);
        Directory.CreateDirectory(dataRoot);

        var configuredBusinessDatabase =
            configuration[$"{DpsDatabaseOptions.SectionName}:DatabasePath"] ??
            DpsDatabaseOptions.CanonicalFileName;
        var resolvedBusinessDatabase = ResolveUnderDataRoot(dataRoot, configuredBusinessDatabase);
        var legacyBusinessDatabase = Path.Combine(dataRoot, DpsDatabaseOptions.LegacyFileName);
        if (string.Equals(
                configuredBusinessDatabase,
                DpsDatabaseOptions.CanonicalFileName,
                StringComparison.OrdinalIgnoreCase) &&
            !File.Exists(resolvedBusinessDatabase) &&
            File.Exists(legacyBusinessDatabase))
        {
            resolvedBusinessDatabase = legacyBusinessDatabase;
        }

        configuration[$"{DpsDatabaseOptions.SectionName}:DatabasePath"] = resolvedBusinessDatabase;
        configuration[$"{DpsIdentityOptions.SectionName}:DatabasePath"] = ResolveUnderDataRoot(
            dataRoot,
            configuration[$"{DpsIdentityOptions.SectionName}:DatabasePath"] ?? "identity.db");
        configuration[$"{SecurityTransportOptions.SectionName}:DataProtectionKeysPath"] = ResolveUnderDataRoot(
            dataRoot,
            configuration[$"{SecurityTransportOptions.SectionName}:DataProtectionKeysPath"] ?? "data-protection-keys");
        configuration[DataRootKey] = dataRoot;
    }

    private static string ResolveDataRoot(string? configuredPath, IHostEnvironment environment)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return Path.GetFullPath(configuredPath, environment.ContentRootPath);
        }

        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Domec",
                "DPS");
        }

        return Path.Combine(environment.ContentRootPath, "data");
    }

    private static string ResolveUnderDataRoot(string dataRoot, string configuredPath) =>
        Path.IsPathFullyQualified(configuredPath)
            ? Path.GetFullPath(configuredPath)
            : Path.GetFullPath(configuredPath, dataRoot);
}
