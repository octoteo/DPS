import type { BootstrapResponse, RuntimeSnapshot } from '@/contracts/runtime'
import { ApplicationError } from '@/api/http-client'
import type { ValidatedRealtimeEnvelope } from '@/contracts/schemas'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { PERMISSIONS } from '@/security/permissions'
import type { RealtimeHandlers, RealtimePort } from './realtime-port'

const maximumBufferedEnvelopes = 1_024
const defaultInitialEpochRetryDelays = [100, 500, 1_500] as const
const runtimeReadPermission = PERMISSIONS.productionRead
const recoveryBootstrapDelay = 5_000

type SnapshotSynchronizationOutcome = 'Synchronized' | 'EpochMismatch' | 'Superseded' | 'Failed'
type InitialCycleOutcome = 'Finished' | 'RetryEpoch'

export interface RuntimeQueryPort {
  bootstrap(): Promise<BootstrapResponse>
  runtimeSnapshot(): Promise<RuntimeSnapshot>
}

export class RealtimeCoordinator {
  private resyncPromise: Promise<boolean> | null = null
  private bufferedEnvelopes: ValidatedRealtimeEnvelope[] = []
  private acceptingEnvelopes = false
  private connected = false
  private stopping = false
  private suppressClose = false
  private connectionGeneration = 0
  private synchronizationCycle = 0
  private streamInvalidationVersion = 0
  private recoveryTimer: number | null = null

  constructor(
    private readonly query: RuntimeQueryPort,
    private readonly realtime: RealtimePort,
    private readonly initialEpochRetryDelays: readonly number[] = defaultInitialEpochRetryDelays,
    private readonly onSessionInvalidated: () => void = () => undefined,
  ) {}

  async start(): Promise<void> {
    this.clearRecoveryTimer()
    if (this.connected) await this.stop()
    this.stopping = false
    this.connected = false
    this.acceptingEnvelopes = false
    this.bufferedEnvelopes = []
    const runtime = useRuntimeStore()
    runtime.beginBootstrap()

    for (let attempt = 0; attempt <= this.initialEpochRetryDelays.length; attempt += 1) {
      if (attempt > 0) {
        const delay = this.initialEpochRetryDelays[attempt - 1] ?? 0
        runtime.markStale(
          `Bootstrap/Snapshot ServerEpoch 在启动交接期间变化；${String(delay)}ms 后执行第 ${String(attempt + 1)} 次完整同步`,
        )
        await wait(delay)
        if (this.stopWasRequested()) return
      }

      const outcome = await this.runInitialCycle(attempt > 0)
      if (outcome !== 'RetryEpoch') return
      await this.disconnectTransport()
    }

    runtime.markStale('Bootstrap/Snapshot ServerEpoch 持续变化；已达到启动重试上限')
  }

  private async runInitialCycle(preserveStale: boolean): Promise<InitialCycleOutcome> {
    const connectionGeneration = ++this.connectionGeneration
    const synchronizationCycle = ++this.synchronizationCycle
    const invalidationVersion = this.streamInvalidationVersion
    const runtime = useRuntimeStore()

    try {
      const bootstrapReady = await this.prepareBootstrap(
        'initial bootstrap',
        synchronizationCycle,
        preserveStale,
      )
      if (!bootstrapReady || !this.isCurrentConnection(connectionGeneration)) return 'Finished'

      // Subscribe before reading the Snapshot. Events received while connect/Snapshot is in flight
      // are buffered, then reconciled against Snapshot.lastStreamSeq before the UI can become Live.
      await this.realtime.connect(this.handlers(connectionGeneration))
      if (!this.isCurrentConnection(connectionGeneration)) {
        await this.disconnectTransport()
        return 'Finished'
      }
      this.connected = true
      if (this.streamInvalidationVersion !== invalidationVersion) {
        await this.disconnectTransport()
        return 'Finished'
      }
      if (!preserveStale) runtime.markResyncing('SignalR connected; acquiring initial Snapshot')

      const snapshotOperation = this.refreshSnapshot(synchronizationCycle)
      const synchronized = await this.trackSynchronization(
        snapshotOperation.then((outcome) => outcome === 'Synchronized'),
      )
      const snapshotOutcome = await snapshotOperation
      if (!synchronized || !this.isCurrentConnection(connectionGeneration)) {
        if (snapshotOutcome === 'EpochMismatch') return 'RetryEpoch'
        if (this.isCurrentSynchronization(synchronizationCycle)) await this.disconnectTransport()
        return 'Finished'
      }
      if (preserveStale) runtime.markResyncing('Snapshot 已获取；正在连续回放 Hub 缓冲')
      this.activateStream(synchronizationCycle)
      return 'Finished'
    } catch (error) {
      if (
        !this.isCurrentSynchronization(synchronizationCycle) ||
        !this.isCurrentConnection(connectionGeneration)
      ) {
        return 'Finished'
      }
      await this.disconnectTransport()
      if (isUnauthorized(error) && useSessionStore().status === 'Anonymous') runtime.resetForAnonymous()
      else {
        runtime.markOffline(error)
        this.scheduleRecoveryStart()
      }
      return 'Finished'
    }
  }

