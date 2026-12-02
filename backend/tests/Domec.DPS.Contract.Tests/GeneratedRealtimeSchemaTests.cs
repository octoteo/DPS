using System.Text.Json;
using Domec.DPS.Contracts.Commands;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Contracts.Recipes;

namespace Domec.DPS.Contract.Tests;

public sealed class GeneratedRealtimeSchemaTests
{
    [Fact]
    public void GeneratedCommandStateSchemaMatchesThePublicCommandStateEnum()
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "contracts",
            "generated",
            "realtime",
            "command-state-changed.schema.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;

        Assert.Equal(
            "CommandStateChanged",
            root.GetProperty("properties").GetProperty("type").GetProperty("const").GetString());
        var states = root.GetProperty("$defs")
            .GetProperty("commandStateChanged")
            .GetProperty("properties")
            .GetProperty("state")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();

        Assert.Equal(Enum.GetNames<CommandState>(), states);
        Assert.False(root.GetProperty("additionalProperties").GetBoolean());
        Assert.False(
            root.GetProperty("$defs")
                .GetProperty("commandStateChanged")
                .GetProperty("additionalProperties")
                .GetBoolean());
    }

    [Fact]
    public void GeneratedRecipeVersionSchemaMatchesThePublicRecipeEnums()
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "contracts",
            "generated",
            "realtime",
            "recipe-version-changed.schema.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        var projection = root.GetProperty("$defs").GetProperty("recipeVersionChanged");

        Assert.Equal(
            "RecipeVersionChanged",
            root.GetProperty("properties").GetProperty("type").GetProperty("const").GetString());
        Assert.Equal(
            Enum.GetNames<RecipeLifecycle>(),
            projection.GetProperty("properties").GetProperty("lifecycle").GetProperty("enum")
                .EnumerateArray().Select(item => item.GetString()).ToArray());
        Assert.Equal(
            Enum.GetNames<ProductionEligibilityStatus>(),
            projection.GetProperty("properties").GetProperty("productionEligibility").GetProperty("enum")
                .EnumerateArray().Select(item => item.GetString()).ToArray());
        Assert.False(root.GetProperty("additionalProperties").GetBoolean());
        Assert.False(projection.GetProperty("additionalProperties").GetBoolean());
    }

    [Fact]
    public void GeneratedBatchSchemaMatchesThePublicBatchStatusEnum()
    {
        var root = ReadSchema("batch-changed.schema.json");
        var projection = root.GetProperty("$defs").GetProperty("batchChanged");

        Assert.Equal(
            "BatchChanged",
            root.GetProperty("properties").GetProperty("type").GetProperty("const").GetString());
        Assert.Equal(
            Enum.GetNames<BatchStatus>(),
            projection.GetProperty("properties").GetProperty("status").GetProperty("enum")
                .EnumerateArray().Select(item => item.GetString()).ToArray());
        Assert.False(root.GetProperty("additionalProperties").GetBoolean());
        Assert.False(projection.GetProperty("additionalProperties").GetBoolean());
    }

    [Fact]
    public void GeneratedPalletStationSchemaMatchesThePublicPalletStationStateEnum()
    {
        var root = ReadSchema("pallet-station-changed.schema.json");
        var projection = root.GetProperty("$defs").GetProperty("palletStationChanged");

        Assert.Equal(
            "PalletStationChanged",
            root.GetProperty("properties").GetProperty("type").GetProperty("const").GetString());
        Assert.Equal(
            Enum.GetNames<PalletStationState>(),
            projection.GetProperty("properties").GetProperty("state").GetProperty("enum")
                .EnumerateArray().Select(item => item.GetString()).ToArray());
        Assert.False(root.GetProperty("additionalProperties").GetBoolean());
        Assert.False(projection.GetProperty("additionalProperties").GetBoolean());
    }

    [Fact]
    public void GeneratedBarcodeLabelSchemaMatchesThePublicLabelEnums()
    {
        var root = ReadSchema("barcode-label-changed.schema.json");
        var projection = root.GetProperty("$defs").GetProperty("barcodeLabelChanged");

        Assert.Equal(
            "BarcodeLabelChanged",
            root.GetProperty("properties").GetProperty("type").GetProperty("const").GetString());
        Assert.Equal(
            Enum.GetNames<LabelStatus>(),
            projection.GetProperty("properties").GetProperty("status").GetProperty("enum")
                .EnumerateArray().Select(item => item.GetString()).ToArray());
        Assert.Equal(
            Enum.GetNames<LinePassStage>(),
            projection.GetProperty("properties").GetProperty("lineStage").GetProperty("enum")
                .EnumerateArray().Select(item => item.GetString()).ToArray());
        Assert.Equal(
            Enum.GetNames<LabelBlockReason>().Concat([null]).ToArray(),
            projection.GetProperty("properties").GetProperty("blockedReason").GetProperty("enum")
                .EnumerateArray().Select(item => item.GetString()).ToArray());
        Assert.False(root.GetProperty("additionalProperties").GetBoolean());
        Assert.False(projection.GetProperty("additionalProperties").GetBoolean());
    }

    [Fact]
    public void GeneratedControlLeaseSchemaMatchesThePublicControlLeaseEnums()
    {
        var root = ReadSchema("control-lease-changed.schema.json");
        var projection = root.GetProperty("$defs").GetProperty("controlLeaseChanged");

        Assert.Equal(
            "ControlLeaseChanged",
            root.GetProperty("properties").GetProperty("type").GetProperty("const").GetString());
        Assert.Equal(
            Enum.GetNames<ControlLeaseStatus>(),
            projection.GetProperty("properties").GetProperty("lease").GetProperty("properties")
                .GetProperty("status").GetProperty("enum")
                .EnumerateArray().Select(item => item.GetString()).ToArray());
        Assert.False(root.GetProperty("additionalProperties").GetBoolean());
        Assert.False(projection.GetProperty("additionalProperties").GetBoolean());
    }

    [Fact]
    public void GeneratedBomChangedSchemaHasExpectedStructure()
    {
        var root = ReadSchema("bom-changed.schema.json");
        var projection = root.GetProperty("$defs").GetProperty("bomChanged");

        Assert.Equal(
            "BomChanged",
            root.GetProperty("properties").GetProperty("type").GetProperty("const").GetString());
        Assert.True(projection.GetProperty("properties").TryGetProperty("bomId", out _));
        Assert.True(projection.GetProperty("properties").TryGetProperty("bomCode", out _));
        Assert.True(projection.GetProperty("properties").TryGetProperty("packagingMaterialCode", out _));
        Assert.True(projection.GetProperty("properties").TryGetProperty("changeKind", out _));
        Assert.True(projection.GetProperty("properties").TryGetProperty("version", out _));
        Assert.True(projection.GetProperty("properties").TryGetProperty("changedAt", out _));
        Assert.False(root.GetProperty("additionalProperties").GetBoolean());
        Assert.False(projection.GetProperty("additionalProperties").GetBoolean());
    }

    private static JsonElement ReadSchema(string fileName)
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "contracts",
            "generated",
            "realtime",
            fileName);
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }
}
