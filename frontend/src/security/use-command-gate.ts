import { computed, type ComputedRef } from 'vue'
import {
  COMMAND_POLICIES,
  evaluateCommandGate,
  type CommandGateDecision,
  type CommandType,
} from './command-gates'
import { currentCommandGateContext } from './current-command-gate'

export function useCommandGate(
  commandType: CommandType,
  evidence: {
    goodFreshDeviceEvidence?: boolean
    targetStateEvidence?: boolean
    reason?: string | null | (() => string | null)
    expectedVersion?: number | null | (() => number | null)
  } = {},
): ComputedRef<CommandGateDecision> {
  return computed(() => {
    const rawReason = typeof evidence.reason === 'function' ? evidence.reason() : evidence.reason
    const rawExpectedVersion =
      typeof evidence.expectedVersion === 'function'
        ? evidence.expectedVersion()
        : evidence.expectedVersion
    const baseContext = currentCommandGateContext()
    return evaluateCommandGate(COMMAND_POLICIES[commandType], {
      ...baseContext,
      reason: rawReason ?? null,
      expectedVersion: rawExpectedVersion ?? null,
      goodFreshDeviceEvidence: evidence.goodFreshDeviceEvidence ?? false,
      targetStateEvidence: evidence.targetStateEvidence ?? false,
    })
  })
}
