import type { OperatingMode, RuntimeState } from './common'

export interface ObservabilityDatabase {
  schemaVersion: string
  writable: boolean
  disabledReason: string | null
}

export interface RealtimeDeliveryObservability {
  ready: boolean
  lastSuccessfulCycleAt: string | null
  lastAttemptAt: string | null
  consecutiveFailures: number
  lastBatchSize: number
  lastBatchSaturated: boolean
  disabledReason: string | null
}

export interface ProcessResourceObservability {
  startedAt: string
  uptime: string
  workingSetBytes: number
  managedHeapBytes: number
  threadCount: number
}

export interface RuntimeObservability {
  serverEpoch: string
  snapshotVersion: number
  lastStreamSeq: number
  generatedAt: string
  operatingMode: OperatingMode
  runtimeState: RuntimeState
  serviceReady: boolean
  operationalReady: boolean
  disabledReasons: string[]
  dpsDatabase: ObservabilityDatabase
  identityDatabase: ObservabilityDatabase
  realtimeDelivery: RealtimeDeliveryObservability
  process: ProcessResourceObservability
}