  async stop(): Promise<void> {
    this.connectionGeneration += 1
    this.synchronizationCycle += 1
    this.stopping = true
    this.connected = false
    this.acceptingEnvelopes = false
    this.bufferedEnvelopes = []
    this.clearRecoveryTimer()
    await this.realtime.disconnect()
  }

  resync(reason: string): Promise<boolean> {
    this.acceptingEnvelopes = false
    if (this.resyncPromise) return this.resyncPromise
    const synchronizationCycle = ++this.synchronizationCycle

    const operation = this.performResync(reason, synchronizationCycle).then((synchronized) => {
      if (synchronized && this.connected && !this.stopping) {
        this.activateStream(synchronizationCycle)
      }
      return synchronized
    })
    return this.trackSynchronization(operation)
  }

  private handlers(connectionGeneration: number): RealtimeHandlers {
    return {
      onEnvelope: (envelope) => {
        if (this.isCurrentConnection(connectionGeneration)) this.handleEnvelope(envelope)
      },
      onProtocolError: (error) => {
        if (this.isCurrentConnection(connectionGeneration)) this.invalidateStream(error.message)
      },
      onReconnecting: () => {
        if (this.isCurrentConnection(connectionGeneration)) this.handleReconnecting()
      },
      onReconnected: () => {
        if (this.isCurrentConnection(connectionGeneration)) this.handleReconnected()
      },
      onClosed: () => {
        if (this.isCurrentConnection(connectionGeneration)) this.handleClosed()
      },
    }
  }

  private async performResync(reason: string, synchronizationCycle: number): Promise<boolean> {
    const runtime = useRuntimeStore()
    const session = useSessionStore()
    try {
      const bootstrapReady = await this.prepareBootstrap(reason, synchronizationCycle)
      if (!bootstrapReady) {
        await this.disconnectTransport()
        return false
      }
      return (await this.refreshSnapshot(synchronizationCycle)) === 'Synchronized'
    } catch (error) {
      if (!this.isCurrentSynchronization(synchronizationCycle)) return false
      if (isUnauthorized(error) && session.status === 'Anonymous') {
        runtime.resetForAnonymous()
        return false
      }
      await this.disconnectTransport()
      runtime.markOffline(error)
      this.scheduleRecoveryStart()
      return false
    }
  }

  private async prepareBootstrap(
    reason: string,
    synchronizationCycle: number,
    preserveStale = false,
  ): Promise<boolean> {
    const runtime = useRuntimeStore()
    const session = useSessionStore()
    const wasAuthenticated = session.authenticated
    if (!preserveStale) runtime.markResyncing(reason)
    const bootstrap = await this.query.bootstrap()
    if (!this.isCurrentSynchronization(synchronizationCycle)) return false
    session.replaceUser(bootstrap.currentUser)
    if (!runtime.acceptBootstrap(bootstrap)) return false
    if (!bootstrap.currentUser) {
      runtime.resetForAnonymous()
      if (wasAuthenticated) this.onSessionInvalidated()
      return false
    }
    if (!bootstrap.serviceReady) {
      runtime.lockProjection('ServiceReady=false; waiting for Server recovery evidence')
      this.scheduleRecoveryStart()
      return false
    }
    if (bootstrap.currentUser.requiresPasswordChange) {
      runtime.markStale('当前账号必须先完成首次密码修改；Snapshot 与 SignalR 已阻断')
      return false
    }
    if (bootstrap.currentUser.sessionLocked) {
      runtime.markStale('工作站已由 Server 锁定；Snapshot 与 SignalR 已阻断')
      return false
    }
    if (!bootstrap.currentUser.permissions.includes(runtimeReadPermission)) {
      runtime.lockProjection('Current Session does not have Production.Read for Runtime Hub access')
      return false
    }
    return true
  }

