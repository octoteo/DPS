import type { CurrentUserResponse } from './auth'
import type { DataQuality, FreshnessState, OperatingMode, RuntimeState } from './common'
import type { ProductionEligibilityStatus, RecipeLifecycle } from './domain'

export type ClientRuntimeState =
  'Bootstrapping' | 'Live' | 'Stale' | 'Reconnecting' | 'Resyncing' | 'Offline' | 'VersionMismatch'

export interface SchemaVersionsResponse {
  dps: string
  identity: string
}

export interface BootstrapResponse {
  apiContractVersion: string
  realtimeContractVersion: string
  serverReleaseId: string
  hmiReleaseId: string
  schemaVersions: SchemaVersionsResponse
  serverEpoch: string
  runtimeState: RuntimeState
  serviceReady: boolean
  operationalReady: boolean
  operationalDisabledReasons: string[]
  currentUser: CurrentUserResponse | null
  serverTime: string
}

export interface RealtimeEnvelope<T = unknown> {
  serverEpoch: string
  snapshotVersion: number
  streamSeq: number
  occurredAt: string
  type: string
  data: T
}

export interface DeviceHealth {
  deviceId: string
  runtimeState: string
  quality: DataQuality
  freshness: FreshnessState
  sourceTimestamp: string | null
  receivedAt: string | null
  connectionEpoch: number
  version: number
  disabledReason: string | null
}

export type CommandState =
  | 'Requested'
  | 'Validating'
  | 'Accepted'
  | 'Executing'
  | 'Completed'
  | 'Rejected'
  | 'Failed'
  | 'TimedOut'
  | 'Cancelled'
  | 'Unknown'

export interface CommandProjection {
  commandId: string
  commandType: string
  state: CommandState
  version: number
  updatedAt: string
  correlationId: string
  failureCode: string | null
  failureDetail: string | null
}

export interface CommandStateChanged {
  commandId: string
  commandType: string
  state: CommandState
  version: number
  correlationId: string
  failureCode: string | null
  failureDetail: string | null
}

export interface RecipeVersionChanged {
  recipeVersionId: string
  recipeId: string
  revision: number
  version: number
  lifecycle: RecipeLifecycle
  productionEligibility: ProductionEligibilityStatus
  contentHash: string | null
  updatedAt: string
}

export interface AlarmProjection {
  alarmId: string
  severity: string
  code: string
  message: string
  raisedAt: string
  acknowledged: boolean
}

export interface RuntimeSnapshot {
  serverEpoch: string
  snapshotVersion: number
  lastStreamSeq: number
  generatedAt: string
  operatingMode: OperatingMode
  runtimeState: RuntimeState
  serviceReady: boolean
  operationalReady: boolean
  operationalDisabledReasons: string[]
  devices: DeviceHealth[]
  activeCommandCount: number
  activeCommandsTruncated: boolean
  activeCommands: CommandProjection[]
  activeAlarms: AlarmProjection[]
}

export interface PalletStationProjection {
  id: string
  zone: 'Upper' | 'Lower'
  state: 'Empty' | 'Stacking' | 'Full' | 'Faulted'
  completedBoxes: number
  plannedBoxes: number
  recipeVersionId: string | null
  version: number
}
