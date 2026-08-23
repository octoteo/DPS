using System.Text.Json;
using System.Text.RegularExpressions;

namespace Domec.DPS.Contract.Tests;

public sealed class EngineeringRegistryContractTests
{
    private static readonly string[] TbcStatuses =
    [
        "Open",
        "Accepted",
        "Configured",
        "Verified",
        "Superseded",
    ];

    private static readonly string[] ReleaseImpacts =
    [
        "BlocksProduction",
        "AllowsWithCompensatingControls",
        "Informational",
    ];

    private static readonly string[] EvidenceStatuses =
    [
        "PASS",
        "FAIL",
        "NOT_RUN",
        "BLOCKED_TBC",
        "BLOCKED_ENVIRONMENT",
        "SPEC_CONFLICT",
    ];

    [Fact]
    public void Tbc_register_has_unique_ids_valid_states_and_no_people_fields()
    {
        using JsonDocument document = OpenContract("tbc-register.json");
        JsonElement root = document.RootElement;

        Assert.Equal("1.0.0", root.GetProperty("schemaVersion").GetString());
        var items = root.GetProperty("items").EnumerateArray().Select(item => item.Clone()).ToArray();
        var ids = items.Select(item => item.GetProperty("id").GetString()!).ToArray();

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(16, ids.Count(id => Regex.IsMatch(id, "^SITE-[0-9]{3}$")));
        Assert.Contains("SEC-RISK-001", ids);
        Assert.All(items, item =>
        {
            Assert.Contains(item.GetProperty("status").GetString(), TbcStatuses);
            Assert.Contains(item.GetProperty("releaseImpact").GetString(), ReleaseImpacts);
            Assert.NotEmpty(item.GetProperty("affectedCapabilities").EnumerateArray());
            Assert.NotEmpty(item.GetProperty("evidenceRequirements").EnumerateArray());
        });

        AssertNoPeopleFields(root);
    }

    [Fact]
    public void Traceability_references_existing_sources_evidence_and_tbc_ids()
    {
        using JsonDocument traceability = OpenContract("traceability.json");
        using JsonDocument tbcRegister = OpenContract("tbc-register.json");
        JsonElement root = traceability.RootElement;
        string repositoryRoot = FindRepositoryRoot();
        var tbcIds = tbcRegister.RootElement.GetProperty("items")
            .EnumerateArray()
            .Select(item => item.GetProperty("id").GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        var entries = root.GetProperty("entries").EnumerateArray().Select(item => item.Clone()).ToArray();
        var traceIds = entries.Select(item => item.GetProperty("id").GetString()!).ToArray();

        Assert.Equal(traceIds.Length, traceIds.Distinct(StringComparer.Ordinal).Count());
        Assert.All(root.GetProperty("canonicalSources").EnumerateArray(),
            item => AssertRepositoryPathExists(repositoryRoot, item.GetString()!));

        foreach (JsonElement entry in entries)
        {
            Assert.NotEmpty(entry.GetProperty("requirementIds").EnumerateArray());
            Assert.All(entry.GetProperty("canonicalSources").EnumerateArray(),
                item => AssertRepositoryPathExists(repositoryRoot, item.GetString()!));
            Assert.All(entry.GetProperty("implementationEvidence").EnumerateArray(),
                item => AssertRepositoryPathExists(repositoryRoot, item.GetString()!));
            Assert.All(entry.GetProperty("verificationEvidence").EnumerateArray(),
                item => AssertRepositoryPathExists(repositoryRoot, item.GetString()!));
            Assert.All(entry.GetProperty("tbcIds").EnumerateArray(),
                item => Assert.Contains(item.GetString()!, tbcIds));
        }
    }

    [Fact]
    public void Registry_schemas_are_versioned_and_evidence_statuses_are_exact()
    {
        foreach (string fileName in new[]
                 {
                     "tbc-register.schema.json",
                     "traceability.schema.json",
                     "evidence.schema.json",
                 })
        {
            using JsonDocument schema = OpenSchema(fileName);
            Assert.Equal(
                "https://json-schema.org/draft/2020-12/schema",
                schema.RootElement.GetProperty("$schema").GetString());
            Assert.Equal("object", schema.RootElement.GetProperty("type").GetString());
            Assert.False(schema.RootElement.GetProperty("additionalProperties").GetBoolean());
        }

        using JsonDocument evidenceSchema = OpenSchema("evidence.schema.json");
        string[] statuses = evidenceSchema.RootElement
            .GetProperty("$defs")
            .GetProperty("status")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(item => item.GetString()!)
            .ToArray();
        Assert.Equal(EvidenceStatuses, statuses);
    }

    private static void AssertNoPeopleFields(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                Assert.DoesNotMatch("^(owner|approver|assignee|signatory|signature)$", property.Name);
                AssertNoPeopleFields(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement child in element.EnumerateArray())
            {
                AssertNoPeopleFields(child);
            }
        }
    }

    private static void AssertRepositoryPathExists(string repositoryRoot, string relativePath)
    {
        string path = Path.GetFullPath(Path.Combine(
            repositoryRoot,
            relativePath.Replace('/', Path.DirectorySeparatorChar)));
        Assert.True(File.Exists(path) || Directory.Exists(path), $"Missing traceability path: {relativePath}");
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "global.json")))
        {
            current = current.Parent;
        }

        return current?.FullName
            ?? throw new DirectoryNotFoundException("Unable to locate the repository root.");
    }

    private static JsonDocument OpenContract(string fileName) => JsonDocument.Parse(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "contracts", fileName)));

    private static JsonDocument OpenSchema(string fileName) => JsonDocument.Parse(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "contracts", "schemas", fileName)));
}
