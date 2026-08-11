using System.Text.Json;
using System.Text.Json.Serialization;

namespace Domec.DPS.Contract.Tests;

internal static class ContractJson
{
    internal static JsonSerializerOptions Options { get; } = CreateOptions();

    internal static string Serialize<T>(T value) =>
        JsonSerializer.Serialize(value, Options);

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
