using System.Text.Json;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts;
using Domec.DPS.Server.Security;

namespace Domec.DPS.Contract.Tests;

public sealed class OperationGateMatrixTests
{
    [Fact]
    public void Matrix_is_draft_versioned_and_uses_unique_keys()
    {
        using var document = OpenMatrix();
        var root = document.RootElement;

        Assert.Equal(ContractVersions.Api, root.GetProperty("contractVersion").GetString());
        Assert.Equal("draft", root.GetProperty("status").GetString());
        Assert.StartsWith("1.0.0-draft.", root.GetProperty("matrixVersion").GetString(), StringComparison.Ordinal);
        AssertUnique(root.GetProperty("routePolicies"), "path");
        AssertUnique(root.GetProperty("queryPolicies"), "queryType");
        AssertUnique(root.GetProperty("commandPolicies"), "commandType");
    }

    [Fact]
    public void Every_matrix_permission_is_in_the_public_atomic_catalog()
    {
        using var document = OpenMatrix();
        var root = document.RootElement;
        var permissions = Permissions.All.ToHashSet(StringComparer.Ordinal);

        foreach (var collectionName in new[] { "routePolicies", "queryPolicies", "commandPolicies" })
        {
            foreach (var item in root.GetProperty(collectionName).EnumerateArray())
            {
                var permission = item.GetProperty("permission");
                if (permission.ValueKind == JsonValueKind.Null)
                {
                    continue;
                }

                var permissionValue = permission.GetString()
                    ?? throw new InvalidDataException($"{collectionName} contains a null Permission string.");
                Assert.Contains(permissionValue, permissions);
            }
        }
    }

