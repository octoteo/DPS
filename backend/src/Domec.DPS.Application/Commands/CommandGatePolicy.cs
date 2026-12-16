namespace Domec.DPS.Application.Commands;

public static partial class CommandTypes
{
    public const string SystemPing = "System.Ping";
    public const string MaterialSave = "Material.Save";
    public const string MaterialDelete = "Material.Delete";
    public const string CapabilitySaveDraft = "Capability.SaveDraft";
    public const string CapabilityActivate = "Capability.Activate";
    public const string DeviceLedgerSave = "Device.LedgerSave";
    public const string DeviceLedgerActivate = "Device.LedgerActivate";
    public const string RecipeSaveDraft = "Recipe.SaveDraft";
    public const string RecipeCreateRevision = "Recipe.CreateRevision";
    public const string RecipePublish = "Recipe.Publish";
    public const string StationRegister = "Station.Register";
    public const string StationUpdateConfig = "Station.UpdateConfig";
    public const string StationSetPalletPresence = "Station.SetPalletPresence";
    public const string PalletSave = "Pallet.Save";
    public const string PalletDelete = "Pallet.Delete";
    public const string PalletStartCycle = "Pallet.StartCycle";
    public const string PalletRequestClear = "Pallet.RequestClear";
    public const string PalletConfirmCleared = "Pallet.ConfirmCleared";

    /// <summary>生产单据编辑（托客改绑 / 成品变更 / 备注）。</summary>
    public const string PalletUpdateOrder = "Pallet.UpdateOrder";

    /// <summary>单条删除生产单据（软删除或物理删除）。</summary>
    public const string PalletDeleteOrder = "Pallet.DeleteOrder";

    /// <summary>批量删除生产单据（软删除或物理删除）。</summary>
    public const string PalletBatchDeleteOrders = "Pallet.BatchDeleteOrders";
    public const string InspectionProcessSignal = "Inspection.ProcessSignal";
    public const string InspectionRecollectPickArrival = "Inspection.RecollectPickArrival";
    public const string RecoveryResolveTask = "Recovery.ResolveTask";
    public const string ControlLeaseAcquire = "ControlLease.Acquire";
    public const string ControlLeaseHeartbeat = "ControlLease.Heartbeat";
    public const string ControlLeaseRelease = "ControlLease.Release";
    public const string ControlLeaseForceTakeover = "ControlLease.ForceTakeover";
    public const string RemoteControlSetEnabled = "RemoteControl.SetEnabled";
    public const string UserDisable = "User.Disable";
    public const string AlarmAcknowledge = "Alarm.Acknowledge";
    public const string AlarmReset = "Alarm.Reset";
    public const string UserResetPassword = "User.ResetPassword"; // placeholder command-type name
    public const string RoleSavePermissions = "Role.SavePermissions";
    public const string UserCreate = "User.Create";
    public const string UserAssignRoles = "User.AssignRoles";
    public const string RoleCreate = "Role.Create";
    public const string SystemConfigSave = "SystemConfig.Save";
    public const string SystemConfigDelete = "SystemConfig.Delete";
    public const string DictTypeSave = "DictType.Save";
    public const string DictTypeDelete = "DictType.Delete";
    public const string DictDataSave = "DictData.Save";
    public const string DictDataDelete = "DictData.Delete";
    public const string CalibrationSave = "Calibration.Save";
    public const string DeviceStartJog = "Device.StartJog";
    public const string DeviceStopJog = "Device.StopJog";
    public const string DeviceHome = "Device.Home";
    public const string DevicePark = "Device.Park";
    public const string DeviceSetSuction = "Device.SetSuction";
    public const string DeviceManualPosition = "Device.ManualPosition";
    public const string DeviceCalibrate = "Device.Calibrate";
    public const string DeviceAcknowledgePlcDialog = "Device.AcknowledgePlcDialog";
    public const string DeviceSetAxisEnable = "Device.SetAxisEnable";
    public const string DeviceResetFlow = "Device.ResetFlow";
    public const string DeviceWritePoint = "Device.WritePoint";
}

public enum CommandRiskLevel
{
    Standard,
    Elevated,
    High,
}

