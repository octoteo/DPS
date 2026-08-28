using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Domec.DPS.Server.IntegrationTests;

public sealed class OpenApiArtifactTests
{
    [Fact]
    public async Task DevelopmentDocumentContainsImplementedSlicesAndCanExportTrackedArtifact()
    {
        using var factory = new DpsWebApplicationFactory(environment: "Development");
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(content);
        var root = document.RootElement;
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/system/capabilities", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/recipes", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/recipes/{recipeVersionId}", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/recipes/layout-candidates", out _));
        Assert.Equal(
            "#/components/schemas/CapabilitySaveDraftPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Capability.SaveDraft").GetString());
        Assert.Equal(
            "#/components/schemas/CapabilityActivatePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Capability.Activate").GetString());
        Assert.Equal(
            "#/components/schemas/RecipeSaveDraftPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Recipe.SaveDraft").GetString());
        Assert.Equal(
            "#/components/schemas/RecipeCreateRevisionPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Recipe.CreateRevision").GetString());
        Assert.Equal(
            "#/components/schemas/RecipePublishPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Recipe.Publish").GetString());

        var exportPath = Environment.GetEnvironmentVariable("DPS_EXPORT_OPENAPI_PATH");
        if (string.IsNullOrWhiteSpace(exportPath)) return;
        var fullPath = Path.GetFullPath(exportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllTextAsync(fullPath, content, new System.Text.UTF8Encoding(false));
    }
}
