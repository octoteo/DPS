import { describe, expect, it } from 'vitest'
import { COMMAND_POLICIES, evaluateCommandGate, type CommandGateContext } from '@/security/command-gates'
import { PERMISSIONS } from '@/security/permissions'
import { QUERY_POLICIES, assertQueryActive } from '@/security/query-access'
import { ROUTE_ACCESS, routePermission } from '@/security/route-access'

describe('Calibration Security and Gate Consistency Challenge', () => {
  const baseContext: CommandGateContext = {
    permissions: [PERMISSIONS.calibrationEdit],
    clientState: 'Live',
    recentReauthenticationSatisfied: true,
    reason: '安全审计与标定维护',
    expectedVersion: 1,
    serviceReady: true,
    operationalReady: false,
    operationalDisabledReasons: [],
    operatingMode: 'Manual',
    runtimeState: 'Ready',
    goodFreshDeviceEvidence: false,
    targetStateEvidence: true,
  }

  describe('Command Gate: Calibration.Save', () => {
    const policy = COMMAND_POLICIES['Calibration.Save']

    it('enforces exact contract identity and high-risk flags', () => {
      expect(policy).toBeDefined()
      expect(policy.commandType).toBe('Calibration.Save')
      expect(policy.permission).toBe(PERMISSIONS.calibrationEdit)
      expect(policy.implementation).toBe('Active')
      expect(policy.riskLevel).toBe('High')
      expect(policy.allowedOperatingModes).toEqual(['Manual'])
      expect(policy.allowedRuntimeStates).toEqual(['Ready', 'Paused', 'Maintenance'])
      expect(policy.requiresRecentReauthentication).toBe(true)
      expect(policy.requiresReason).toBe(true)
      expect(policy.requiresExpectedVersion).toBe(true)
      expect(policy.requiresTargetStateEvidence).toBe(true)
    })

    it('permits Submit when all security and mode conditions are satisfied', () => {
      const decision = evaluateCommandGate(policy, baseContext, 'Submit')
      expect(decision.allowed).toBe(true)
    })

    it('strictly rejects non-Manual operating modes (Automatic, Unknown)', () => {
      // 1. Automatic 模式
      const autoDecision = evaluateCommandGate(
        policy,
        { ...baseContext, operatingMode: 'Automatic' },
        'Submit',
      )
      expect(autoDecision.allowed).toBe(false)
      expect(autoDecision.code).toBe('OperatingModeNotAllowed')

      // 2. Unknown 模式
      const unknownDecision = evaluateCommandGate(
        policy,
        { ...baseContext, operatingMode: 'Unknown' },
        'Submit',
      )
      expect(unknownDecision.allowed).toBe(false)
      expect(unknownDecision.code).toBe('OperatingModeNotAllowed')
    })

    it('strictly rejects non-allowed runtime states (Faulted, Initializing, Stopping)', () => {
      // 1. Faulted 故障态
      const faultedDecision = evaluateCommandGate(
        policy,
        { ...baseContext, runtimeState: 'Faulted' },
        'Submit',
      )
      expect(faultedDecision.allowed).toBe(false)
      expect(faultedDecision.code).toBe('RuntimeStateNotAllowed')

      // 2. Initializing 初始化态
      const initDecision = evaluateCommandGate(
        policy,
        { ...baseContext, runtimeState: 'Initializing' },
        'Submit',
      )
      expect(initDecision.allowed).toBe(false)
      expect(initDecision.code).toBe('RuntimeStateNotAllowed')

      // 3. Stopping 停止态
      const stopDecision = evaluateCommandGate(policy, { ...baseContext, runtimeState: 'Stopping' }, 'Submit')
      expect(stopDecision.allowed).toBe(false)
      expect(stopDecision.code).toBe('RuntimeStateNotAllowed')
    })

    it('strictly rejects when lacking Calibration.Edit atomic permission', () => {
      const decision = evaluateCommandGate(
        policy,
        { ...baseContext, permissions: [PERMISSIONS.calibrationRead, PERMISSIONS.productionRead] },
        'Submit',
      )
      expect(decision.allowed).toBe(false)
      expect(decision.code).toBe('PermissionDenied')
    })

    it('strictly rejects Submit when recent reauthentication is unsatisfied', () => {
      const decision = evaluateCommandGate(
        policy,
        { ...baseContext, recentReauthenticationSatisfied: false },
        'Submit',
      )
      expect(decision.allowed).toBe(false)
      expect(decision.code).toBe('RecentReauthenticationRequired')
    })

    it('strictly rejects Submit when audit reason is empty or missing', () => {
      // 1. reason is null
      const nullReason = evaluateCommandGate(policy, { ...baseContext, reason: null }, 'Submit')
      expect(nullReason.allowed).toBe(false)
      expect(nullReason.code).toBe('CommandReasonRequired')

      // 2. reason is blank
      const blankReason = evaluateCommandGate(policy, { ...baseContext, reason: '   ' }, 'Submit')
      expect(blankReason.allowed).toBe(false)
      expect(blankReason.code).toBe('CommandReasonRequired')
    })

    it('strictly rejects Submit when expectedVersion is null or missing', () => {
      const decision = evaluateCommandGate(policy, { ...baseContext, expectedVersion: null }, 'Submit')
      expect(decision.allowed).toBe(false)
      expect(decision.code).toBe('ExpectedVersionRequired')
    })
  })

  describe('Query Access: CalibrationOverview', () => {
    it('defines CalibrationOverview matching the Server contract', () => {
      const query = QUERY_POLICIES.CalibrationOverview
      expect(query).toBeDefined()
      expect(query.path).toBe('/api/v1/calibration')
      expect(query.method).toBe('GET')
      expect(query.permission).toBe(PERMISSIONS.calibrationRead)
      expect(query.implementation).toBe('Active')
      expect(query.allowsOperationalNotReady).toBe(true)
      expect(query.pagination).toBe('None')

      expect(() => assertQueryActive('CalibrationOverview')).not.toThrow()
    })
  })

  describe('Route Access: /system/calibration', () => {
    it('enforces Calibration.Read permission on system calibration route', () => {
      expect(routePermission('/system/calibration')).toBe(PERMISSIONS.calibrationRead)
      const routePolicy = ROUTE_ACCESS['/system/calibration']
      expect(routePolicy).toBeDefined()
      expect(routePolicy.requiresAuth).toBe(true)
      expect(routePolicy.allowsOperationalNotReady).toBe(true)
      expect(routePolicy.implementation).toBe('ReadProjection')
    })
  })
})
