using System.Text.Json;
using Domec.DPS.Contracts;

namespace Domec.DPS.Contract.Tests;

public sealed class ContractManifestTests
{
    [Fact]
    public void Manifest_is_copied_to_test_output_and_is_valid_json()
    {
        string path = ManifestPath();

        Assert.True(File.Exists(path), $"Contract manifest was not copied to '{path}'.");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal("DPS", document.RootElement.GetProperty("product").GetString());
        Assert.Equal(
            "Active engineering baseline",
            document.RootElement.GetProperty("status").GetString());
        Assert.Equal(
            "active-engineering-baseline",
            document.RootElement.GetProperty("freezeStatus").GetString());
    }

    [Fact]
    public void Manifest_release_conditions_are_machine_verifiable_and_fail_closed()
    {
        using JsonDocument document = OpenManifest();
        var conditions = document.RootElement.GetProperty("releaseConditions")
            .EnumerateArray()
            .Select(item => item.GetString()!)
            .ToArray();

        Assert.Contains("Full verification PASS", conditions);
        Assert.Contains("Production-blocking items in tbc-register.json closed", conditions);
        Assert.DoesNotContain(conditions, item => item.Contains("approval", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(conditions, item => item.Contains("sign-off", StringComparison.OrdinalIgnoreCase));
        var candidateDate = document.RootElement.GetProperty("candidateDate").GetString();
        Assert.False(string.IsNullOrWhiteSpace(candidateDate));
    }

    [Fact]
    public void Manifest_versions_match_csharp_contract_versions_exactly()
    {
        using JsonDocument document = OpenManifest();
        JsonElement root = document.RootElement;

        Assert.Equal(
            ContractVersions.Api,
            root.GetProperty("api").GetProperty("contractVersion").GetString());
        Assert.Equal(
            ContractVersions.Realtime,
            root.GetProperty("realtime").GetProperty("contractVersion").GetString());
    }

    [Fact]
    public void Manifest_public_routes_and_release_mismatch_behavior_are_stable()
    {
        using JsonDocument document = OpenManifest();
        JsonElement root = document.RootElement;

        Assert.Equal("/api/v1", root.GetProperty("api").GetProperty("basePath").GetString());
        Assert.Equal(1, root.GetProperty("api").GetProperty("routeMajor").GetInt32());
        Assert.Equal("/hubs/dps", root.GetProperty("realtime").GetProperty("hubPath").GetString());
        Assert.Contains(
            "/hubs/runtime",
            root.GetProperty("realtime").GetProperty("legacyHubPaths")
                .EnumerateArray()
                .Select(item => item.GetString()));
        Assert.Equal("RuntimeEvent", root.GetProperty("realtime").GetProperty("clientMethod").GetString());
        var deliveryReadiness = root.GetProperty("realtime").GetProperty("deliveryReadiness");
        Assert.Equal(
            "required",
            deliveryReadiness.GetProperty("bootstrapAndSnapshotProjection").GetString());
        Assert.True(deliveryReadiness.GetProperty("hubAdmissionRequiresReady").GetBoolean());
        Assert.True(deliveryReadiness.GetProperty("activeConnectionsRevokedWhenUnready").GetBoolean());
        Assert.Equal("blocked-503", deliveryReadiness.GetProperty("newCommandsWhenUnready").GetString());
        Assert.Equal(15_000, deliveryReadiness.GetProperty("staleAfterMilliseconds").GetInt32());
        Assert.Equal(
            "required",
            root.GetProperty("releaseCompatibility").GetProperty("productionReleaseIdMatch").GetString());
        Assert.Equal(
            "VersionMismatch",
            root.GetProperty("releaseCompatibility").GetProperty("mismatchState").GetString());
        Assert.Equal(
            "blocked",
            root.GetProperty("releaseCompatibility").GetProperty("highRiskCommandsWhenMismatch").GetString());
    }

    [Fact]
    public void Manifest_uses_the_canonical_site_contract_range()
    {
        using JsonDocument document = OpenManifest();
        JsonElement siteContract = document.RootElement.GetProperty("siteContract");

        Assert.Equal("SITE-001..SITE-021", siteContract.GetProperty("canonicalIds").GetString());
        Assert.Equal("TODO_SITE_CONFIRMATION", siteContract.GetProperty("status").GetString());
        Assert.Equal("tbc-register.json", siteContract.GetProperty("tbcRegister").GetString());
    }

    [Fact]
    public void Manifest_uses_stable_canonical_source_paths()
    {
        using JsonDocument document = OpenManifest();
        var paths = document.RootElement.GetProperty("sourceDocuments")
            .EnumerateArray()
            .Select(item => item.GetProperty("path").GetString()!)
            .ToArray();

        Assert.Equal(5, paths.Length);
        Assert.Contains("../docs/product/prd.md", paths);
        Assert.Contains("../docs/product/features/recipe.md", paths);
        Assert.Contains("../docs/architecture/sad.md", paths);
        Assert.Contains("../docs/architecture/core-business.md", paths);
        Assert.Contains("../docs/architecture/device-communication.md", paths);
        Assert.All(document.RootElement.GetProperty("sourceDocuments").EnumerateArray(),
            item => Assert.Equal("active", item.GetProperty("status").GetString()));
    }

    [Fact]
    public void Manifest_declares_persisted_session_authority_and_bounded_reauthentication()
    {
        using JsonDocument document = OpenManifest();
        JsonElement authentication = document.RootElement.GetProperty("authentication");

        Assert.Equal(
            "identity-db-persisted-session",
            authentication.GetProperty("sessionAuthority").GetString());
        Assert.Equal(
            "signed-projection-validated-on-every-request",
            authentication.GetProperty("cookieRole").GetString());
        Assert.Equal(
            "identity-db-authoritative",
            authentication.GetProperty("workstationLock").GetString());
        Assert.Equal(
            "TODO_SITE_CONFIRMATION",
            authentication.GetProperty("sessionLifetimeMinutes").GetString());
        Assert.Equal(15, authentication.GetProperty("runtimeHubRevalidationSeconds").GetInt32());
        Assert.Equal(
            "identity-password-with-lockout",
            authentication.GetProperty("unlockVerification").GetString());
        Assert.Equal(5, authentication.GetProperty("recentReauthenticationMinutes").GetInt32());
        Assert.Equal(
            "DPS.RecentReauthentication",
            authentication.GetProperty("highRiskPolicy").GetString());
    }

    [Fact]
    public void Manifest_declares_fail_closed_Server_authorized_operation_gates()
    {
        using JsonDocument document = OpenManifest();
        JsonElement matrix = document.RootElement.GetProperty("operationGateMatrix");

        Assert.Equal("operation-gate-matrix.json", matrix.GetProperty("path").GetString());
        Assert.Equal("draft", matrix.GetProperty("status").GetString());
        Assert.Equal("fail-closed", matrix.GetProperty("activationDefault").GetString());
        Assert.Equal("required", matrix.GetProperty("serverAuthorization").GetString());
    }

    private static JsonDocument OpenManifest() =>
        JsonDocument.Parse(File.ReadAllText(ManifestPath()));

    private static string ManifestPath() =>
        Path.Combine(AppContext.BaseDirectory, "contracts", "contract-manifest.json");
}
