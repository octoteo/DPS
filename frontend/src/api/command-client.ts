import type { CommandReceipt, CommandRequest, CommandStatus } from '@/contracts/commands'
import { CommandReceiptSchema, CommandStatusSchema } from '@/contracts/schemas'
import { ApplicationError } from './http-client'
import type { HttpPort } from './http-client'
import {
  COMMAND_POLICIES,
  evaluateCommandGate,
  type CommandType,
  type RuntimeCommandGateContext,
} from '@/security/command-gates'

export interface CommandSubmissionEvidence {
  goodFreshDeviceEvidence?: boolean
  targetStateEvidence?: boolean
}

export type CommandGateContextProvider = () => RuntimeCommandGateContext

export interface CommandPort {
  submit<T>(
    commandType: CommandType,
    request: CommandRequest<T>,
    evidence?: CommandSubmissionEvidence,
  ): Promise<CommandReceipt>
  get(commandId: string): Promise<CommandStatus>
}

export class CommandClient implements CommandPort {
  private readonly submissions = new Map<
    string,
    { fingerprint: string; operation: Promise<CommandReceipt> }
  >()

  constructor(
    private readonly http: HttpPort,
    private readonly gateContext: CommandGateContextProvider = unavailableGateContext,
  ) {}

  submit<T>(
    commandType: CommandType,
    request: CommandRequest<T>,
    evidence: CommandSubmissionEvidence = {},
  ): Promise<CommandReceipt> {
    const policy = COMMAND_POLICIES[commandType]
    if (policy.implementation !== 'Active') {
      return Promise.reject(
        new ApplicationError({
          type: 'about:blank',
          title: 'Command Contract 尚未实现',
          status: 409,
          code: 'CommandNotImplemented',
          detail: `${commandType} 的生产 Command/Executor 尚未实现。`,
          correlationId: 'client',
          disabledReason: `${commandType} 当前保持 fail-closed。`,
          recoveryHint: '等待对应业务垂片完成 Contract、Server Gate、Executor 与验收测试。',
        }),
      )
    }
    const gate = evaluateCommandGate(
      policy,
      {
        ...this.gateContext(),
        reason: request.reason ?? null,
        expectedVersion: request.expectedVersion ?? null,
        goodFreshDeviceEvidence: evidence.goodFreshDeviceEvidence ?? false,
        targetStateEvidence: evidence.targetStateEvidence ?? false,
      },
      'Submit',
    )
    if (!gate.allowed) {
      return Promise.reject(
        new ApplicationError({
          type: 'about:blank',
          title: 'Command 被 HMI 安全门禁阻断',
          status: 409,
          code: gate.code ?? 'CommandGateRejected',
          detail: gate.disabledReason ?? 'Command gate rejected the request.',
          correlationId: 'client',
          ...(gate.disabledReason ? { disabledReason: gate.disabledReason } : {}),
          ...(gate.recoveryHint ? { recoveryHint: gate.recoveryHint } : {}),
        }),
      )
    }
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

function unavailableGateContext(): RuntimeCommandGateContext {
  return {
    permissions: [],
    clientState: 'Offline',
    recentReauthenticationSatisfied: false,
    serviceReady: false,
    operationalReady: false,
    operationalDisabledReasons: ['CommandGateContextUnavailable'],
    operatingMode: 'Unknown',
    runtimeState: 'Unknown',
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