  private async refreshSnapshot(synchronizationCycle: number): Promise<SnapshotSynchronizationOutcome> {
    const runtime = useRuntimeStore()
    const bootstrap = runtime.bootstrap
    if (!bootstrap) {
      runtime.markStale('Bootstrap 在 Snapshot 同步前丢失')
      return 'Failed'
    }

    const snapshot = await this.query.runtimeSnapshot()
    if (!this.isCurrentSynchronization(synchronizationCycle)) return 'Superseded'
    if (snapshot.serverEpoch !== bootstrap.serverEpoch) {
      runtime.markStale('Bootstrap 与 Snapshot ServerEpoch 不一致')
      return 'EpochMismatch'
    }
    runtime.replaceSnapshot(snapshot)
    return 'Synchronized'
  }

  private handleEnvelope(envelope: ValidatedRealtimeEnvelope): void {
    const runtime = useRuntimeStore()
    const snapshot = runtime.snapshot
    if (
      this.acceptingEnvelopes &&
      snapshot &&
      envelope.serverEpoch === snapshot.serverEpoch &&
      envelope.streamSeq <= snapshot.lastStreamSeq
    ) {
      return
    }
    if (!this.acceptingEnvelopes) {
      this.bufferEnvelope(envelope)
      return
    }

    if (!runtime.applyEnvelope(envelope)) {
      this.bufferedEnvelopes = [envelope]
      this.invalidateStream('SignalR sequence, epoch or snapshot version gap')
    }
  }

  private handleReconnecting(): void {
    this.connected = false
    this.synchronizationCycle += 1
    this.acceptingEnvelopes = false
    this.bufferedEnvelopes = []
    useRuntimeStore().markReconnecting()
  }

  private handleReconnected(): void {
    this.connected = true
    void this.resynchronizeAfterReconnect()
  }

  private async resynchronizeAfterReconnect(): Promise<void> {
    const inFlight = this.resyncPromise
    if (inFlight) {
      try {
        await inFlight
      } catch {
        // The superseded synchronization is expected to fail when its transport was interrupted.
      }
    }
    if (this.canSynchronize()) void this.resync('SignalR reconnected')
  }

  private handleClosed(): void {
    this.connected = false
    this.acceptingEnvelopes = false
    this.bufferedEnvelopes = []
    if (!this.stopping && !this.suppressClose) {
      const synchronizationCycle = ++this.synchronizationCycle
      useRuntimeStore().lockProjection('SignalR closed; verifying persisted Session authority')
      void this.reconcileUnexpectedClose(synchronizationCycle)
    }
  }

  private async reconcileUnexpectedClose(synchronizationCycle: number): Promise<void> {
    const runtime = useRuntimeStore()
    const session = useSessionStore()
    const wasAuthenticated = session.authenticated
    try {
      const bootstrap = await this.query.bootstrap()
      if (!this.isCurrentSynchronization(synchronizationCycle)) return
      session.replaceUser(bootstrap.currentUser)
      if (!runtime.acceptBootstrap(bootstrap)) return
      if (!bootstrap.currentUser) {
        runtime.resetForAnonymous()
        if (wasAuthenticated) this.onSessionInvalidated()
        return
      }
      if (
        bootstrap.currentUser.requiresPasswordChange ||
        bootstrap.currentUser.sessionLocked ||
        !bootstrap.currentUser.permissions.includes(runtimeReadPermission)
      ) {
        runtime.lockProjection('Runtime Hub authorization is no longer satisfied')
        return
      }

      runtime.markOffline(new Error('SignalR closed after the Server confirmed an active Session'))
      if (this.isCurrentSynchronization(synchronizationCycle)) this.scheduleRecoveryStart(1_000)
    } catch (error) {
      if (!this.isCurrentSynchronization(synchronizationCycle)) return
      if (isUnauthorized(error) || session.status === 'Anonymous') {
        runtime.resetForAnonymous()
        if (wasAuthenticated) this.onSessionInvalidated()
        return
      }
      runtime.markOffline(error)
      if (this.isCurrentSynchronization(synchronizationCycle)) this.scheduleRecoveryStart(1_000)
    }
  }

