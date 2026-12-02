import { defineStore } from 'pinia'
import { toRaw } from 'vue'
import type { BootstrapResponse, ClientRuntimeState, RuntimeSnapshot } from '@/contracts/runtime'
import type { ValidatedRealtimeEnvelope } from '@/contracts/schemas'
import { useDictStore } from './dict.store'

interface RuntimeState {
  clientState: ClientRuntimeState
  bootstrap: BootstrapResponse | null
  snapshot: RuntimeSnapshot | null
  lastError: string | null
  resyncReason: string | null
  recipeProjectionRevision: number
  batchProjectionRevision: number
  palletProjectionRevision: number
  labelProjectionRevision: number
  bomProjectionRevision: number
  recoveryProjectionRevision: number
  controlLeaseProjectionRevision: number
  diagnosticsDrawerOpen: boolean
  activePlcDialog: {
    area: string
    dialogCode: string
    dialogType: string
    dialogMessage: string
    isRequested: boolean
    changedAt: string
  } | null
}

export const useRuntimeStore = defineStore('runtime', {
  state: (): RuntimeState => ({
    clientState: 'Bootstrapping',
    bootstrap: null,
    snapshot: null,
    lastError: null,
    resyncReason: null,
    recipeProjectionRevision: 0,
    batchProjectionRevision: 0,
    palletProjectionRevision: 0,
    labelProjectionRevision: 0,
    bomProjectionRevision: 0,
    recoveryProjectionRevision: 0,
    controlLeaseProjectionRevision: 0,
    diagnosticsDrawerOpen: false,
    activePlcDialog: null,
  }),
  getters: {
    live: (state) => state.clientState === 'Live',
    dangerousActionsAllowed: (state) =>
      state.clientState === 'Live' &&
      state.bootstrap?.operationalReady === true &&
      state.bootstrap.serverReleaseId === __HMI_RELEASE_ID__ &&
      state.snapshot?.operationalReady === true,
    criticalAlarm: (state) =>
      state.snapshot?.activeAlarms.find((alarm) => alarm.severity === 'Critical' && !alarm.acknowledged) ??
      null,
    disabledReason(): string | null {
      if (this.clientState === 'VersionMismatch') return 'Server 与 HMI ReleaseId 不一致'
      if (this.clientState === 'Offline') return 'DPS Server 离线'
      if (this.clientState !== 'Live') return `实时状态为 ${this.clientState}`
      if (!this.bootstrap?.operationalReady) return 'OperationalReady=false，生产控制已阻断'
      return null
    },
  },
  actions: {
    toggleDiagnosticsDrawer(force?: boolean): void {
      this.diagnosticsDrawerOpen = typeof force === 'boolean' ? force : !this.diagnosticsDrawerOpen
    },
    beginBootstrap(): void {
      this.clientState = 'Bootstrapping'
      this.bootstrap = null
      this.snapshot = null
      this.lastError = null
      this.resyncReason = null
    },
    acceptBootstrap(bootstrap: BootstrapResponse): boolean {
      this.bootstrap = bootstrap
      if (
        bootstrap.serverReleaseId !== __HMI_RELEASE_ID__ ||
        bootstrap.hmiReleaseId !== __HMI_RELEASE_ID__ ||
        bootstrap.apiContractVersion !== __API_CONTRACT_VERSION__ ||
        bootstrap.realtimeContractVersion !== __REALTIME_CONTRACT_VERSION__
      ) {
        this.clientState = 'VersionMismatch'
        this.resyncReason = 'ReleaseId 或 ContractVersion 不兼容'
        return false
      }
      return true
    },
    replaceSnapshot(snapshot: RuntimeSnapshot): void {
      this.snapshot = structuredClone(snapshot)
      this.resyncReason = null
    },
    markLive(): boolean {
      if (!this.bootstrap || !this.snapshot || this.clientState !== 'Resyncing') return false
      this.clientState = 'Live'
      this.lastError = null
      this.resyncReason = null
      return true
    },
    resetForAnonymous(): void {
      this.bootstrap = null
      this.snapshot = null
      this.clientState = 'Bootstrapping'
      this.lastError = null
      this.resyncReason = null
      useDictStore().invalidateAll()
    },
    markReconnecting(): void {
      this.clientState = 'Reconnecting'
      useDictStore().invalidateAll()
    },
    markStale(reason: string): void {
      this.clientState = 'Stale'
      this.resyncReason = reason
    },
    lockProjection(reason: string): void {
      this.clientState = 'Stale'
      this.snapshot = null
      this.lastError = null
      this.resyncReason = reason
      useDictStore().invalidateAll()
    },
    markResyncing(reason: string): void {
      this.clientState = 'Resyncing'
      this.resyncReason = reason
    },
    markOffline(error: unknown): void {
      this.clientState = 'Offline'
      this.lastError = error instanceof Error ? error.message : 'DPS Server 不可用'
    },
    canApply(envelope: ValidatedRealtimeEnvelope, whileResyncing = false): boolean {
      const snapshot = this.snapshot
      const stateAllowsProjection =
        this.clientState === 'Live' || (whileResyncing && this.clientState === 'Resyncing')
      if (!snapshot || !stateAllowsProjection) return false
      return (
        envelope.serverEpoch === snapshot.serverEpoch &&
        envelope.streamSeq === snapshot.lastStreamSeq + 1 &&
        envelope.snapshotVersion >= snapshot.snapshotVersion
      )
    },
    applyEnvelope(envelope: ValidatedRealtimeEnvelope, whileResyncing = false): boolean {
      if (!this.canApply(envelope, whileResyncing) || !this.snapshot) return false
      const next = structuredClone(toRaw(this.snapshot))
      next.lastStreamSeq = envelope.streamSeq
      next.snapshotVersion = envelope.snapshotVersion
      next.generatedAt = envelope.occurredAt

      if (envelope.type === 'CommandStateChanged') {
        next.activeCommands = upsertByKey(
          next.activeCommands,
          { ...envelope.data, updatedAt: envelope.occurredAt },
          'commandId',
        )
      } else if (envelope.type === 'RecipeVersionChanged') {
        this.recipeProjectionRevision += 1
      } else if (envelope.type === 'BatchChanged') {
        this.batchProjectionRevision += 1
      } else if (envelope.type === 'BarcodeLabelChanged') {
        this.labelProjectionRevision += 1
      } else if (envelope.type === 'BomChanged') {
        this.bomProjectionRevision += 1
      } else if (envelope.type === 'RecoveryCaseChanged') {
        this.recoveryProjectionRevision += 1
      } else if (envelope.type === 'ControlLeaseChanged') {
        this.controlLeaseProjectionRevision += 1
      } else if (envelope.type === 'SystemDictUpdated') {
        useDictStore().handleSystemDictUpdated(envelope.data)
      } else if (envelope.type === 'PlcDialogChanged') {
        if (envelope.data.isRequested) {
          this.activePlcDialog = envelope.data
        } else if (this.activePlcDialog?.area === envelope.data.area) {
          this.activePlcDialog = null
        }
      } else {
        this.palletProjectionRevision += 1
      }
      this.snapshot = next
      return true
    },
    dismissPlcDialog(area?: string): void {
      if (!area || this.activePlcDialog?.area === area) {
        this.activePlcDialog = null
      }
    },
  },
})

function upsertByKey<T extends Record<K, string>, K extends keyof T>(items: T[], value: T, key: K): T[] {
  return items.some((item) => item[key] === value[key])
    ? items.map((item) => (item[key] === value[key] ? value : item))
    : [...items, value]
}