    [Fact]
    public void Active_matrix_commands_match_the_Server_policy_catalog_exactly()
    {
        using var document = OpenMatrix();
        var root = document.RootElement;
        var active = root.GetProperty("commandPolicies")
            .EnumerateArray()
            .Where(item => item.GetProperty("implementation").GetString() == "Active")
            .ToDictionary(
                item => item.GetProperty("commandType").GetString()!,
                item => item.Clone(),
                StringComparer.Ordinal);
        var catalog = new CommandGatePolicyCatalog();

        Assert.Equal(
            active.Keys.Order(StringComparer.Ordinal),
            catalog.All.Select(policy => policy.CommandType).Order(StringComparer.Ordinal));
        foreach (var policy in catalog.All)
        {
            var command = active[policy.CommandType];
            var profile = root.GetProperty("gateProfiles")
                .GetProperty(command.GetProperty("profile").GetString()!);
            Assert.Equal(policy.RequiredPermission, command.GetProperty("permission").GetString());
            Assert.Equal(policy.RiskLevel.ToString(), profile.GetProperty("riskLevel").GetString());
            Assert.True(
                policy.RequiresReason == ExpandedBoolean(command, profile, "requiresReason"),
                $"{policy.CommandType}: requiresReason mismatch");
            Assert.True(
                policy.RequiresRecentReauthentication == ExpandedBoolean(command, profile, "requiresRecentReauthentication"),
                $"{policy.CommandType}: requiresRecentReauthentication mismatch");
            Assert.True(
                policy.RequiresExpectedVersion == ExpandedBoolean(command, profile, "requiresExpectedVersion"),
                $"{policy.CommandType}: requiresExpectedVersion mismatch");
            Assert.True(
                policy.RequiresOperationalReady == ExpandedBoolean(command, profile, "requiresOperationalReady"),
                $"{policy.CommandType}: requiresOperationalReady mismatch");
            Assert.True(
                policy.RequiresServiceReady == ExpandedBoolean(command, profile, "requiresServiceReady"),
                $"{policy.CommandType}: requiresServiceReady mismatch");
            Assert.True(
                policy.RequiresGoodFreshDeviceEvidence == ExpandedBoolean(command, profile, "requiresGoodFreshDeviceEvidence"),
                $"{policy.CommandType}: requiresGoodFreshDeviceEvidence mismatch");
            Assert.True(
                policy.RequiresTargetStateEvidence == ExpandedBoolean(command, profile, "requiresTargetStateEvidence"),
                $"{policy.CommandType}: requiresTargetStateEvidence mismatch");
            Assert.Equal(
                policy.AllowedOperatingModes.Order(StringComparer.Ordinal),
                ReadStrings(command, "allowedOperatingModes").Order(StringComparer.Ordinal));
            Assert.Equal(
                policy.AllowedRuntimeStates.Order(StringComparer.Ordinal),
                ReadStrings(command, "allowedRuntimeStates").Order(StringComparer.Ordinal));
        }

        Assert.Equal(73, active.Count);
        Assert.Contains(CommandTypes.DeviceLedgerDraftDiscard, active.Keys);
        Assert.Contains(CommandTypes.ObservationResynchronize, active.Keys);
        Assert.Contains(CommandTypes.ObservationRebuild, active.Keys);
        Assert.Contains(CommandTypes.DeviceWritePoint, active.Keys);
        Assert.Contains(CommandTypes.DeviceAcknowledgePlcDialog, active.Keys);
        Assert.Contains(CommandTypes.DeviceStartJog, active.Keys);
        Assert.Contains(CommandTypes.DeviceStopJog, active.Keys);
        Assert.Contains(CommandTypes.DeviceHome, active.Keys);
        Assert.Contains(CommandTypes.DevicePark, active.Keys);
        Assert.Contains(CommandTypes.DeviceSetSuction, active.Keys);
        Assert.Contains(CommandTypes.DeviceManualPosition, active.Keys);
        Assert.Contains(CommandTypes.DeviceSetAxisEnable, active.Keys);
        Assert.Contains(CommandTypes.DeviceResetFlow, active.Keys);
        Assert.Contains(CommandTypes.DeviceCalibrate, active.Keys);
        Assert.Contains(CommandTypes.CalibrationSave, active.Keys);
        Assert.Contains(CommandTypes.UserDisable, active.Keys);
        Assert.Contains(CommandTypes.AlarmAcknowledge, active.Keys);
        Assert.Contains(CommandTypes.AlarmReset, active.Keys);
        Assert.Contains(CommandTypes.UserResetPassword, active.Keys);
        Assert.Contains(CommandTypes.RoleSavePermissions, active.Keys);
        Assert.Contains(CommandTypes.UserCreate, active.Keys);
        Assert.Contains(CommandTypes.UserAssignRoles, active.Keys);
        Assert.Contains(CommandTypes.RoleCreate, active.Keys);
        Assert.Contains(CommandTypes.SystemConfigSave, active.Keys);
        Assert.Contains(CommandTypes.SystemConfigDelete, active.Keys);
        Assert.Contains(CommandTypes.DictTypeSave, active.Keys);
        Assert.Contains(CommandTypes.DictTypeDelete, active.Keys);
        Assert.Contains(CommandTypes.DictDataSave, active.Keys);
        Assert.Contains(CommandTypes.DictDataDelete, active.Keys);
        Assert.Contains(CommandTypes.SystemPing, active.Keys);
        Assert.Contains(CommandTypes.MaterialSave, active.Keys);
        Assert.Contains(CommandTypes.MaterialDelete, active.Keys);
        Assert.Contains(CommandTypes.BomCreateHeader, active.Keys);
        Assert.Contains(CommandTypes.BomUpdateHeader, active.Keys);
        Assert.Contains(CommandTypes.BomDeleteHeader, active.Keys);
        Assert.Contains(CommandTypes.BomBatchDeleteHeaders, active.Keys);
        Assert.Contains(CommandTypes.BomAddItem, active.Keys);
        Assert.Contains(CommandTypes.BomUpdateItem, active.Keys);
        Assert.Contains(CommandTypes.BomRemoveItem, active.Keys);
        Assert.Contains(CommandTypes.BomBatchRemoveItems, active.Keys);
        Assert.Contains(CommandTypes.BomBatchImport, active.Keys);
        Assert.Contains(CommandTypes.PalletSave, active.Keys);
        Assert.Contains(CommandTypes.PalletDelete, active.Keys);
        Assert.Contains(CommandTypes.CapabilitySaveDraft, active.Keys);
        Assert.Contains(CommandTypes.CapabilityActivate, active.Keys);
        Assert.Contains(CommandTypes.DeviceLedgerSave, active.Keys);
        Assert.Contains(CommandTypes.DeviceLedgerActivate, active.Keys);
        Assert.Contains(CommandTypes.RecipeSaveDraft, active.Keys);
        Assert.Contains(CommandTypes.RecipeCreateRevision, active.Keys);
        Assert.Contains(CommandTypes.RecipePublish, active.Keys);
        Assert.Contains(CommandTypes.StationRegister, active.Keys);
        Assert.Contains(CommandTypes.StationUpdateConfig, active.Keys);
        Assert.Contains(CommandTypes.StationSetPalletPresence, active.Keys);
        Assert.Contains(CommandTypes.LabelBindMaterial, active.Keys);
        Assert.Contains(CommandTypes.LabelCreate, active.Keys);
        Assert.Contains(CommandTypes.LabelRemove, active.Keys);
        Assert.Contains(CommandTypes.LabelBatchRemove, active.Keys);
        Assert.Contains(CommandTypes.LabelUpdate, active.Keys);
        Assert.Contains(CommandTypes.PalletStartCycle, active.Keys);
        Assert.Contains(CommandTypes.PalletRequestClear, active.Keys);
        Assert.Contains(CommandTypes.PalletConfirmCleared, active.Keys);
        Assert.Contains(CommandTypes.PalletUpdateOrder, active.Keys);
        Assert.Contains(CommandTypes.PalletDeleteOrder, active.Keys);
        Assert.Contains(CommandTypes.PalletBatchDeleteOrders, active.Keys);
        Assert.Contains(CommandTypes.RecoveryResolveTask, active.Keys);
        Assert.Contains(CommandTypes.InspectionRecollectPickArrival, active.Keys);
        Assert.Contains(CommandTypes.ControlLeaseAcquire, active.Keys);
        Assert.Contains(CommandTypes.ControlLeaseHeartbeat, active.Keys);
        Assert.Contains(CommandTypes.ControlLeaseRelease, active.Keys);
        Assert.Contains(CommandTypes.ControlLeaseForceTakeover, active.Keys);
        Assert.Contains(CommandTypes.RemoteControlSetEnabled, active.Keys);
    }

