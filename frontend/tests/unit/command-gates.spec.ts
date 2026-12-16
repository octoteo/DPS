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
})
