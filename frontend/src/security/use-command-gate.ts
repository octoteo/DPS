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
  evidence: { goodFreshDeviceEvidence?: boolean; targetStateEvidence?: boolean } = {},
): ComputedRef<CommandGateDecision> {
  return computed(() => {
    return evaluateCommandGate(COMMAND_POLICIES[commandType], {
      ...currentCommandGateContext(),
      goodFreshDeviceEvidence: evidence.goodFreshDeviceEvidence ?? false,
      targetStateEvidence: evidence.targetStateEvidence ?? false,
    })
  })
}
