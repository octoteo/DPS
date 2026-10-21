import { describe, expect, it } from 'vitest'
import { COMMAND_POLICIES, evaluateCommandGate, type CommandGateContext } from '@/security/command-gates'
import { PERMISSIONS } from '@/security/permissions'

describe('Device Command Gates Verification (Milestone 6 / R2)', () => {
  const baseDeviceContext: CommandGateContext = {
    permissions: [PERMISSIONS.deviceControl, PERMISSIONS.calibrationEdit, PERMISSIONS.alarmAcknowledge],
    clientState: 'Live',
    recentReauthenticationSatisfied: true,
    reason: '手动维护台受控操作测试',
    expectedVersion: 1,
    serviceReady: true,
    operationalReady: true,
    operationalDisabledReasons: [],
    operatingMode: 'Manual',
    runtimeState: 'Ready',
    goodFreshDeviceEvidence: true,
    targetStateEvidence: true,
  }

  describe('Device.StartJog Gate Policy', () => {
    const policy = COMMAND_POLICIES['Device.StartJog']

    it('enforces exact contract identity and security requirements', () => {
      expect(policy).toBeDefined()
      expect(policy.commandType).toBe('Device.StartJog')
      expect(policy.permission).toBe(PERMISSIONS.deviceControl)
      expect(policy.implementation).toBe('Active')
      expect(policy.riskLevel).toBe('Elevated')
      expect(policy.requiresRecentReauthentication).toBe(false)
      expect(policy.requiresReason).toBe(false)
      expect(policy.requiresExpectedVersion).toBe(false)
      expect(policy.allowedOperatingModes).toEqual(['Manual'])
      expect(policy.allowedRuntimeStates).toEqual(['Ready', 'Paused', 'Maintenance'])
      expect(policy.requiresGoodFreshDeviceEvidence).toBe(true)
      expect(policy.requiresTargetStateEvidence).toBe(true)
    })

    it('permits Submit when manual mode, fresh device evidence and valid state are present', () => {
      const decision = evaluateCommandGate(policy, baseDeviceContext, 'Submit')
      expect(decision.allowed).toBe(true)
    })

    it('rejects when operating mode is Automatic or Unknown', () => {
      const autoDecision = evaluateCommandGate(
        policy,
        { ...baseDeviceContext, operatingMode: 'Automatic' },
        'Submit',
      )
      expect(autoDecision.allowed).toBe(false)
      expect(autoDecision.code).toBe('OperatingModeNotAllowed')

      const unknownDecision = evaluateCommandGate(
        policy,
        { ...baseDeviceContext, operatingMode: 'Unknown' },
        'Submit',
      )
      expect(unknownDecision.allowed).toBe(false)
      expect(unknownDecision.code).toBe('OperatingModeNotAllowed')
    })

    it('rejects when runtime state is Faulted or Initializing', () => {
      const faulted = evaluateCommandGate(policy, { ...baseDeviceContext, runtimeState: 'Faulted' }, 'Submit')
      expect(faulted.allowed).toBe(false)
      expect(faulted.code).toBe('RuntimeStateNotAllowed')

      const init = evaluateCommandGate(
        policy,
        { ...baseDeviceContext, runtimeState: 'Initializing' },
        'Submit',
      )
      expect(init.allowed).toBe(false)
      expect(init.code).toBe('RuntimeStateNotAllowed')
    })

    it('rejects when device evidence is missing', () => {
      const noDevice = evaluateCommandGate(
        policy,
        { ...baseDeviceContext, goodFreshDeviceEvidence: false },
        'Submit',
      )
      expect(noDevice.allowed).toBe(false)
      expect(noDevice.code).toBe('DeviceEvidenceNotReady')
    })

    it('rejects when lacking deviceControl permission', () => {
      const noPerm = evaluateCommandGate(policy, { ...baseDeviceContext, permissions: [] }, 'Submit')
      expect(noPerm.allowed).toBe(false)
      expect(noPerm.code).toBe('PermissionDenied')
    })
  })

  describe('Device.StopJog Gate Policy (Safety Emergency Stop)', () => {
    const policy = COMMAND_POLICIES['Device.StopJog']

    it('is relaxed to allow stopping in ANY operating mode and ANY runtime state', () => {
      expect(policy).toBeDefined()
      expect(policy.commandType).toBe('Device.StopJog')
      expect(policy.implementation).toBe('Active')
      expect(policy.requiresOperationalReady).toBe(false)
      expect(policy.requiresLiveProjection).toBe(false)

      // StopJog must be allowed even in Automatic mode and Faulted state
      const decision = evaluateCommandGate(
        policy,
        {
          ...baseDeviceContext,
          operatingMode: 'Automatic',
          runtimeState: 'Faulted',
          operationalReady: false,
          clientState: 'Offline',
        },
        'Submit',
      )
      expect(decision.allowed).toBe(true)
    })
  })

  describe('Device.Home and Device.Park Gate Policies', () => {
    it('enforces High risk and Manual mode requirements on Home', () => {
      const policy = COMMAND_POLICIES['Device.Home']
      expect(policy.commandType).toBe('Device.Home')
      expect(policy.riskLevel).toBe('High')
      expect(policy.allowedOperatingModes).toEqual(['Manual'])

      const decision = evaluateCommandGate(policy, baseDeviceContext, 'Submit')
      expect(decision.allowed).toBe(true)

      const autoDecision = evaluateCommandGate(
        policy,
        { ...baseDeviceContext, operatingMode: 'Automatic' },
        'Submit',
      )
      expect(autoDecision.allowed).toBe(false)
    })

    it('enforces High risk and Manual mode requirements on Park', () => {
      const policy = COMMAND_POLICIES['Device.Park']
      expect(policy.commandType).toBe('Device.Park')
      expect(policy.riskLevel).toBe('High')
      expect(policy.allowedOperatingModes).toEqual(['Manual'])

      const decision = evaluateCommandGate(policy, baseDeviceContext, 'Submit')
      expect(decision.allowed).toBe(true)
    })
  })

  describe('Device.SetSuction and Device.ManualPosition Gate Policies', () => {
    it('enforces manual engineering requirements on SetSuction', () => {
      const policy = COMMAND_POLICIES['Device.SetSuction']
      expect(policy.permission).toBe(PERMISSIONS.deviceControl)
      expect(policy.allowedOperatingModes).toEqual(['Manual'])

      const decision = evaluateCommandGate(policy, baseDeviceContext, 'Submit')
      expect(decision.allowed).toBe(true)
    })

    it('enforces manual engineering requirements on ManualPosition', () => {
      const policy = COMMAND_POLICIES['Device.ManualPosition']
      expect(policy.permission).toBe(PERMISSIONS.deviceControl)
      expect(policy.allowedOperatingModes).toEqual(['Manual'])

      const decision = evaluateCommandGate(policy, baseDeviceContext, 'Submit')
      expect(decision.allowed).toBe(true)
    })
  })

  describe('Device.Calibrate and Device.AcknowledgePlcDialog Policies', () => {
    it('enforces calibrationEdit permission on Device.Calibrate', () => {
      const policy = COMMAND_POLICIES['Device.Calibrate']
      expect(policy.permission).toBe(PERMISSIONS.calibrationEdit)
      expect(policy.allowedOperatingModes).toEqual(['Manual'])

      const decision = evaluateCommandGate(policy, baseDeviceContext, 'Submit')
      expect(decision.allowed).toBe(true)

      const noPerm = evaluateCommandGate(
        policy,
        { ...baseDeviceContext, permissions: [PERMISSIONS.deviceControl] },
        'Submit',
      )
      expect(noPerm.allowed).toBe(false)
      expect(noPerm.code).toBe('PermissionDenied')
    })

    it('allows alarmAcknowledge permission on Device.AcknowledgePlcDialog in any mode', () => {
      const policy = COMMAND_POLICIES['Device.AcknowledgePlcDialog']
      expect(policy.permission).toBe(PERMISSIONS.alarmAcknowledge)

      const autoDecision = evaluateCommandGate(
        policy,
        { ...baseDeviceContext, operatingMode: 'Automatic', runtimeState: 'Faulted' },
        'Submit',
      )
      expect(autoDecision.allowed).toBe(true)
    })
  })

  describe('Device.SetAxisEnable and Device.ResetFlow Policies', () => {
    it('enforces Elevated risk and reason requirement on SetAxisEnable', () => {
      const policy = COMMAND_POLICIES['Device.SetAxisEnable']
      expect(policy.commandType).toBe('Device.SetAxisEnable')
      expect(policy.riskLevel).toBe('Elevated')
      expect(policy.requiresReason).toBe(true)
      expect(policy.requiresExpectedVersion).toBe(false)
      expect(policy.allowedOperatingModes).toEqual(['Manual'])

      const decision = evaluateCommandGate(policy, baseDeviceContext, 'Submit')
      expect(decision.allowed).toBe(true)

      const noReason = evaluateCommandGate(policy, { ...baseDeviceContext, reason: '' }, 'Submit')
      expect(noReason.allowed).toBe(false)
      expect(noReason.code).toBe('CommandReasonRequired')
    })

    it('enforces Elevated risk and reason requirement on ResetFlow in Faulted state', () => {
      const policy = COMMAND_POLICIES['Device.ResetFlow']
      expect(policy.commandType).toBe('Device.ResetFlow')
      expect(policy.riskLevel).toBe('Elevated')
      expect(policy.requiresReason).toBe(true)
      expect(policy.requiresExpectedVersion).toBe(false)
      expect(policy.allowedRuntimeStates).toContain('Faulted')

      const decision = evaluateCommandGate(
        policy,
        { ...baseDeviceContext, runtimeState: 'Faulted' },
        'Submit',
      )
      expect(decision.allowed).toBe(true)
    })
  })
})

