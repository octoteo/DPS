import type { ClientRuntimeState } from '@/contracts/runtime'
import type { OperatingMode, RuntimeState } from '@/contracts/common'
import type { Permission } from './permissions'
import { PERMISSIONS } from './permissions'

export type CommandRiskLevel = 'Standard' | 'Elevated' | 'High'
export type CommandImplementation = 'Active' | 'PlannedDisabled'
export type CommandGateStage = 'Prepare' | 'Submit'

export interface CommandGatePolicy {
  commandType: string
  permission: Permission
  riskLevel: CommandRiskLevel
  implementation: CommandImplementation
  requiresLiveProjection: boolean
  requiresRecentReauthentication: boolean
  requiresReason: boolean
  requiresExpectedVersion: boolean
  requiresServiceReady: boolean
  requiresOperationalReady: boolean
  requiresGoodFreshDeviceEvidence: boolean
  requiresTargetStateEvidence: boolean
  allowedOperatingModes: readonly OperatingMode[]
  allowedRuntimeStates: readonly RuntimeState[]
}

export interface CommandGateContext {
  permissions: readonly string[]
  clientState: ClientRuntimeState
  recentReauthenticationSatisfied: boolean
  reason?: string | null
  expectedVersion?: number | null
  serviceReady: boolean
  operationalReady: boolean
  operationalDisabledReasons: readonly string[]
  operatingMode: OperatingMode
  runtimeState: RuntimeState
  goodFreshDeviceEvidence: boolean
  targetStateEvidence: boolean
}

export type RuntimeCommandGateContext = Omit<
  CommandGateContext,
  'reason' | 'expectedVersion' | 'goodFreshDeviceEvidence' | 'targetStateEvidence'
>

export interface CommandGateDecision {
  allowed: boolean
  code: string | null
  disabledReason: string | null
  recoveryHint: string | null
}

const ALL_MODES = ['Unknown', 'Manual', 'Automatic'] as const satisfies readonly OperatingMode[]
const ALL_RUNTIME_STATES = [
  'Unknown',
  'Initializing',
  'Ready',
  'Paused',
  'Recovery',
  'Faulted',
  'Maintenance',
  'Stopping',
] as const satisfies readonly RuntimeState[]
const MANUAL_ENGINEERING_STATES = ['Ready', 'Paused', 'Maintenance'] as const
const MAINTENANCE_STATES = ['Maintenance'] as const
const ACTIVE_PRODUCTION_STATES = ['Ready', 'Paused'] as const

