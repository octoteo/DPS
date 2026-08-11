import { computed, type ComputedRef } from 'vue'
import {
  COMMAND_POLICIES,
  evaluateCommandGate,
  type CommandGateDecision,
  type CommandType,
} from './command-gates'
import { currentCommandGateContext } from './current-command-gate'

export function useCommandGate(commandType: CommandType): ComputedRef<CommandGateDecision> {
  return computed(() => {
    return evaluateCommandGate(COMMAND_POLICIES[commandType], {
      ...currentCommandGateContext(),
      goodFreshDeviceEvidence: false,
      targetStateEvidence: false,
    })
  })
}