public sealed record CommandGatePolicy(
    string CommandType,
    string RequiredPermission,
    CommandRiskLevel RiskLevel,
    bool RequiresRecentReauthentication,
    bool RequiresReason,
    bool RequiresExpectedVersion,
    bool RequiresServiceReady,
    bool RequiresOperationalReady,
    bool RequiresGoodFreshDeviceEvidence,
    bool RequiresTargetStateEvidence,
    IReadOnlySet<string> AllowedOperatingModes,
    IReadOnlySet<string> AllowedRuntimeStates);

public sealed record CommandGateContext(
    bool PermissionGranted,
    bool RecentReauthenticationSatisfied,
    string? Reason,
    long? ExpectedVersion,
    string OperatingMode,
    string RuntimeState,
    bool ServiceReady,
    string? ServiceDisabledReason,
    bool OperationalReady,
    IReadOnlyList<string> OperationalDisabledReasons,
    bool GoodFreshDeviceEvidence,
    bool TargetStateEvidence);

public sealed record CommandGateDecision(
    bool Allowed,
    string? Code,
    string? DisabledReason,
    string? RecoveryHint)
{
    public static CommandGateDecision Permit { get; } = new(true, null, null, null);

    public static CommandGateDecision Deny(
        string code,
        string disabledReason,
        string recoveryHint) => new(false, code, disabledReason, recoveryHint);
}

public interface ICommandGatePolicyCatalog
{
    bool TryGet(string commandType, out CommandGatePolicy policy);

    IReadOnlyCollection<CommandGatePolicy> All { get; }
}

public sealed record CommandTargetGateRequest(
    string CommandType,
    string PayloadJson,
    string ActorUserId,
    long? ExpectedVersion);

public sealed record CommandTargetGateEvidence(
    bool GoodFreshDeviceEvidence,
    bool TargetStateEvidence,
    string? Code = null,
    string? DisabledReason = null,
    string? RecoveryHint = null)
{
    public static CommandTargetGateEvidence NotRequired { get; } = new(true, true);
    public static CommandTargetGateEvidence Missing { get; } = new(false, false);
}

public interface ICommandTargetGateEvidenceProvider
{
    string CommandType { get; }

    ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandTargetGateRequest request,
        CancellationToken cancellationToken);
}

public interface ICommandTargetGateEvidenceCatalog
{
    ValueTask<CommandTargetGateEvidence> EvaluateAsync(
        CommandGatePolicy policy,
        CommandTargetGateRequest request,
        CancellationToken cancellationToken);
}

public static class CommandGateEvaluator
{
    public static CommandGateDecision Evaluate(CommandGatePolicy policy, CommandGateContext context)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(context);

        var authorization = EvaluateAuthorizationAndIntent(
            policy,
            context.PermissionGranted,
            context.RecentReauthenticationSatisfied,
            context.Reason);
        if (!authorization.Allowed)
        {
            return authorization;
        }

