using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts;
using Domec.DPS.Contracts.Runtime;

namespace Domec.DPS.Server.Security;

internal sealed class CommandGatePolicyCatalog : ICommandGatePolicyCatalog
{
    private static readonly IReadOnlyDictionary<string, CommandGatePolicy> Policies =
        new Dictionary<string, CommandGatePolicy>(StringComparer.Ordinal)
        {
            [CommandTypes.SystemPing] = new(
                CommandTypes.SystemPing,
                Permissions.SystemRead,
                CommandRiskLevel.Standard,
                RequiresRecentReauthentication: false,
                RequiresReason: false,
                RequiresExpectedVersion: false,
                RequiresServiceReady: true,
                RequiresOperationalReady: false,
                RequiresGoodFreshDeviceEvidence: false,
                RequiresTargetStateEvidence: false,
                Enum.GetNames<OperatingMode>().ToHashSet(StringComparer.Ordinal),
                Enum.GetNames<RuntimeState>().ToHashSet(StringComparer.Ordinal)),
            [CommandTypes.MaterialSave] = new(
                CommandTypes.MaterialSave,
                Permissions.MaterialEdit,
                CommandRiskLevel.Elevated,
                RequiresRecentReauthentication: false,
                RequiresReason: false,
                RequiresExpectedVersion: false,
                RequiresServiceReady: true,
                RequiresOperationalReady: false,
                RequiresGoodFreshDeviceEvidence: false,
                RequiresTargetStateEvidence: true,
                Enum.GetNames<OperatingMode>().ToHashSet(StringComparer.Ordinal),
                new HashSet<string>(["Ready", "Paused", "Maintenance"], StringComparer.Ordinal)),
            [CommandTypes.CapabilitySaveDraft] = new(
                CommandTypes.CapabilitySaveDraft,
                Permissions.SystemConfigure,
                CommandRiskLevel.Elevated,
                RequiresRecentReauthentication: false,
                RequiresReason: true,
                RequiresExpectedVersion: false,
                RequiresServiceReady: true,
                RequiresOperationalReady: false,
                RequiresGoodFreshDeviceEvidence: false,
                RequiresTargetStateEvidence: true,
                Enum.GetNames<OperatingMode>().ToHashSet(StringComparer.Ordinal),
                new HashSet<string>(["Ready", "Paused", "Maintenance"], StringComparer.Ordinal)),
            [CommandTypes.CapabilityActivate] = new(
                CommandTypes.CapabilityActivate,
                Permissions.CapabilityActivate,
                CommandRiskLevel.High,
                RequiresRecentReauthentication: true,
                RequiresReason: true,
                RequiresExpectedVersion: true,
                RequiresServiceReady: true,
                RequiresOperationalReady: false,
                RequiresGoodFreshDeviceEvidence: false,
                RequiresTargetStateEvidence: true,
                new HashSet<string>(["Manual"], StringComparer.Ordinal),
                new HashSet<string>(["Ready", "Paused", "Maintenance"], StringComparer.Ordinal)),
            [CommandTypes.DeviceLedgerSave] = new(
                CommandTypes.DeviceLedgerSave,
                Permissions.DeviceConfigure,
                CommandRiskLevel.Standard,
                RequiresRecentReauthentication: false,
                RequiresReason: true,
                RequiresExpectedVersion: false,
                RequiresServiceReady: true,
                RequiresOperationalReady: false,
                RequiresGoodFreshDeviceEvidence: false,
                RequiresTargetStateEvidence: true,
                Enum.GetNames<OperatingMode>().ToHashSet(StringComparer.Ordinal),
                new HashSet<string>(["Ready", "Paused", "Maintenance"], StringComparer.Ordinal)),
            [CommandTypes.DeviceLedgerActivate] = new(
                CommandTypes.DeviceLedgerActivate,
                Permissions.DeviceConfigure,
                CommandRiskLevel.High,
                RequiresRecentReauthentication: true,
                RequiresReason: true,
                RequiresExpectedVersion: true,
                RequiresServiceReady: true,
                RequiresOperationalReady: false,
                RequiresGoodFreshDeviceEvidence: false,
                RequiresTargetStateEvidence: true,
                Enum.GetNames<OperatingMode>().ToHashSet(StringComparer.Ordinal),
                new HashSet<string>(["Ready", "Paused", "Maintenance"], StringComparer.Ordinal)),
            [CommandTypes.RecipeSaveDraft] = new(
                CommandTypes.RecipeSaveDraft,
                Permissions.RecipeEdit,
                CommandRiskLevel.Elevated,
                RequiresRecentReauthentication: false,
                RequiresReason: false,
                RequiresExpectedVersion: false,
                RequiresServiceReady: true,
                RequiresOperationalReady: false,
                RequiresGoodFreshDeviceEvidence: false,
                RequiresTargetStateEvidence: true,
                new HashSet<string>(["Manual"], StringComparer.Ordinal),
                new HashSet<string>(["Ready", "Paused", "Maintenance"], StringComparer.Ordinal)),
            [CommandTypes.RecipeCreateRevision] = new(
                CommandTypes.RecipeCreateRevision,
                Permissions.RecipeEdit,
                CommandRiskLevel.Elevated,
                RequiresRecentReauthentication: false,
                RequiresReason: true,
                RequiresExpectedVersion: true,
                RequiresServiceReady: true,
                RequiresOperationalReady: false,
                RequiresGoodFreshDeviceEvidence: false,
                RequiresTargetStateEvidence: true,
                new HashSet<string>(["Manual"], StringComparer.Ordinal),
                new HashSet<string>(["Ready", "Paused", "Maintenance"], StringComparer.Ordinal)),
            [CommandTypes.RecipePublish] = new(
                CommandTypes.RecipePublish,
                Permissions.RecipePublish,
                CommandRiskLevel.High,
                RequiresRecentReauthentication: true,
                RequiresReason: true,
                RequiresExpectedVersion: true,
                RequiresServiceReady: true,
                RequiresOperationalReady: false,
                RequiresGoodFreshDeviceEvidence: false,
                RequiresTargetStateEvidence: true,
                new HashSet<string>(["Manual"], StringComparer.Ordinal),
                new HashSet<string>(["Ready", "Paused", "Maintenance"], StringComparer.Ordinal)),
        };

    public IReadOnlyCollection<CommandGatePolicy> All => Policies.Values.ToArray();

    public bool TryGet(string commandType, out CommandGatePolicy policy) =>
        Policies.TryGetValue(commandType, out policy!);
}
