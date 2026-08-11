import type { CommandState } from './runtime'

export interface CommandAuditItem {
  commandId: string
  commandType: string
  state: CommandState
  actorUserId: string
  reason: string | null
  expectedVersion: number | null
  version: number
  createdAt: string
  updatedAt: string
  correlationId: string
  failureCode: string | null
}
