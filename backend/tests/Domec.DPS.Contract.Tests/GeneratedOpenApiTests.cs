using System.Text.Json;

namespace Domec.DPS.Contract.Tests;

public sealed class GeneratedOpenApiTests
{
    private static readonly string[] RequiredPaths =
    [
        "/api/v1/security/antiforgery",
        "/api/v1/auth/login",
        "/api/v1/auth/logout",
        "/api/v1/auth/change-password",
        "/api/v1/auth/lock",
        "/api/v1/auth/unlock",
        "/api/v1/auth/reauthenticate",
        "/api/v1/bootstrap",
        "/api/v1/runtime/snapshot",
        "/api/v1/commands/{commandType}",
        "/api/v1/commands/{commandId}",
        "/api/v1/audit/commands",
        "/api/v1/observability/runtime",
        "/api/v1/materials",
        "/api/v1/boms",
        "/api/v1/boms/unbound-finished-materials",
        "/api/v1/boms/{bomId}",
        "/api/v1/boms/resolve/{finishedMaterialCode}",
        "/api/v1/pallets",
        "/api/v1/pallets/{id}",
        "/api/v1/system/capabilities",
        "/api/v1/system/users",
        "/api/v1/system/configs",
        "/api/v1/system/deployment-settings",
        "/api/v1/system/dict-types",
        "/api/v1/system/dicts/{typeCode}/snapshot",
        "/api/v1/devices",
        "/health/version",
    ];

    [Fact]
    public void GeneratedOpenApiContainsThePlatformSlice()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "contracts", "generated", "openapi.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;

        Assert.Equal("3.1.1", root.GetProperty("openapi").GetString());
        var paths = root.GetProperty("paths");
        foreach (var requiredPath in RequiredPaths)
        {
            Assert.True(paths.TryGetProperty(requiredPath, out _), $"OpenAPI is missing {requiredPath}.");
        }

