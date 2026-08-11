import type { CommandReceipt, CommandRequest, CommandStatus } from '@/contracts/commands'
import { CommandReceiptSchema, CommandStatusSchema } from '@/contracts/schemas'
import type { HttpPort } from './http-client'

export interface CommandPort {
  submit<T>(commandType: string, request: CommandRequest<T>): Promise<CommandReceipt>
  get(commandId: string): Promise<CommandStatus>
}

export class CommandClient implements CommandPort {
  private readonly submissions = new Map<
    string,
    { fingerprint: string; operation: Promise<CommandReceipt> }
  >()

  constructor(private readonly http: HttpPort) {}

  submit<T>(commandType: string, request: CommandRequest<T>): Promise<CommandReceipt> {
    const fingerprint = stableSerialize({ commandType, request })
    const existing = this.submissions.get(request.commandId)
    if (existing) {
      if (existing.fingerprint !== fingerprint) {
        return Promise.reject(
          new Error(`CommandId ${request.commandId} cannot be reused for a different intent.`),
        )
      }
      return existing.operation
    }

    const operation = this.http.request(
      `/api/v1/commands/${encodeURIComponent(commandType)}`,
      CommandReceiptSchema,
      {
        method: 'POST',
        body: JSON.stringify(request),
      },
    )
    this.submissions.set(request.commandId, { fingerprint, operation })
    void operation.catch(() => {
      const current = this.submissions.get(request.commandId)
      if (current?.operation === operation) this.submissions.delete(request.commandId)
    })
    return operation
  }

  get(commandId: string): Promise<CommandStatus> {
    return this.http.request(`/api/v1/commands/${encodeURIComponent(commandId)}`, CommandStatusSchema)
  }
}

function stableSerialize(value: unknown): string {
  return JSON.stringify(canonicalize(value))
}

function canonicalize(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(canonicalize)
  if (typeof value !== 'object' || value === null) return value
  return Object.fromEntries(
    Object.entries(value)
      .sort(([left], [right]) => left.localeCompare(right))
      .map(([key, entry]) => [key, canonicalize(entry)]),
  )
}
