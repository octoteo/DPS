import type { CommandState } from './runtime'

export interface CommandRequest<T> {
  commandId: string
  expectedVersion?: number
  reason?: string
  clientTimestamp: string
  payload: T
}

export interface CommandReceipt {
  commandId: string
  correlationId: string
  currentState: CommandState
  acceptedAt: string
  version: number
  duplicate: boolean
}

export interface CommandStatus {
  commandId: string
  commandType: string
  state: CommandState
  version: number
  createdAt: string
  updatedAt: string
  correlationId: string
  failureCode: string | null
  failureDetail: string | null
}
