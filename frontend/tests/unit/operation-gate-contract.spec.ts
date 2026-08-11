import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import { COMMAND_POLICIES, type CommandGatePolicy } from '@/security/command-gates'
import { QUERY_POLICIES } from '@/security/query-access'
import { ROUTE_ACCESS } from '@/security/route-access'

interface MatrixRoutePolicy {
  path: string
  permission: string | null
  requiresAuth: boolean
  allowsOperationalNotReady: boolean
  implementation: string
}

interface MatrixQueryPolicy {
  queryType: string
  method: string
  path: string
  permission: string | null
  implementation: string
  allowsOperationalNotReady: boolean
  pagination: string
}

type GateFlags = Pick<
  CommandGatePolicy,
  | 'riskLevel'
  | 'requiresLiveProjection'
  | 'requiresRecentReauthentication'
  | 'requiresReason'
  | 'requiresExpectedVersion'
  | 'requiresServiceReady'
  | 'requiresOperationalReady'
  | 'requiresGoodFreshDeviceEvidence'
  | 'requiresTargetStateEvidence'
>

interface MatrixCommandPolicy {
  commandType: string
  permission: string
  implementation: string
  profile: string
  allowedOperatingModes: string[]
  allowedRuntimeStates: string[]
  overrides?: Partial<GateFlags>
}

interface OperationGateMatrix {
  contractVersion: string
  status: string
  routePolicies: MatrixRoutePolicy[]
  queryPolicies: MatrixQueryPolicy[]
  gateProfiles: Record<string, GateFlags>
  commandPolicies: MatrixCommandPolicy[]
}

const matrix = JSON.parse(
  readFileSync(resolve(process.cwd(), '..', 'contracts', 'operation-gate-matrix.json'), 'utf8'),
) as OperationGateMatrix

describe('Operation gate machine contract', () => {
  it('matches the current Draft Contract identity', () => {
    expect(matrix.contractVersion).toBe(__CONTRACT_VERSION__)
    expect(matrix.status).toBe('draft')
  })

  it('matches every frontend Route policy exactly', () => {
    const contractRoutes = Object.fromEntries(
      matrix.routePolicies.map(({ path, ...policy }) => [path, policy]),
    )

    expect(contractRoutes).toEqual(ROUTE_ACCESS)
  })

  it('matches every frontend Query policy exactly', () => {
    const contractQueries = Object.fromEntries(
      matrix.queryPolicies.map(({ queryType, ...policy }) => [queryType, policy]),
    )

    expect(contractQueries).toEqual(QUERY_POLICIES)
  })

  it('matches every frontend Command policy after profile expansion', () => {
    const expanded = Object.fromEntries(
      matrix.commandPolicies.map((command) => {
        const profile = matrix.gateProfiles[command.profile]
        expect(profile, command.commandType).toBeDefined()
        return [
          command.commandType,
          {
            commandType: command.commandType,
            permission: command.permission,
            implementation: command.implementation,
            ...profile,
            ...command.overrides,
            allowedOperatingModes: command.allowedOperatingModes,
            allowedRuntimeStates: command.allowedRuntimeStates,
          },
        ]
      }),
    )

    expect(expanded).toEqual(COMMAND_POLICIES)
  })
})
