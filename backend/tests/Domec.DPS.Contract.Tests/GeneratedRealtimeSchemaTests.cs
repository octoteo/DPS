using System.Text.Json;
using Domec.DPS.Contracts.Commands;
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
}
