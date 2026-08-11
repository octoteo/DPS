import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr'
import { RealtimeEnvelopeSchema } from '@/contracts/schemas'
import type { RealtimeHandlers, RealtimePort } from './realtime-port'

export class SignalRClient implements RealtimePort {
  private connection: HubConnection | null = null

  async connect(handlers: RealtimeHandlers): Promise<void> {
    if (this.connection?.state === HubConnectionState.Connected) return
    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/runtime', { withCredentials: true })
      .withAutomaticReconnect([0, 1_000, 3_000, 8_000, 15_000])
      .configureLogging(import.meta.env.DEV ? LogLevel.Warning : LogLevel.Error)
      .build()

    connection.on('RuntimeEvent', (payload: unknown) => {
      const parsed = RealtimeEnvelopeSchema.safeParse(payload)
      if (parsed.success) handlers.onEnvelope(parsed.data)
      else handlers.onProtocolError(new Error('SignalR event violates the declared Draft Contract.'))
    })
    connection.onreconnecting(() => {
      handlers.onReconnecting()
    })
    connection.onreconnected(() => {
      handlers.onReconnected()
    })
    connection.onclose(() => {
      handlers.onClosed()
    })
    this.connection = connection
    await connection.start()
  }

  async disconnect(): Promise<void> {
    const current = this.connection
    this.connection = null
    if (current) await current.stop()
  }
}
