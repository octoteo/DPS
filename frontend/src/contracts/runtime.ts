import type { CurrentUserResponse } from './auth'
import type { DataQuality, FreshnessState, OperatingMode, RuntimeState } from './common'
export type { OperatingMode } from './common'
import type { ProductionEligibilityStatus, RecipeLifecycle } from './domain'
import type {
  BatchStatus,
  ControlLeaseSnapshot,
  LabelBlockReason,
  LabelStatus,
  LinePassStage,
  PalletRoute,
  PalletStationState,
  RecoveryCaseStatus,
  RecoveryTargetKind,
  RecoveryVerdict,
  WeightVerdict,
} from './production'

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
  reauthenticationEnabled?: boolean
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

export interface BatchChanged {
  batchId: string
  version: number
  status: BatchStatus
  actualQuantity: number
  changedAt: string
}

export interface PalletStationChanged {
  palletStationId: string
  stateVersion: number
  state: PalletStationState
  palletCycleId: string | null
  totalPlacedCount: number
  changedAt: string
}

export interface BarcodeLabelChanged {
  barcode: string
  version: number
  status: LabelStatus
  lineStage: LinePassStage
  verdict: WeightVerdict | null
  route: PalletRoute | null
  blockedReason: LabelBlockReason | null
  changedAt: string
}

export interface AlarmProjection {
  alarmId: string
  severity: string
  code: string
  message: string
  source: string
  raisedAt: string
  acknowledged: boolean
  version: number
  state?: string | undefined
  acknowledgedAt?: string | null | undefined
  acknowledgedBy?: string | null | undefined
  resetAt?: string | null | undefined
  resetBy?: string | null | undefined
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

// R10 收敛：产线布局视图已直接消费 contracts/production.ts 的 PalletStation Query 投影。

export interface RecoveryCaseChanged {
  caseId: string
  targetKind: RecoveryTargetKind
  targetId: string
  status: RecoveryCaseStatus
  verdict: RecoveryVerdict | null
  changedAt: string
}

// 控制权投影事件（R10）：Lease 为 null 表示策略变更；remoteControlEnabled 为 null 表示未变。
export interface ControlLeaseChanged {
  lease: ControlLeaseSnapshot | null
  remoteControlEnabled: boolean | null
  heartbeatTimeoutSeconds: number
  changedAt: string
}

export interface AlarmHistoryRequest {
  severity?: string | undefined
  source?: string | undefined
  state?: string | undefined
  keyword?: string | undefined
  startTime?: string | undefined
  endTime?: string | undefined
  limit?: number | undefined
}
