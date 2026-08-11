import type { ValidatedRealtimeEnvelope } from '@/contracts/schemas'

export interface RealtimeHandlers {
  onEnvelope: (envelope: ValidatedRealtimeEnvelope) => void
  onProtocolError: (error: Error) => void
  onReconnecting: () => void
  onReconnected: () => void
  onClosed: () => void
}

export interface RealtimePort {
  connect(handlers: RealtimeHandlers): Promise<void>
  disconnect(): Promise<void>
}