  private bufferEnvelope(envelope: ValidatedRealtimeEnvelope): void {
    if (this.bufferedEnvelopes.length >= maximumBufferedEnvelopes) {
      this.bufferedEnvelopes = []
      this.invalidateStream('SignalR resync buffer overflow')
      return
    }
    this.bufferedEnvelopes.push(envelope)
  }

  private activateStream(synchronizationCycle: number): void {
    if (!this.isCurrentSynchronization(synchronizationCycle)) return
    const runtime = useRuntimeStore()
    const buffered = this.bufferedEnvelopes
    this.bufferedEnvelopes = []

    for (let index = 0; index < buffered.length; index += 1) {
      const envelope = buffered[index]
      const snapshot = runtime.snapshot
      if (!envelope || !snapshot) {
        this.invalidateStream('Runtime Snapshot disappeared during resync')
        return
      }

      if (envelope.serverEpoch !== snapshot.serverEpoch) {
        this.bufferedEnvelopes = buffered.slice(index)
        this.invalidateStream('Buffered SignalR ServerEpoch differs from Snapshot')
        return
      }
      if (envelope.streamSeq <= snapshot.lastStreamSeq) continue

      if (!runtime.applyEnvelope(envelope, true)) {
        this.bufferedEnvelopes = buffered.slice(index)
        this.invalidateStream('Buffered SignalR stream is not continuous after Snapshot')
        return
      }
    }

    if (!runtime.markLive()) {
      this.invalidateStream('Runtime Projection cannot enter Live after Snapshot replay')
      return
    }
    this.acceptingEnvelopes = true
  }

  private invalidateStream(reason: string): void {
    this.streamInvalidationVersion += 1
    this.acceptingEnvelopes = false
    useRuntimeStore().markStale(reason)
    queueMicrotask(() => {
      void this.resynchronizeAfterInvalidation(reason)
    })
  }

  private async resynchronizeAfterInvalidation(reason: string): Promise<void> {
    if (!this.canSynchronize()) return
    const inFlight = this.resyncPromise
    if (inFlight) await inFlight
    if (this.canSynchronize() && useRuntimeStore().clientState === 'Stale') {
      void this.resync(reason)
    }
  }

  private trackSynchronization(operation: Promise<boolean>): Promise<boolean> {
    const tracked = operation.finally(() => {
      if (this.resyncPromise === tracked) this.resyncPromise = null
    })
    this.resyncPromise = tracked
    return tracked
  }

  private canSynchronize(): boolean {
    return !this.stopping && this.connected
  }

  private scheduleRecoveryStart(delayMs = recoveryBootstrapDelay): void {
    if (this.stopping || this.recoveryTimer !== null) return
    this.recoveryTimer = window.setTimeout(() => {
      this.recoveryTimer = null
      if (!this.stopping && !this.connected) void this.start()
    }, delayMs)
  }

  private clearRecoveryTimer(): void {
    if (this.recoveryTimer === null) return
    window.clearTimeout(this.recoveryTimer)
    this.recoveryTimer = null
  }

  private stopWasRequested(): boolean {
    return this.stopping
  }

  private isCurrentConnection(connectionGeneration: number): boolean {
    return !this.stopping && connectionGeneration === this.connectionGeneration
  }

  private isCurrentSynchronization(synchronizationCycle: number): boolean {
    return !this.stopping && synchronizationCycle === this.synchronizationCycle
  }

  private async disconnectTransport(): Promise<void> {
    this.connected = false
    this.acceptingEnvelopes = false
    this.bufferedEnvelopes = []
    this.suppressClose = true
    try {
      await this.realtime.disconnect()
    } finally {
      this.suppressClose = false
    }
  }
}

function isUnauthorized(error: unknown): boolean {
  return error instanceof ApplicationError && error.problem.status === 401
}

function wait(delayMs: number): Promise<void> {
  return new Promise((resolve) => window.setTimeout(resolve, Math.max(0, delayMs)))
}
