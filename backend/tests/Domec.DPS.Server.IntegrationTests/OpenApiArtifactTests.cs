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
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/materials", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/materials/{id}", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/materials/{id}/recipe-usages", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/boms", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/boms/unbound-finished-materials", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/boms/{bomId}", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/boms/resolve/{finishedMaterialCode}", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/pallets", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/pallets/{id}", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/recipes", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/recipes/{recipeVersionId}", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/recipes/layout-candidates", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/pallet-cycles/completed", out _));
        Assert.False(root.GetProperty("paths").TryGetProperty("/api/v1/batches", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/pallet-stations", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/pallet-stations/{palletStationId}", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/labels", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/labels/{barcode}", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/labels/mes-preview", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/system/users", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/system/dict-types", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/system/dicts/{typeCode}/snapshot", out _));
        Assert.Equal(
            "#/components/schemas/DictTypeSavePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("DictType.Save").GetString());
        Assert.Equal(
            "#/components/schemas/DictTypeDeletePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("DictType.Delete").GetString());
        Assert.Equal(
            "#/components/schemas/DictDataSavePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("DictData.Save").GetString());
        Assert.Equal(
            "#/components/schemas/DictDataDeletePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("DictData.Delete").GetString());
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
        Assert.Equal(
            "#/components/schemas/StationConfigPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Station.Register").GetString());
        Assert.Equal(
            "#/components/schemas/StationConfigPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Station.UpdateConfig").GetString());
        Assert.Equal(
            "#/components/schemas/StationSetPalletPresencePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Station.SetPalletPresence").GetString());
        Assert.Equal(
            "#/components/schemas/PalletStartCyclePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Pallet.StartCycle").GetString());
        Assert.Equal(
            "#/components/schemas/PalletRequestClearPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Pallet.RequestClear").GetString());
        Assert.Equal(
            "#/components/schemas/PalletConfirmClearedPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Pallet.ConfirmCleared").GetString());
        Assert.Equal(
            "#/components/schemas/PalletSavePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Pallet.Save").GetString());
        Assert.Equal(
            "#/components/schemas/PalletDeletePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Pallet.Delete").GetString());
        Assert.Equal(
            "#/components/schemas/UserDisablePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("User.Disable").GetString());
        Assert.Equal(
            "#/components/schemas/MaterialSavePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Material.Save").GetString());
        Assert.Equal(
            "#/components/schemas/MaterialDeletePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Material.Delete").GetString());
        Assert.Equal(
            "#/components/schemas/BomCreateHeaderPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Bom.CreateHeader").GetString());
        Assert.Equal(
            "#/components/schemas/BomBatchImportPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Bom.BatchImport").GetString());
        Assert.False(
            root.GetProperty("x-dps-command-payloads").TryGetProperty("Inspection.ProcessSignal", out _),
            "Inspection.ProcessSignal is a system-internal command and must not be exposed via the HTTP contract.");

        var deviceLogs = root.GetProperty("paths").GetProperty("/api/v1/devices/logs").GetProperty("get");
        Assert.Contains(deviceLogs.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "barcode");
        var logFields = root.GetProperty("components").GetProperty("schemas").GetProperty("DeviceLogItem").GetProperty("properties");
        Assert.True(logFields.TryGetProperty("correlationId", out _));
        Assert.True(logFields.TryGetProperty("barcode", out _));
        Assert.True(logFields.TryGetProperty("rawData", out _));

        var exportPath = Environment.GetEnvironmentVariable("DPS_EXPORT_OPENAPI_PATH");
        if (string.IsNullOrWhiteSpace(exportPath)) return;
        var fullPath = Path.GetFullPath(exportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllTextAsync(fullPath, content, new System.Text.UTF8Encoding(false));
    }
}