    [Fact]
    public void Every_high_risk_profile_requires_recent_reauthentication_and_reason()
    {
        using var document = OpenMatrix();
        var root = document.RootElement;
        foreach (var command in root.GetProperty("commandPolicies").EnumerateArray())
        {
            var profile = root.GetProperty("gateProfiles")
                .GetProperty(command.GetProperty("profile").GetString()!);
            if (profile.GetProperty("riskLevel").GetString() != "High")
            {
                continue;
            }

            Assert.True(ExpandedBoolean(command, profile, "requiresRecentReauthentication"));
            Assert.True(ExpandedBoolean(command, profile, "requiresReason"));
        }
    }

    private static bool ExpandedBoolean(JsonElement command, JsonElement profile, string propertyName)
    {
        if (command.TryGetProperty("overrides", out var overrides) &&
            overrides.TryGetProperty(propertyName, out var value))
        {
            return value.GetBoolean();
        }

        return profile.GetProperty(propertyName).GetBoolean();
    }

    private static string[] ReadStrings(JsonElement element, string propertyName) =>
        element.GetProperty(propertyName)
            .EnumerateArray()
            .Select(item => item.GetString()!)
            .ToArray();

    private static void AssertUnique(JsonElement collection, string key)
    {
        var values = collection.EnumerateArray()
            .Select(item => item.GetProperty(key).GetString()!)
            .ToArray();
        Assert.Equal(values.Length, values.Distinct(StringComparer.Ordinal).Count());
    }

    private static JsonDocument OpenMatrix() => JsonDocument.Parse(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "contracts", "operation-gate-matrix.json")));
}