        var readiness = EvaluateRuntimeReadiness(
                policy,
                context.OperatingMode,
                context.RuntimeState,
                context.ServiceReady,
                context.ServiceDisabledReason,
                context.OperationalReady,
                context.OperationalDisabledReasons);
        return readiness.Allowed
            ? EvaluateTargetEvidenceAndVersion(
                policy,
                context.ExpectedVersion,
                context.GoodFreshDeviceEvidence,
                context.TargetStateEvidence)
            : readiness;
    }

    public static CommandGateDecision EvaluateAuthorizationAndIntent(
        CommandGatePolicy policy,
        bool permissionGranted,
        bool recentReauthenticationSatisfied,
        string? reason)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (!permissionGranted)
        {
            return CommandGateDecision.Deny(
                "PermissionDenied",
                $"Permission '{policy.RequiredPermission}' is required.",
                "Ask an administrator to grant the required atomic permission; changing the HMI cannot bypass Server authorization.");
        }

        if (policy.RequiresRecentReauthentication && !recentReauthenticationSatisfied)
        {
            return CommandGateDecision.Deny(
                "RecentReauthenticationRequired",
                "A recent Server-verified reauthentication is required for this high-risk Command.",
                "Reauthenticate with the current account, then review the target, impact and risk before resubmitting.");
        }

        if (policy.RequiresReason && string.IsNullOrWhiteSpace(reason))
        {
            return CommandGateDecision.Deny(
                "CommandReasonRequired",
                "A non-empty reason is required for this Command.",
                "Enter the operational reason that will be retained with the Command audit trail.");
        }

        return CommandGateDecision.Permit;
    }

    public static CommandGateDecision EvaluateRuntimeEvidence(
        CommandGatePolicy policy,
        long? expectedVersion,
        string operatingMode,
        string runtimeState,
        bool serviceReady,
        string? serviceDisabledReason,
        bool operationalReady,
        IReadOnlyList<string> operationalDisabledReasons,
        bool goodFreshDeviceEvidence,
        bool targetStateEvidence)
    {
        var readiness = EvaluateRuntimeReadiness(
            policy,
            operatingMode,
            runtimeState,
            serviceReady,
            serviceDisabledReason,
            operationalReady,
            operationalDisabledReasons);
        return readiness.Allowed
            ? EvaluateTargetEvidenceAndVersion(
                policy,
                expectedVersion,
                goodFreshDeviceEvidence,
                targetStateEvidence)
            : readiness;
    }

    public static CommandGateDecision EvaluateRuntimeReadiness(
        CommandGatePolicy policy,
        string operatingMode,
        string runtimeState,
        bool serviceReady,
        string? serviceDisabledReason,
        bool operationalReady,
        IReadOnlyList<string> operationalDisabledReasons)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(operationalDisabledReasons);

        if (!policy.AllowedOperatingModes.Contains(operatingMode))
        {
            return CommandGateDecision.Deny(
                "OperatingModeNotAllowed",
                $"Command '{policy.CommandType}' is not allowed while OperatingMode is '{operatingMode}'.",
                $"Wait for or request an allowed OperatingMode: {string.Join(", ", policy.AllowedOperatingModes.Order(StringComparer.Ordinal))}.");
        }

        if (!policy.AllowedRuntimeStates.Contains(runtimeState))
        {
            return CommandGateDecision.Deny(
                "RuntimeStateNotAllowed",
                $"Command '{policy.CommandType}' is not allowed while RuntimeState is '{runtimeState}'.",
                $"Resolve the current Runtime state before retrying. Allowed states: {string.Join(", ", policy.AllowedRuntimeStates.Order(StringComparer.Ordinal))}.");
        }

        if (policy.RequiresServiceReady && !serviceReady)
        {
            var reason = string.IsNullOrWhiteSpace(serviceDisabledReason)
                ? "ServiceNotReady"
                : serviceDisabledReason;
            return CommandGateDecision.Deny(
                reason,
                reason,
                "Wait for ServiceReady and acquire a fresh Bootstrap/Snapshot before retrying with the same CommandId.");
        }

        if (policy.RequiresOperationalReady && !operationalReady)
        {
            var evidence = operationalDisabledReasons.Count > 0
                ? operationalDisabledReasons[0]
                : "OperationalReady=false";
            return CommandGateDecision.Deny(
                "OperationalNotReady",
                evidence,
                "Use diagnostics or Recovery to resolve the authoritative Server/PLC evidence before retrying.");
        }

        return CommandGateDecision.Permit;
    }

    public static CommandGateDecision EvaluateTargetEvidenceAndVersion(
        CommandGatePolicy policy,
        long? expectedVersion,
        bool goodFreshDeviceEvidence,
        bool targetStateEvidence)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (policy.RequiresGoodFreshDeviceEvidence && !goodFreshDeviceEvidence)
        {
            return CommandGateDecision.Deny(
                "DeviceEvidenceNotReady",
                "The target device does not have Good Quality and Freshness evidence.",
                "Inspect Connection, Quality, Freshness, SourceTimestamp and ReceivedAt before retrying.");
        }

        if (policy.RequiresTargetStateEvidence && !targetStateEvidence)
        {
            return CommandGateDecision.Deny(
                "TargetStateGateNotSatisfied",
                "The target Server state or interlock evidence does not permit this Command.",
                "Reload the target projection and inspect its authoritative disabledReason before retrying.");
        }

        if (policy.RequiresExpectedVersion && expectedVersion is null)
        {
            return CommandGateDecision.Deny(
                "ExpectedVersionRequired",
                "expectedVersion is required for this state-changing Command.",
                "Reload the current Server projection and resubmit with its version and a new CommandId.");
        }

        return CommandGateDecision.Permit;
    }
}
