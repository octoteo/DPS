using System.Text.Json;
using Domec.DPS.Contracts.Commands;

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
}
