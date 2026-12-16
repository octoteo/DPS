import { describe, expect, it } from 'vitest'
import {
  COMMAND_POLICIES,
  evaluateCommandGate,
  type CommandGateContext,
  type CommandGatePolicy,
} from '@/security/command-gates'

const liveContext: CommandGateContext = {
  permissions: ['System.Read'],
  clientState: 'Live',
  recentReauthenticationSatisfied: false,
  reason: null,
  expectedVersion: null,
  serviceReady: true,
  operationalReady: false,
  operationalDisabledReasons: ['TODO_SITE_CONFIRMATION'],
  operatingMode: 'Unknown',
  runtimeState: 'Maintenance',
  goodFreshDeviceEvidence: false,
  targetStateEvidence: false,
}

describe('Command gate catalog', () => {
  it('allows only implemented Commands in the current Draft', () => {
    const active = Object.values(COMMAND_POLICIES).filter((policy) => policy.implementation === 'Active')

    expect(active.map((policy) => policy.commandType)).toEqual([
      'System.Ping',
      'Material.Save',
      'Material.Delete',
      'Bom.CreateHeader',
      'Bom.UpdateHeader',
      'Bom.DeleteHeader',
      'Bom.BatchDeleteHeaders',
      'Bom.AddItem',
      'Bom.UpdateItem',
      'Bom.RemoveItem',
      'Bom.BatchRemoveItems',
      'Bom.BatchImport',
      'Capability.SaveDraft',
      'Recipe.SaveDraft',
      'Recipe.CreateRevision',
      'Recipe.Publish',
      'Station.Register',
      'Station.UpdateConfig',
      'Station.SetPalletPresence',
      'Label.BindMaterial',
      'Label.Create',
      'Label.Remove',
      'Label.BatchRemove',
      'Label.Update',
      'Label.BatchImport',
      'Label.SyncFromMes',
      'Pallet.Save',
      'Pallet.Delete',
      'Pallet.StartCycle',
      'Pallet.RequestClear',
      'Pallet.ConfirmCleared',
      'Pallet.UpdateOrder',
      'Pallet.DeleteOrder',
      'Pallet.BatchDeleteOrders',
      'Device.WritePoint',
      'Device.StartJog',
      'Device.StopJog',
      'Device.Home',
      'Device.Park',
      'Device.SetSuction',
      'Device.ManualPosition',
      'Device.SetAxisEnable',
      'Device.ResetFlow',
      'Device.Calibrate',
      'Device.AcknowledgePlcDialog',
      'Calibration.Save',
      'Alarm.Acknowledge',
      'Alarm.Reset',
      'Capability.Activate',
      'Device.LedgerSave',
      'Device.LedgerActivate',
      'Device.LedgerDraftDiscard',
      'Observation.Resynchronize',
      'Observation.Rebuild',
      'ControlLease.Acquire',
      'ControlLease.Heartbeat',
      'ControlLease.Release',
      'ControlLease.ForceTakeover',
      'RemoteControl.SetEnabled',
      'Recovery.ResolveTask',
      'Inspection.RecollectPickArrival',
      'User.Disable',
      'User.ResetPassword',
      'Role.SavePermissions',
      'User.Create',
      'User.AssignRoles',
      'Role.Create',
      'SystemConfig.Save',
      'SystemConfig.Delete',
      'DictType.Save',
      'DictType.Delete',
      'DictData.Save',
      'DictData.Delete',
    ])
    expect(evaluateCommandGate(COMMAND_POLICIES['System.Ping'], liveContext).allowed).toBe(true)
    expect(
      evaluateCommandGate(COMMAND_POLICIES['Material.Save'], {
        ...liveContext,
        permissions: ['Material.Edit'],
        targetStateEvidence: true,
      }).allowed,
    ).toBe(true)
  })

  it('keeps planned operations fail-closed even when all dynamic evidence is favorable', () => {
    const policy = COMMAND_POLICIES['Material.Import']
    const decision = evaluateCommandGate(policy, {
      ...liveContext,
      permissions: [policy.permission],
      recentReauthenticationSatisfied: true,
      reason: 'approved release',
      expectedVersion: 8,
      operationalReady: true,
      operatingMode: 'Manual',
      runtimeState: 'Ready',
      goodFreshDeviceEvidence: true,
      targetStateEvidence: true,
    })

    expect(decision.allowed).toBe(false)
    expect(decision.code).toBe('CommandNotImplemented')
    expect(decision.disabledReason).toContain('尚未实现')
  })

  it('blocks active Commands whenever the realtime projection is not Live', () => {
    const decision = evaluateCommandGate(COMMAND_POLICIES['System.Ping'], {
      ...liveContext,
      clientState: 'Stale',
    })

    expect(decision.code).toBe('RealtimeProjectionNotLive')
  })

  it('requires high-risk evidence at Submit but permits entering the confirmation flow', () => {
    const activeHighRisk: CommandGatePolicy = COMMAND_POLICIES['Recipe.Publish']
    const context: CommandGateContext = {
      ...liveContext,
      permissions: [activeHighRisk.permission],
      operatingMode: 'Manual',
      runtimeState: 'Ready',
      serviceReady: true,
      operationalReady: false,
      targetStateEvidence: true,
    }

    expect(evaluateCommandGate(activeHighRisk, context, 'Prepare').allowed).toBe(true)
    expect(evaluateCommandGate(activeHighRisk, context, 'Submit').code).toBe('RecentReauthenticationRequired')
    expect(
      evaluateCommandGate(activeHighRisk, { ...context, recentReauthenticationSatisfied: true }, 'Submit')
        .code,
    ).toBe('CommandReasonRequired')
    expect(
      evaluateCommandGate(
        activeHighRisk,
        {
          ...context,
          recentReauthenticationSatisfied: true,
          reason: 'approved release',
        },
        'Submit',
      ).code,
    ).toBe('ExpectedVersionRequired')
    expect(
      evaluateCommandGate(
        activeHighRisk,
        {
          ...context,
          recentReauthenticationSatisfied: true,
          reason: 'approved release',
          expectedVersion: 8,
        },
        'Submit',
      ).allowed,
    ).toBe(true)
  })

  it('defines every high-risk operation with reauthentication and audit reason', () => {
    for (const policy of Object.values(COMMAND_POLICIES)) {
      if (policy.riskLevel !== 'High') continue
      expect(policy.requiresRecentReauthentication, policy.commandType).toBe(true)
      expect(policy.requiresReason, policy.commandType).toBe(true)
    }
  })

  it('keeps StopJog free of operational, reason and reauthentication gates', () => {
    const stopJog = COMMAND_POLICIES['Device.StopJog']
    expect(stopJog.requiresOperationalReady).toBe(false)
    expect(stopJog.requiresRecentReauthentication).toBe(false)
    expect(stopJog.requiresReason).toBe(false)
    expect(stopJog.requiresLiveProjection).toBe(false)
  })

  it('defines the three production order maintenance commands with backend-aligned gates', () => {
    expect(COMMAND_POLICIES['Pallet.UpdateOrder']).toMatchObject({
      permission: 'Pallet.Change',
      riskLevel: 'Elevated',
      implementation: 'Active',
      requiresRecentReauthentication: false,
      requiresReason: false,
      requiresExpectedVersion: true,
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
      allowedOperatingModes: ['Manual'],
      allowedRuntimeStates: ['Ready', 'Paused', 'Maintenance'],
    })
    expect(COMMAND_POLICIES['Pallet.DeleteOrder']).toMatchObject({
      permission: 'Pallet.Change',
      riskLevel: 'High',
      implementation: 'Active',
      requiresRecentReauthentication: true,
      requiresReason: true,
      requiresExpectedVersion: true,
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
      allowedOperatingModes: ['Manual'],
      allowedRuntimeStates: ['Ready', 'Paused', 'Maintenance'],
    })
    expect(COMMAND_POLICIES['Pallet.BatchDeleteOrders']).toMatchObject({
      permission: 'Pallet.Change',
      riskLevel: 'High',
      implementation: 'Active',
      requiresRecentReauthentication: true,
      requiresReason: true,
      requiresExpectedVersion: false,
      requiresOperationalReady: false,
      requiresTargetStateEvidence: true,
      allowedOperatingModes: ['Manual'],
      allowedRuntimeStates: ['Ready', 'Paused', 'Maintenance'],
    })
  })

  it('enforces target state, version, reauthentication and reason on order submissions', () => {
    const base: CommandGateContext = {
      ...liveContext,
      permissions: ['Pallet.Change'],
      operatingMode: 'Manual',
      runtimeState: 'Maintenance',
      targetStateEvidence: true,
    }
    const update = COMMAND_POLICIES['Pallet.UpdateOrder']
    expect(
      evaluateCommandGate(update, { ...base, targetStateEvidence: false, expectedVersion: 1 }, 'Submit').code,
    ).toBe('TargetStateGateNotSatisfied')
    expect(evaluateCommandGate(update, base, 'Submit').code).toBe('ExpectedVersionRequired')
    expect(evaluateCommandGate(update, { ...base, expectedVersion: 1 }, 'Submit').allowed).toBe(true)

    const single = COMMAND_POLICIES['Pallet.DeleteOrder']
    const singleContext: CommandGateContext = {
      ...base,
      recentReauthenticationSatisfied: true,
      reason: '删除测试单据',
      expectedVersion: 1,
    }
    expect(evaluateCommandGate(single, { ...singleContext, targetStateEvidence: false }, 'Submit').code).toBe(
      'TargetStateGateNotSatisfied',
    )
    expect(
      evaluateCommandGate(single, { ...singleContext, recentReauthenticationSatisfied: false }, 'Submit')
        .code,
    ).toBe('RecentReauthenticationRequired')
    expect(evaluateCommandGate(single, { ...singleContext, reason: '  ' }, 'Submit').code).toBe(
      'CommandReasonRequired',
    )
    expect(evaluateCommandGate(single, { ...singleContext, expectedVersion: null }, 'Submit').code).toBe(
      'ExpectedVersionRequired',
    )
    expect(evaluateCommandGate(single, singleContext, 'Submit').allowed).toBe(true)

    const batch = COMMAND_POLICIES['Pallet.BatchDeleteOrders']
    const batchContext: CommandGateContext = {
      ...base,
      recentReauthenticationSatisfied: true,
      reason: '批量清理测试单据',
      expectedVersion: null,
    }
    expect(evaluateCommandGate(batch, { ...batchContext, targetStateEvidence: false }, 'Submit').code).toBe(
      'TargetStateGateNotSatisfied',
    )
    expect(
      evaluateCommandGate(batch, { ...batchContext, recentReauthenticationSatisfied: false }, 'Submit').code,
    ).toBe('RecentReauthenticationRequired')
    expect(evaluateCommandGate(batch, { ...batchContext, reason: '' }, 'Submit').code).toBe(
      'CommandReasonRequired',
    )
    expect(evaluateCommandGate(batch, batchContext, 'Submit').allowed).toBe(true)
  })
})