const COMMAND_POLICY_DEFINITIONS = {
  'System.Ping': command(PERMISSIONS.systemRead, 'Standard', 'Active', ALL_MODES, ALL_RUNTIME_STATES, {
    requiresOperationalReady: false,
    requiresExpectedVersion: false,
  }),
  'Production.ChangeMode': command(
    PERMISSIONS.productionControl,
    'Elevated',
    'PlannedDisabled',
    ['Manual', 'Automatic'],
    ACTIVE_PRODUCTION_STATES,
    { requiresReason: true, requiresTargetStateEvidence: true },
  ),
  'Production.Start': command(
    PERMISSIONS.productionControl,
    'Standard',
    'PlannedDisabled',
    ['Automatic'],
    ['Ready'],
    { requiresTargetStateEvidence: true },
  ),
  'Production.Pause': command(
    PERMISSIONS.productionControl,
    'Standard',
    'PlannedDisabled',
    ['Automatic'],
    ['Ready'],
    { requiresTargetStateEvidence: true },
  ),
  'Production.Stop': command(
    PERMISSIONS.productionControl,
    'Elevated',
    'PlannedDisabled',
    ['Automatic'],
    ACTIVE_PRODUCTION_STATES,
    { requiresReason: true, requiresTargetStateEvidence: true },
  ),
  'Material.Save': command(
    PERMISSIONS.materialEdit,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresExpectedVersion: false, requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Material.Delete': command(
    PERMISSIONS.materialEdit,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresExpectedVersion: true, requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Material.Import': command(
    PERMISSIONS.materialEdit,
    'Elevated',
    'PlannedDisabled',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresReason: true, requiresOperationalReady: false },
  ),
  'Bom.CreateHeader': command(
    PERMISSIONS.bomEdit,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresExpectedVersion: false, requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Bom.UpdateHeader': command(
    PERMISSIONS.bomEdit,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresExpectedVersion: true, requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Bom.DeleteHeader': command(
    PERMISSIONS.bomEdit,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresExpectedVersion: true, requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Bom.BatchDeleteHeaders': command(
    PERMISSIONS.bomEdit,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresExpectedVersion: false, requiresOperationalReady: false, requiresTargetStateEvidence: false },
  ),
  'Bom.AddItem': command(PERMISSIONS.bomEdit, 'Elevated', 'Active', ALL_MODES, MANUAL_ENGINEERING_STATES, {
    requiresExpectedVersion: false,
    requiresOperationalReady: false,
    requiresTargetStateEvidence: true,
  }),
  'Bom.UpdateItem': command(PERMISSIONS.bomEdit, 'Elevated', 'Active', ALL_MODES, MANUAL_ENGINEERING_STATES, {
    requiresExpectedVersion: true,
    requiresOperationalReady: false,
    requiresTargetStateEvidence: true,
  }),
  'Bom.RemoveItem': command(PERMISSIONS.bomEdit, 'Elevated', 'Active', ALL_MODES, MANUAL_ENGINEERING_STATES, {
    requiresExpectedVersion: true,
    requiresOperationalReady: false,
    requiresTargetStateEvidence: true,
  }),
  'Bom.BatchRemoveItems': command(
    PERMISSIONS.bomEdit,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresExpectedVersion: false, requiresOperationalReady: false, requiresTargetStateEvidence: false },
  ),
  'Bom.BatchImport': command(
    PERMISSIONS.bomEdit,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresExpectedVersion: false, requiresOperationalReady: false, requiresTargetStateEvidence: false },
  ),
  'Capability.SaveDraft': command(
    PERMISSIONS.systemConfigure,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresReason: true, requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Recipe.SaveDraft': command(
    PERMISSIONS.recipeEdit,
    'Elevated',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresExpectedVersion: false,
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Recipe.CreateRevision': command(
    PERMISSIONS.recipeEdit,
    'Elevated',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresReason: true,
      requiresExpectedVersion: true,
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Recipe.Publish': command(
    PERMISSIONS.recipePublish,
    'High',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    { requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Station.Register': command(
    PERMISSIONS.palletChange,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    {
      requiresExpectedVersion: false,
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Station.UpdateConfig': command(
    PERMISSIONS.palletChange,
    'Elevated',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresExpectedVersion: true,
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Station.SetPalletPresence': command(
    PERMISSIONS.palletChange,
    'High',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Label.BindMaterial': command(PERMISSIONS.labelEdit, 'Standard', 'Active', ALL_MODES, ALL_RUNTIME_STATES, {
    requiresOperationalReady: false,
    requiresTargetStateEvidence: false,
  }),
  'Label.Create': command(PERMISSIONS.labelEdit, 'Standard', 'Active', ALL_MODES, ALL_RUNTIME_STATES, {
    requiresOperationalReady: false,
    requiresTargetStateEvidence: false,
  }),
  'Label.Remove': command(PERMISSIONS.labelEdit, 'Standard', 'Active', ALL_MODES, ALL_RUNTIME_STATES, {
    requiresOperationalReady: false,
    requiresTargetStateEvidence: false,
  }),
  'Label.BatchRemove': command(PERMISSIONS.labelEdit, 'Standard', 'Active', ALL_MODES, ALL_RUNTIME_STATES, {
    requiresOperationalReady: false,
    requiresTargetStateEvidence: false,
  }),
  'Label.Update': command(PERMISSIONS.labelEdit, 'Standard', 'Active', ALL_MODES, ALL_RUNTIME_STATES, {
    requiresOperationalReady: false,
    requiresTargetStateEvidence: false,
  }),
  'Label.BatchImport': command(PERMISSIONS.labelEdit, 'Standard', 'Active', ALL_MODES, ALL_RUNTIME_STATES, {
    requiresOperationalReady: false,
    requiresTargetStateEvidence: false,
  }),
  'Label.SyncFromMes': command(PERMISSIONS.labelEdit, 'Standard', 'Active', ALL_MODES, ALL_RUNTIME_STATES, {
    requiresOperationalReady: false,
    requiresTargetStateEvidence: false,
  }),
  'Pallet.Save': command(
    PERMISSIONS.palletChange,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresExpectedVersion: false, requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Pallet.Delete': command(
    PERMISSIONS.palletChange,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresExpectedVersion: true, requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Pallet.StartCycle': command(
    PERMISSIONS.palletChange,
    'Elevated',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresExpectedVersion: true,
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Pallet.RequestClear': command(
    PERMISSIONS.palletChange,
    'High',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    { requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Pallet.ConfirmCleared': command(
    PERMISSIONS.palletChange,
    'High',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresOperationalReady: false,
      requiresGoodFreshDeviceEvidence: true,
      requiresTargetStateEvidence: true,
    },
  ),
  // 单据编辑：不改堆型、不删数据，风险与开单同级，不要求近期重认证。
  'Pallet.UpdateOrder': command(
    PERMISSIONS.palletChange,
    'Elevated',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresExpectedVersion: true,
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  // 单据删除：不可逆，必须近期重认证 + 填写原因。
  'Pallet.DeleteOrder': command(
    PERMISSIONS.palletChange,
    'High',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresRecentReauthentication: true,
      requiresReason: true,
      requiresExpectedVersion: true,
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  // 批量删除：每条自带 expectedVersion，故不要求顶层版本号。
  'Pallet.BatchDeleteOrders': command(
    PERMISSIONS.palletChange,
    'High',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresRecentReauthentication: true,
      requiresReason: true,
      requiresExpectedVersion: false,
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Device.TestConnection': command(
    PERMISSIONS.deviceDebug,
    'Elevated',
    'PlannedDisabled',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    { requiresReason: true, requiresOperationalReady: false },
  ),
  'Device.WritePoint': command(
    PERMISSIONS.deviceControl,
    'High',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresReason: true,
      requiresGoodFreshDeviceEvidence: true,
      requiresTargetStateEvidence: true,
      requiresOperationalReady: false,
      requiresExpectedVersion: false,
    },
  ),
  'Device.StartJog': command(
    PERMISSIONS.deviceControl,
    'Elevated',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresGoodFreshDeviceEvidence: true,
      requiresTargetStateEvidence: true,
    },
  ),
  'Device.StopJog': command(PERMISSIONS.deviceControl, 'Standard', 'Active', ALL_MODES, ALL_RUNTIME_STATES, {
    requiresLiveProjection: false,
    requiresOperationalReady: false,
    requiresTargetStateEvidence: false,
  }),
  'Device.Home': command(PERMISSIONS.deviceControl, 'High', 'Active', ['Manual'], MANUAL_ENGINEERING_STATES, {
    requiresExpectedVersion: false,
    requiresGoodFreshDeviceEvidence: true,
    requiresTargetStateEvidence: true,
  }),
  'Device.Park': command(PERMISSIONS.deviceControl, 'High', 'Active', ['Manual'], MANUAL_ENGINEERING_STATES, {
    requiresExpectedVersion: false,
    requiresGoodFreshDeviceEvidence: true,
    requiresTargetStateEvidence: true,
  }),
  'Device.SetSuction': command(
    PERMISSIONS.deviceControl,
    'High',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresExpectedVersion: false,
      requiresGoodFreshDeviceEvidence: true,
      requiresTargetStateEvidence: true,
    },
  ),
  'Device.ManualPosition': command(
    PERMISSIONS.deviceControl,
    'High',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresExpectedVersion: false,
      requiresGoodFreshDeviceEvidence: true,
      requiresTargetStateEvidence: true,
    },
  ),
  'Device.SetAxisEnable': command(
    PERMISSIONS.deviceControl,
    'Elevated',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresReason: true,
      requiresOperationalReady: false,
    },
  ),
  'Device.ResetFlow': command(
    PERMISSIONS.deviceControl,
    'Elevated',
    'Active',
    ['Manual'],
    ['Ready', 'Paused', 'Faulted', 'Maintenance'],
    {
      requiresReason: true,
      requiresOperationalReady: false,
    },
  ),
  'Device.Calibrate': command(
    PERMISSIONS.calibrationEdit,
    'High',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Device.AcknowledgePlcDialog': command(
    PERMISSIONS.alarmAcknowledge,
    'Standard',
    'Active',
    ALL_MODES,
    ALL_RUNTIME_STATES,
    {
      requiresReason: false,
      requiresExpectedVersion: false,
      requiresOperationalReady: false,
      requiresGoodFreshDeviceEvidence: false,
      requiresTargetStateEvidence: false,
    },
  ),
  'Device.ControlledWrite': highRisk(PERMISSIONS.deviceControl, ['Manual'], MANUAL_ENGINEERING_STATES, {
    requiresGoodFreshDeviceEvidence: true,
    requiresTargetStateEvidence: true,
  }),
  'Calibration.Save': command(
    PERMISSIONS.calibrationEdit,
    'High',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Alarm.Acknowledge': command(
    PERMISSIONS.alarmAcknowledge,
    'Standard',
    'Active',
    ALL_MODES,
    ALL_RUNTIME_STATES,
    { requiresReason: true, requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Alarm.Reset': command(
    PERMISSIONS.alarmReset,
    'High',
    'Active',
    ['Manual'],
    ['Ready', 'Paused', 'Faulted'],
    {
      requiresRecentReauthentication: true,
      requiresReason: true,
      requiresExpectedVersion: true,
      requiresOperationalReady: false,
      requiresGoodFreshDeviceEvidence: true,
      requiresTargetStateEvidence: true,
    },
  ),
  'Capability.Activate': command(
    PERMISSIONS.capabilityActivate,
    'High',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    { requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Device.LedgerSave': command(
    PERMISSIONS.deviceConfigure,
    'Standard',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresReason: true, requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Device.LedgerActivate': command(
    PERMISSIONS.deviceConfigure,
    'High',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresOperationalReady: false, requiresTargetStateEvidence: true },
  ),
  'Device.LedgerDraftDiscard': command(
    PERMISSIONS.deviceConfigure,
    'Standard',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    {
      requiresReason: true,
      requiresExpectedVersion: false,
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Observation.Resynchronize': command(
    PERMISSIONS.deviceDebug,
    'Standard',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresExpectedVersion: false,
      requiresOperationalReady: false,
    },
  ),
  'Observation.Rebuild': command(
    PERMISSIONS.deviceConfigure,
    'High',
    'Active',
    ['Manual'],
    MANUAL_ENGINEERING_STATES,
    {
      requiresReason: true,
      requiresRecentReauthentication: true,
      requiresExpectedVersion: false,
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Backup.Create': command(
    PERMISSIONS.backupCreate,
    'Elevated',
    'PlannedDisabled',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    { requiresReason: true, requiresOperationalReady: false },
  ),
  'Backup.Restore': highRisk(PERMISSIONS.backupRestore, ['Manual'], MAINTENANCE_STATES, {
    requiresOperationalReady: false,
    requiresTargetStateEvidence: true,
  }),
  'Upgrade.Install': highRisk(PERMISSIONS.upgradeInstall, ['Manual'], MAINTENANCE_STATES, {
    requiresOperationalReady: false,
    requiresTargetStateEvidence: true,
  }),
  'Upgrade.Rollback': highRisk(PERMISSIONS.upgradeRollback, ['Manual'], MAINTENANCE_STATES, {
    requiresOperationalReady: false,
    requiresTargetStateEvidence: true,
  }),
  'ControlLease.Acquire': command(
    PERMISSIONS.productionControl,
    'High',
    'Active',
    ['Manual'],
    ['Ready', 'Recovery', 'Maintenance'],
    {
      requiresOperationalReady: false,
      requiresExpectedVersion: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'ControlLease.Heartbeat': command(
    PERMISSIONS.productionControl,
    'Standard',
    'Active',
    ['Manual'],
    ['Ready', 'Recovery', 'Maintenance'],
    {
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'ControlLease.Release': command(
    PERMISSIONS.productionControl,
    'Standard',
    'Active',
    ['Manual'],
    ['Ready', 'Recovery', 'Maintenance'],
    {
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'ControlLease.ForceTakeover': command(
    PERMISSIONS.productionControl,
    'High',
    'Active',
    ['Manual'],
    ['Ready', 'Recovery', 'Maintenance'],
    {
      requiresOperationalReady: false,
      requiresExpectedVersion: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'RemoteControl.SetEnabled': command(
    PERMISSIONS.productionControl,
    'High',
    'Active',
    ['Manual'],
    ['Ready', 'Recovery', 'Maintenance'],
    {
      requiresOperationalReady: false,
      requiresExpectedVersion: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Recovery.ResolveTask': command(
    PERMISSIONS.recoveryResolve,
    'High',
    'Active',
    ['Manual'],
    ['Recovery', 'Maintenance'],
    {
      requiresOperationalReady: false,
      requiresExpectedVersion: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Inspection.RecollectPickArrival': command(
    PERMISSIONS.recoveryResolve,
    'High',
    'Active',
    ['Manual'],
    ['Ready', 'Paused', 'Recovery', 'Maintenance'],
    {
      requiresOperationalReady: false,
      requiresExpectedVersion: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'User.Disable': command(PERMISSIONS.userManage, 'High', 'Active', ALL_MODES, MANUAL_ENGINEERING_STATES, {
    requiresOperationalReady: false,
    requiresExpectedVersion: false,
    requiresTargetStateEvidence: true,
  }),
  'User.ResetPassword': command(
    PERMISSIONS.userManage,
    'High',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    {
      requiresOperationalReady: false,
      requiresExpectedVersion: false,
    },
  ),
  'Role.SavePermissions': command(
    PERMISSIONS.roleManage,
    'High',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    {
      requiresOperationalReady: false,
    },
  ),
  'User.Create': command(PERMISSIONS.userManage, 'High', 'Active', ALL_MODES, MANUAL_ENGINEERING_STATES, {
    requiresOperationalReady: false,
    requiresExpectedVersion: false,
    requiresTargetStateEvidence: true,
  }),
  'User.AssignRoles': command(
    PERMISSIONS.userManage,
    'High',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    {
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'Role.Create': command(PERMISSIONS.roleManage, 'High', 'Active', ALL_MODES, MANUAL_ENGINEERING_STATES, {
    requiresOperationalReady: false,
    requiresExpectedVersion: false,
    requiresTargetStateEvidence: true,
  }),
  'SystemConfig.Save': command(
    PERMISSIONS.systemConfigure,
    'High',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    {
      requiresOperationalReady: false,
      requiresExpectedVersion: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'SystemConfig.Delete': command(
    PERMISSIONS.systemConfigure,
    'High',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    {
      requiresOperationalReady: false,
      requiresExpectedVersion: false,
      requiresTargetStateEvidence: true,
    },
  ),
  'DictType.Save': command(
    PERMISSIONS.systemConfigure,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    {
      requiresOperationalReady: false,
      requiresExpectedVersion: false,
      requiresTargetStateEvidence: true,
      requiresReason: true,
    },
  ),
  'DictType.Delete': command(
    PERMISSIONS.systemConfigure,
    'High',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    {
      requiresOperationalReady: false,
      requiresExpectedVersion: true,
      requiresTargetStateEvidence: true,
    },
  ),
  'DictData.Save': command(
    PERMISSIONS.systemConfigure,
    'Elevated',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    {
      requiresOperationalReady: false,
      requiresExpectedVersion: false,
      requiresTargetStateEvidence: true,
      requiresReason: true,
    },
  ),
  'DictData.Delete': command(
    PERMISSIONS.systemConfigure,
    'High',
    'Active',
    ALL_MODES,
    MANUAL_ENGINEERING_STATES,
    {
      requiresOperationalReady: false,
      requiresExpectedVersion: true,
      requiresTargetStateEvidence: true,
    },
  ),
  'System.UpdateSettings': highRisk(PERMISSIONS.systemConfigure, ['Manual'], MANUAL_ENGINEERING_STATES, {
    requiresOperationalReady: false,
  }),
} as const satisfies Record<string, Omit<CommandGatePolicy, 'commandType'>>

export type CommandType = keyof typeof COMMAND_POLICY_DEFINITIONS

export const COMMAND_POLICIES = Object.freeze(
  Object.fromEntries(
    Object.entries(COMMAND_POLICY_DEFINITIONS).map(([commandType, policy]) => [
      commandType,
      { commandType, ...policy },
    ]),
  ),
) as Readonly<{ [K in CommandType]: CommandGatePolicy & { commandType: K } }>

export function evaluateCommandGate(
  policy: CommandGatePolicy,
  context: CommandGateContext,
  stage: CommandGateStage = 'Prepare',
): CommandGateDecision {
  if (!context.permissions.includes(policy.permission)) {
    return deny('PermissionDenied', `缺少权限 ${policy.permission}`, '联系管理员授予原子 Permission。')
  }
  if (policy.implementation !== 'Active') {
    return deny(
      'CommandNotImplemented',
      `${policy.commandType} 的生产 Command/Executor 尚未实现，当前保持阻断。`,
      '等待对应业务垂片完成 Contract、Server Gate、Executor 与验收测试。',
    )
  }
  if (policy.requiresLiveProjection && context.clientState !== 'Live') {
    return deny(
      'RealtimeProjectionNotLive',
      `实时投影状态为 ${context.clientState}，不得提交该 Command。`,
      '等待重新 Bootstrap/Snapshot 并恢复连续 SignalR 流。',
    )
  }
  if (!policy.allowedOperatingModes.includes(context.operatingMode)) {
    return deny(
      'OperatingModeNotAllowed',
      `OperatingMode=${context.operatingMode} 不允许执行 ${policy.commandType}。`,
      `允许模式：${policy.allowedOperatingModes.join('、')}。`,
    )
  }
  if (!policy.allowedRuntimeStates.includes(context.runtimeState)) {
    return deny(
      'RuntimeStateNotAllowed',
      `RuntimeState=${context.runtimeState} 不允许执行 ${policy.commandType}。`,
      `允许状态：${policy.allowedRuntimeStates.join('、')}。`,
    )
  }
  if (policy.requiresServiceReady && !context.serviceReady) {
    return deny(
      'ServiceNotReady',
      context.operationalDisabledReasons[0] ?? 'ServiceReady=false，Command 已阻断。',
      '等待服务依赖恢复并重新获取 Bootstrap/Snapshot。',
    )
  }
  if (policy.requiresOperationalReady && !context.operationalReady) {
    return deny(
      'OperationalNotReady',
      context.operationalDisabledReasons[0] ?? 'OperationalReady=false，Command 已阻断。',
      '使用诊断或 Recovery 处置权威证据后重试。',
    )
  }
  if (policy.requiresGoodFreshDeviceEvidence && !context.goodFreshDeviceEvidence) {
    return deny(
      'DeviceEvidenceNotReady',
      '目标设备缺少 Good Quality 与 Freshness 证据。',
      '检查 Connection、Quality、Freshness、SourceTimestamp 与 ReceivedAt。',
    )
  }
  if (policy.requiresTargetStateEvidence && !context.targetStateEvidence) {
    return deny(
      'TargetStateGateNotSatisfied',
      '目标对象的 Server State/Interlock 证据不满足。',
      '刷新对象投影并检查 Server 返回的 disabledReason。',
    )
  }
  if (stage === 'Submit') {
    if (policy.requiresRecentReauthentication && !context.recentReauthenticationSatisfied) {
      return deny(
        'RecentReauthenticationRequired',
        '高风险操作需要近期 Server 再认证。',
        '完成当前账号再认证后重新确认目标、影响与风险。',
      )
    }
    if (policy.requiresReason && !context.reason?.trim()) {
      return deny('CommandReasonRequired', '必须填写操作原因。', '填写将进入 Audit 的具体原因。')
    }
    if (
      policy.requiresExpectedVersion &&
      (context.expectedVersion === null || context.expectedVersion === undefined)
    ) {
      return deny(
        'ExpectedVersionRequired',
        '当前操作必须携带 expectedVersion。',
        '刷新 Server 投影并使用最新 Version 和新的 CommandId。',
      )
    }
  }
  return { allowed: true, code: null, disabledReason: null, recoveryHint: null }
}

function command(
  permission: Permission,
  riskLevel: CommandRiskLevel,
  implementation: CommandImplementation,
  allowedOperatingModes: readonly OperatingMode[],
  allowedRuntimeStates: readonly RuntimeState[],
  overrides: Partial<
    Omit<
      CommandGatePolicy,
      | 'commandType'
      | 'permission'
      | 'riskLevel'
      | 'implementation'
      | 'allowedOperatingModes'
      | 'allowedRuntimeStates'
    >
  > = {},
): Omit<CommandGatePolicy, 'commandType'> {
  return {
    permission,
    riskLevel,
    implementation,
    requiresLiveProjection: true,
    requiresRecentReauthentication: riskLevel === 'High',
    requiresReason: riskLevel === 'High',
    requiresExpectedVersion: riskLevel === 'High',
    requiresServiceReady: true,
    requiresOperationalReady: true,
    requiresGoodFreshDeviceEvidence: false,
    requiresTargetStateEvidence: false,
    allowedOperatingModes,
    allowedRuntimeStates,
    ...overrides,
  }
}

function highRisk(
  permission: Permission,
  allowedOperatingModes: readonly OperatingMode[],
  allowedRuntimeStates: readonly RuntimeState[],
  overrides: Parameters<typeof command>[5] = {},
): Omit<CommandGatePolicy, 'commandType'> {
  return command(
    permission,
    'High',
    'PlannedDisabled',
    allowedOperatingModes,
    allowedRuntimeStates,
    overrides,
  )
}

function deny(code: string, disabledReason: string, recoveryHint: string): CommandGateDecision {
  return { allowed: false, code, disabledReason, recoveryHint }
}

for (const [commandType, policy] of Object.entries(COMMAND_POLICIES)) {
  if (policy.commandType !== commandType) {
    throw new Error(`Command policy key '${commandType}' does not match '${policy.commandType}'.`)
  }
}