        var schemas = root.GetProperty("components").GetProperty("schemas");
        var snapshotSchema = schemas.GetProperty("RuntimeSnapshotResponse");
        var snapshotRequired = snapshotSchema.GetProperty("required")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();
        Assert.Contains("activeCommandCount", snapshotRequired);
        Assert.Contains("activeCommandsTruncated", snapshotRequired);
        var currentUserSchema = schemas.GetProperty("CurrentUserResponse");
        var currentUserRequired = currentUserSchema.GetProperty("required")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();
        Assert.Contains("sessionLocked", currentUserRequired);
        var commandAuditProperties = schemas.GetProperty("CommandAuditItemResponse").GetProperty("properties");
        Assert.False(commandAuditProperties.TryGetProperty("payloadJson", out _));
        Assert.False(commandAuditProperties.TryGetProperty("failureDetail", out _));
        var observabilityProperties = schemas.GetProperty("ObservabilityResponse").GetProperty("properties");
        Assert.True(observabilityProperties.TryGetProperty("realtimeDelivery", out _));
        Assert.True(observabilityProperties.TryGetProperty("process", out _));
        var materialPayload = schemas.GetProperty("MaterialSavePayload").GetProperty("properties");
        Assert.True(materialPayload.TryGetProperty("materialId", out _));
        Assert.True(materialPayload.TryGetProperty("enabledForPalletizing", out _));
        Assert.Equal(
            "#/components/schemas/MaterialSavePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Material.Save").GetString());
        Assert.Equal(
            "#/components/schemas/BomCreateHeaderPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Bom.CreateHeader").GetString());
        var palletPayload = schemas.GetProperty("PalletSavePayload").GetProperty("properties");
        Assert.True(palletPayload.TryGetProperty("palletId", out _));
        Assert.True(palletPayload.TryGetProperty("maxLoadKg", out _));
        Assert.Equal(
            "#/components/schemas/PalletSavePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Pallet.Save").GetString());
        Assert.Equal(
            "#/components/schemas/PalletDeletePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Pallet.Delete").GetString());
        Assert.Equal(
            "#/components/schemas/PalletUpdateOrderPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Pallet.UpdateOrder").GetString());
        Assert.Equal(
            "#/components/schemas/PalletDeleteOrderPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Pallet.DeleteOrder").GetString());
        Assert.Equal(
            "#/components/schemas/PalletBatchDeleteOrdersPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Pallet.BatchDeleteOrders").GetString());
        var updateOrderPayload = schemas.GetProperty("PalletUpdateOrderPayload").GetProperty("properties");
        foreach (var field in new[] { "palletCycleId", "palletId", "finishedMaterialCode", "remark", "clearRemark" })
        {
            Assert.True(updateOrderPayload.TryGetProperty(field, out _), $"PalletUpdateOrderPayload is missing {field}.");
        }
        var deleteOrderPayload = schemas.GetProperty("PalletDeleteOrderPayload").GetProperty("properties");
        foreach (var field in new[] { "palletCycleId", "physicalDelete", "reason" })
        {
            Assert.True(deleteOrderPayload.TryGetProperty(field, out _), $"PalletDeleteOrderPayload is missing {field}.");
        }
        var batchDeleteOrdersPayload = schemas.GetProperty("PalletBatchDeleteOrdersPayload").GetProperty("properties");
        foreach (var field in new[] { "orders", "physicalDelete", "reason" })
        {
            Assert.True(batchDeleteOrdersPayload.TryGetProperty(field, out _), $"PalletBatchDeleteOrdersPayload is missing {field}.");
        }
        var batchOrders = batchDeleteOrdersPayload.GetProperty("orders");
        Assert.Equal("array", batchOrders.GetProperty("type").GetString());
        var batchOrderEntryProperties = batchOrders.GetProperty("items").GetProperty("properties");
        Assert.True(batchOrderEntryProperties.TryGetProperty("palletCycleId", out _));
        Assert.True(batchOrderEntryProperties.TryGetProperty("expectedVersion", out _));
        var cycleStatus = schemas.GetProperty("PalletCycleStatus").GetProperty("enum")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();
        Assert.Contains("Deleted", cycleStatus);
        var cycleProperties = schemas.GetProperty("PalletCycleResponse").GetProperty("properties");
        foreach (var field in new[] { "remark", "deletedAt", "deletedBy", "deleteReason" })
        {
            Assert.True(cycleProperties.TryGetProperty(field, out _), $"PalletCycleResponse is missing {field}.");
        }
        var capabilityDraft = schemas.GetProperty("CapabilitySaveDraftPayload").GetProperty("properties");
        Assert.True(capabilityDraft.TryGetProperty("dimensionPolicy", out _));
        Assert.True(capabilityDraft.TryGetProperty("minLengthMm", out _));
        Assert.Equal(
            "#/components/schemas/CapabilitySaveDraftPayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Capability.SaveDraft").GetString());
        Assert.Equal(
            "#/components/schemas/CapabilityActivatePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Capability.Activate").GetString());
        Assert.Equal(
            "#/components/schemas/DeviceLedgerSavePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Device.LedgerSave").GetString());
        Assert.Equal(
            "#/components/schemas/DeviceLedgerActivatePayload",
            root.GetProperty("x-dps-command-payloads").GetProperty("Device.LedgerActivate").GetString());
        var deviceLedgerSave = schemas.GetProperty("DeviceLedgerSavePayload").GetProperty("properties");
        Assert.True(deviceLedgerSave.TryGetProperty("deviceId", out _));
        Assert.True(deviceLedgerSave.TryGetProperty("bindingProfile", out _));
        Assert.True(deviceLedgerSave.TryGetProperty("connectionProfile", out _));
        Assert.Equal(
            "#/components/schemas/RuntimeSnapshotResponse",
            paths.GetProperty("/api/v1/runtime/snapshot")
                .GetProperty("get")
                .GetProperty("responses")
                .GetProperty("200")
                .GetProperty("content")
                .GetProperty("application/json")
                .GetProperty("schema")
                .GetProperty("$ref")
                .GetString());
        Assert.True(
            paths.GetProperty("/api/v1/commands/{commandType}")
                .GetProperty("post")
                .GetProperty("responses")
                .TryGetProperty("202", out _),
            "Command submission must declare HTTP 202 Accepted in OpenAPI.");

        var text = root.GetRawText();
        Assert.DoesNotContain("http://192.168.", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passwordHash", text, StringComparison.OrdinalIgnoreCase);
        // 点位诊断 DTO 声明字段，契约文档不得包含现场 NodeId 值。
        var pointSchemaNames = schemas.EnumerateObject()
            .Where(schema => schema.Value.TryGetProperty("properties", out var properties) && properties.TryGetProperty("nodeId", out _))
            .Select(schema => schema.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["DevicePointItemSnapshot", "SubscriptionPointItem"], pointSchemaNames);
        Assert.DoesNotMatch(@"(?i)ns(?:u)?=[^;\s""]+;[isgb]=", text);
    }
}
