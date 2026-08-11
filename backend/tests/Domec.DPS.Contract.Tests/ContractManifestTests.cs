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
        Assert.Equal("draft", document.RootElement.GetProperty("status").GetString());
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
        Assert.Equal("/hubs/runtime", root.GetProperty("realtime").GetProperty("hubPath").GetString());
        Assert.Equal("RuntimeEvent", root.GetProperty("realtime").GetProperty("clientMethod").GetString());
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

        Assert.Equal("SITE-001..SITE-016", siteContract.GetProperty("canonicalIds").GetString());
        Assert.Equal("TODO_SITE_CONFIRMATION", siteContract.GetProperty("status").GetString());
    }

    [Fact]
    public void Manifest_declares_server_enforced_lock_and_bounded_reauthentication()
    {
        using JsonDocument document = OpenManifest();
        JsonElement authentication = document.RootElement.GetProperty("authentication");

        Assert.Equal(
            "server-enforced-cookie-claim",
            authentication.GetProperty("workstationLock").GetString());
        Assert.Equal(
            "identity-password-with-lockout",
            authentication.GetProperty("unlockVerification").GetString());
        Assert.Equal(5, authentication.GetProperty("recentReauthenticationMinutes").GetInt32());
        Assert.Equal(
            "DPS.RecentReauthentication",
            authentication.GetProperty("highRiskPolicy").GetString());
    }

    private static JsonDocument OpenManifest() =>
        JsonDocument.Parse(File.ReadAllText(ManifestPath()));

    private static string ManifestPath() =>
        Path.Combine(AppContext.BaseDirectory, "contracts", "contract-manifest.json");
}
