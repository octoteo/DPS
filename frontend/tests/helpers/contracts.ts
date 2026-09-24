import type { BootstrapResponse, RuntimeSnapshot } from '@/contracts/runtime'

export const timestamp = '2026-08-11T00:00:00.000Z'

export function makeBootstrap(overrides: Partial<BootstrapResponse> = {}): BootstrapResponse {
  return {
    apiContractVersion: __API_CONTRACT_VERSION__,
    realtimeContractVersion: __REALTIME_CONTRACT_VERSION__,
    serverReleaseId: __HMI_RELEASE_ID__,
    hmiReleaseId: __HMI_RELEASE_ID__,
    schemaVersions: { dps: '1', identity: '1' },
    serverEpoch: 'EPOCH-TEST-1',
    runtimeState: 'Ready',
    serviceReady: true,
    operationalReady: true,
    operationalDisabledReasons: [],
    currentUser: {
      userId: 'USER-TEST',
      userName: 'test-user',
      displayName: 'Test User',
      roles: ['Engineer'],
      permissions: ['Production.Read', 'Device.Read'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: '2026-08-11T08:00:00.000Z',
      recentReauthenticationUntil: null,
    },
    serverTime: timestamp,
    ...overrides,
  }
}

export function makeSnapshot(overrides: Partial<RuntimeSnapshot> = {}): RuntimeSnapshot {
  return {
    serverEpoch: 'EPOCH-TEST-1',
    snapshotVersion: 10,
    lastStreamSeq: 10,
    generatedAt: timestamp,
    operatingMode: 'Automatic',
    runtimeState: 'Ready',
    serviceReady: true,
    operationalReady: true,
    operationalDisabledReasons: [],
    devices: [],
    activeCommandCount: 0,
    activeCommandsTruncated: false,
    activeCommands: [],
    activeAlarms: [],
    ...overrides,
  }
}
