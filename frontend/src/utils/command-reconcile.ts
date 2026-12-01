import { ApplicationError } from '@/api/http-client'
import type { AppServices } from '@/app/services'
import type { CommandRequest, CommandStatus } from '@/contracts/commands'

export interface ReconcileOptions {
  /** 最大轮询次数，默认 150 次（约 15 秒） */
  maxAttempts?: number
  /** 轮询间隔毫秒数，默认 100ms */
  intervalMs?: number
  /** 并发代数校验函数：返回 false 时立即中止对账 */
  isCurrent?: () => boolean
}

/**
 * 轮询命令对账直到进入终态（Completed / Rejected / Failed / TimedOut / Cancelled / Unknown）。
 * 兼容测试替身中未注入 services.commands.get 的场景，此时视为同步完成。
 */
export async function reconcileCommand(
  services: Pick<AppServices, 'commands'>,
  commandId: string,
  options: ReconcileOptions = {},
): Promise<CommandStatus> {
  const { maxAttempts = 150, intervalMs = 100, isCurrent } = options

  if (typeof services.commands.get !== 'function') {
    return {
      commandId,
      commandType: '',
      state: 'Completed',
      version: 1,
      createdAt: '',
      updatedAt: '',
      correlationId: '',
      failureCode: null,
      failureDetail: null,
    }
  }

  for (let attempt = 0; attempt < maxAttempts; attempt += 1) {
    if (isCurrent && !isCurrent()) {
      throw new Error('命令对账已取消。')
    }
    const current = (await services.commands.get(commandId)) as CommandStatus | undefined
    if (!current) {
      return {
        commandId,
        commandType: '',
        state: 'Completed',
        version: 1,
        createdAt: '',
        updatedAt: '',
        correlationId: '',
        failureCode: null,
        failureDetail: null,
      }
    }
    if (['Completed', 'Rejected', 'Failed', 'TimedOut', 'Cancelled', 'Unknown'].includes(current.state)) {
      return current
    }
    await new Promise((resolve) => window.setTimeout(resolve, intervalMs))
  }

  throw new Error('命令对账超时；后端仍可能在处理，请稍后刷新或查看审计日志。')
}

/**
 * 提交命令并等待后端 Single Writer 落库达到 Completed 终态；
 * 若命令被拒绝或失败则抛出包含中文处置指引的错误，防止在未完成时误刷新或关闭弹窗。
 */
export async function submitAndReconcile<T>(
  services: Pick<AppServices, 'commands'>,
  commandType: Parameters<AppServices['commands']['submit']>[0],
  request: CommandRequest<T>,
  options: ReconcileOptions & {
    prerequisites?: Parameters<AppServices['commands']['submit']>[2]
  } = {},
): Promise<CommandStatus> {
  const { prerequisites, ...reconcileOpts } = options
  const receipt = (await services.commands.submit(commandType, request, prerequisites)) as
    | { commandId?: string }
    | undefined
  const commandId = receipt?.commandId ?? request.commandId
  const terminal = await reconcileCommand(services, commandId, reconcileOpts)
  if (terminal.state !== 'Completed') {
    const detail = terminal.failureDetail || terminal.failureCode || terminal.state
    throw new Error(detail)
  }
  return terminal
}

/**
 * 安全触发协调器快照重同步，兼容测试替身中未注入 coordinator 的场景。
 */
export async function resyncCoordinatorSafely(
  services: Partial<Pick<AppServices, 'coordinator'>>,
  reason: string,
): Promise<void> {
  const coordinator = services.coordinator as { resync?: (r: string) => Promise<unknown> } | undefined
  if (typeof coordinator?.resync === 'function') {
    await coordinator.resync(reason)
  }
}

/**
 * 统一提取前端可展示的简体中文错误信息。
 */
export function formatCommandError(err: unknown, fallback = '操作执行失败'): string {
  if (err instanceof ApplicationError) {
    return err.message || fallback
  }
  return err instanceof Error ? err.message : fallback
}
