import type { ProblemDetails } from '@/contracts/common'
import { ApplicationError } from '@/api/http-client'

export type SupportedLocale = 'zh-CN' | 'en-US'

/**
 * 将任意语言字符串安全规范化为支持的语言
 */
export function toSupportedLocale(locale: string | null | undefined): SupportedLocale {
  return locale === 'en-US' ? 'en-US' : 'zh-CN'
}

/**
 * 尺寸策略本地化与规范化映射
 * 严格依据 PRD 与物理拓扑，NormalizedHorizontalSides 仅代表尺寸判定取长宽 max/min 比对，不代表物理旋转。
 */
export function formatDimensionPolicy(
  policy: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!policy) return locale === 'zh-CN' ? '未配置 (Unconfigured)' : 'Unconfigured'
  if (locale === 'en-US') {
    switch (policy) {
      case 'NormalizedHorizontalSides':
        return 'Normalized Horizontal Sides'
      case 'AxisLocked':
        return 'Axis-Locked'
      default:
        return policy
    }
  }
  switch (policy) {
    case 'NormalizedHorizontalSides':
      return '水平边长短归一 (NormalizedHorizontalSides)'
    case 'AxisLocked':
      return '长宽轴向固定 (AxisLocked)'
    default:
      return policy
  }
}

/**
 * 设备能力作用域本地化映射
 */
export function formatCapabilityScope(
  scope: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!scope) return locale === 'zh-CN' ? '未配置 (Unconfigured)' : 'Unconfigured'
  if (locale === 'en-US') {
    switch (scope) {
      case 'Mechanical':
        return 'Mechanical Limit'
      case 'Operational':
        return 'Operational Envelope'
      default:
        return scope
    }
  }
  switch (scope) {
    case 'Mechanical':
      return '机械极限 (Mechanical)'
    case 'Operational':
      return '运行工艺包络 (Operational)'
    default:
      return scope
  }
}

/**
 * 能力画像生命周期状态
 */
export function formatCapabilityLifecycle(
  lifecycle: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!lifecycle) return locale === 'zh-CN' ? '未知 (Unknown)' : 'Unknown'
  if (locale === 'en-US') {
    switch (lifecycle) {
      case 'Draft':
        return 'Draft'
      case 'Active':
        return 'Active'
      case 'Superseded':
        return 'Superseded'
      default:
        return lifecycle
    }
  }
  switch (lifecycle) {
    case 'Draft':
      return '草稿 (Draft)'
    case 'Active':
      return '已生效 (Active)'
    case 'Superseded':
      return '已废弃 (Superseded)'
    default:
      return lifecycle
  }
}

/**
 * 命令生命周期状态本地化
 * 遵循主 PRD 第 40 行，Unknown 代表已派发但远端结果未明，必须提示需人工对账 (Reconcile)。
 */
export function formatCommandState(
  state: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!state) return locale === 'zh-CN' ? '结果未知 (Unknown)' : 'Outcome Unknown'
  if (locale === 'en-US') {
    switch (state) {
      case 'Completed':
        return 'Completed'
      case 'Executing':
        return 'Executing'
      case 'Accepted':
        return 'Accepted'
      case 'Validating':
        return 'Validating'
      case 'Failed':
        return 'Failed'
      case 'Rejected':
        return 'Rejected'
      case 'TimedOut':
        return 'Timed Out'
      case 'Cancelled':
        return 'Cancelled'
      case 'Unknown':
        return 'Outcome Unknown'
      default:
        return state
    }
  }
  switch (state) {
    case 'Completed':
      return '已完成 (Completed)'
    case 'Executing':
      return '执行中 (Executing)'
    case 'Accepted':
      return '已受理 (Accepted)'
    case 'Validating':
      return '验证中 (Validating)'
    case 'Failed':
      return '失败 (Failed)'
    case 'Rejected':
      return '已拒绝 (Rejected)'
    case 'TimedOut':
      return '超时 (TimedOut)'
    case 'Cancelled':
      return '已取消 (Cancelled)'
    case 'Unknown':
      return '结果未知 (Unknown)'
    default:
      return state
  }
}

/**
 * 客户端运行时连接状态 (SignalR)
 */
export function formatClientRuntimeState(
  state: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!state) return locale === 'zh-CN' ? '离线 (Disconnected)' : 'Disconnected'
  if (locale === 'en-US') {
    switch (state) {
      case 'Live':
        return 'Live'
      case 'Resyncing':
        return 'Resyncing'
      case 'Reconnecting':
        return 'Reconnecting'
      case 'Bootstrapping':
        return 'Bootstrapping'
      case 'Degraded':
        return 'Degraded'
      case 'VersionMismatch':
        return 'Version Mismatch'
      case 'Disconnected':
        return 'Disconnected'
      default:
        return state
    }
  }
  switch (state) {
    case 'Live':
      return '实时在线 (Live)'
    case 'Resyncing':
      return '数据重同步中 (Resyncing)'
    case 'Reconnecting':
      return '连接重试中 (Reconnecting)'
    case 'Bootstrapping':
      return '系统引导中 (Bootstrapping)'
    case 'Degraded':
      return '降级运行 (Degraded)'
    case 'VersionMismatch':
      return '版本不兼容 (VersionMismatch)'
    case 'Disconnected':
      return '连接断开 (Disconnected)'
    default:
      return state
  }
}

/**
 * 设备品质与新鲜度状态
 */
export function formatDeviceQuality(
  quality: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!quality) return locale === 'zh-CN' ? '未知 (Unknown)' : 'Unknown'
  if (locale === 'en-US') return quality
  switch (quality) {
    case 'Good':
      return '良好 (Good)'
    case 'Uncertain':
      return '可疑 (Uncertain)'
    case 'Bad':
      return '故障 (Bad)'
    case 'Unknown':
      return '未知 (Unknown)'
    default:
      return quality
  }
}

export function formatDeviceFreshness(
  freshness: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!freshness) return locale === 'zh-CN' ? '未知 (Unknown)' : 'Unknown'
  if (locale === 'en-US') return freshness
  switch (freshness) {
    case 'Fresh':
      return '即时 (Fresh)'
    case 'Aging':
      return '延迟 (Aging)'
    case 'Stale':
      return '陈旧 (Stale)'
    case 'Unknown':
      return '未知 (Unknown)'
    default:
      return freshness
  }
}

/**
 * 已知 ProblemCode 解释字典
 */
const PROBLEM_DESCRIPTIONS: Record<string, { 'zh-CN': string; 'en-US': string }> = {
  RecentReauthenticationRequired: {
    'zh-CN': '需要重新验证管理员密码以完成提权',
    'en-US': 'Re-authentication required with current administrator password',
  },
  InvalidCredentials: {
    'zh-CN': '账号或密码错误',
    'en-US': 'Invalid account or password',
  },
  RoleNotFound: {
    'zh-CN': '指定的系统角色不存在',
    'en-US': 'Specified role was not found',
  },
  PasswordPolicyRejected: {
    'zh-CN': '密码不满足工业安全强度策略（需至少12位且含大小写字母、数字及符号）',
    'en-US': 'Password rejected by security policy (min 12 chars, upper, lower, digit, symbol)',
  },
  PackagingDimensionsOutsideOperationalCapability: {
    'zh-CN': '包装箱尺寸超出当前生效的运行工艺包络 (Operational Envelope)',
    'en-US': 'Packaging dimensions outside active operational capability envelope',
  },
  ActiveMechanicalCapabilityRequired: {
    'zh-CN': '必须先激活机械极限 (Mechanical Limit) 能力画像',
    'en-US': 'Active mechanical limit profile is required first',
  },
  ActiveOperationalCapabilityRequired: {
    'zh-CN': '必须先激活运行工艺包络 (Operational Envelope) 能力画像',
    'en-US': 'Active operational envelope profile is required first',
  },
  DuplicatePackagingMaterialCode: {
    'zh-CN': '物料编码已存在，禁止重复创建',
    'en-US': 'Packaging material code already exists',
  },
  ConcurrentUpdateConflict: {
    'zh-CN': '检测到并发修改冲突，请刷新后重试',
    'en-US': 'Concurrent update conflict detected, please refresh and retry',
  },
  ConcurrencyConflict: {
    'zh-CN': '版本并发冲突，底层数据已被其他客户端修改',
    'en-US': 'Concurrency conflict, underlying data was modified by another client',
  },
  PermissionDenied: {
    'zh-CN': '权限不足，当前操作已被 Server 门禁策略拒绝',
    'en-US': 'Permission denied by server gate policy',
  },
  Unauthorized: {
    'zh-CN': '会话已过期或未认证，请重新登录',
    'en-US': 'Session expired or unauthenticated, please login again',
  },
  Forbidden: {
    'zh-CN': '操作受限，无权执行该高风险指令',
    'en-US': 'Forbidden, unauthorized to execute this high-risk command',
  },
  BadRequest: {
    'zh-CN': '请求参数校验失败',
    'en-US': 'Bad request, validation failed',
  },
  SystemConfigProtected: {
    'zh-CN': '该系统参数受内置保护，禁止删除',
    'en-US': 'System configuration is protected and cannot be deleted',
  },
  CannotDisableSelf: {
    'zh-CN': '当前管理员不能禁用自身账号',
    'en-US': 'Administrator cannot disable self account',
  },
  UserDisabled: {
    'zh-CN': '该用户账号已被禁用',
    'en-US': 'User account has been disabled',
  },
  TimedOut: {
    'zh-CN': '操作超时未完成',
    'en-US': 'Operation timed out',
  },
  Cancelled: {
    'zh-CN': '操作已取消',
    'en-US': 'Operation cancelled',
  },
}

/**
 * 强类型业务错误格式化管道
 * 保证事实保真性：[本地化简述]：服务器原始详情 (ProblemCode)，绝不吞掉后端代码与诊断细节。
 */
export function formatProblemCode(
  problem: Partial<ProblemDetails> | { code?: string; title?: string; detail?: string } | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!problem) return locale === 'zh-CN' ? '未知系统错误' : 'Unknown system error'

  const code = problem.code || 'UnknownError'
  const detail = problem.detail || problem.title || ''
  const mapping = PROBLEM_DESCRIPTIONS[code]

  const summary = mapping ? mapping[locale] : locale === 'zh-CN' ? '操作未成功' : 'Operation Failed'
  const colon = locale === 'zh-CN' ? '：' : ': '

  if (detail) {
    return `[${summary}]${colon}${detail} (${code})`
  }
  return `[${summary}] (${code})`
}

/**
 * 格式化命令受理后的终态失败结果（如 Failed、Rejected、TimedOut、Cancelled、Unknown）
 * 严格遵循架构不变量第 2 条与 PRD 事实保真性：
 * 1. 终态信息 (${commandType} ${stateText}) 必须绝对保留，不得被 ProblemDetails 吞噬；
 * 2. state 为 Unknown 时，必须包含人工对账警示，严禁误报为 Operation Failed / 操作未成功；
 * 3. failureCode 与 failureDetail 保真呈现，绝不吞掉后端诊断细节。
 */
export function formatCommandFailure(
  command:
    | { commandType?: string; state: string; failureCode?: string | null; failureDetail?: string | null }
    | null
    | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!command || command.state === 'Completed') return ''

  const stateText = formatCommandState(command.state, locale)
  const detail = command.failureDetail?.trim()
  const code = command.failureCode?.trim()
  const commandType = command.commandType || (locale === 'zh-CN' ? '命令' : 'Command')
  const prefix = `${commandType} ${stateText}`
  const colon = locale === 'zh-CN' ? '：' : ': '

  // 针对已派发但结果未明 (Unknown) 的终态，必须明确警示人工对账，绝不可作为常规 Failed 误导操作员
  if (command.state === 'Unknown') {
    const warning =
      locale === 'zh-CN'
        ? '当前结果未知 (Unknown)，请勿重复提交，请核对审计日志或联系运维人工对账。'
        : 'Outcome is Unknown. Do not resubmit; verify audit log or reconcile manually.'

    let diagnostic = ''
    if (code) {
      const mapping = PROBLEM_DESCRIPTIONS[code]
      if (mapping) {
        diagnostic = detail
          ? `[${mapping[locale]}]${colon}${detail} (${code})`
          : `[${mapping[locale]}] (${code})`
      } else {
        diagnostic = detail ? `${detail} (${code})` : `(${code})`
      }
    } else if (detail) {
      diagnostic = detail
    }

    return diagnostic ? `${prefix} · ${warning} · ${diagnostic}` : `${prefix} · ${warning}`
  }

  // 针对确定性终态失败（如 Failed、Rejected、TimedOut、Cancelled）
  if (code) {
    const mapping = PROBLEM_DESCRIPTIONS[code]
    const summary = mapping ? mapping[locale] : locale === 'zh-CN' ? '操作未成功' : 'Operation Failed'
    const problemText = detail ? `[${summary}]${colon}${detail} (${code})` : `[${summary}] (${code})`
    return `${prefix} · ${problemText}`
  }

  if (detail) {
    return `${prefix}${colon}${detail}`
  }
  return prefix
}

/**
 * 运行模式本地化 (Automatic / Manual / SemiAuto / Maintenance / Unknown)
 */
export function formatOperatingMode(
  mode: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!mode) return locale === 'zh-CN' ? '未知 (Unknown)' : 'Unknown'
  if (locale === 'en-US') return mode
  switch (mode) {
    case 'Automatic':
      return '自动 (Automatic)'
    case 'Manual':
      return '手动 (Manual)'
    case 'SemiAuto':
      return '半自动 (SemiAuto)'
    case 'Maintenance':
      return '维护 (Maintenance)'
    case 'Unknown':
      return '未知 (Unknown)'
    default:
      return mode
  }
}

/**
 * 运行时状态本地化 (Initializing / Ready / Running / Paused / Recovery / Faulted / Maintenance / Stopping / Unknown)
 */
export function formatOperatingState(
  state: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!state) return locale === 'zh-CN' ? '未知 (Unknown)' : 'Unknown'
  if (locale === 'en-US') return state
  switch (state) {
    case 'Initializing':
      return '初始化中 (Initializing)'
    case 'Ready':
      return '就绪 (Ready)'
    case 'Running':
      return '运行中 (Running)'
    case 'Paused':
      return '暂停 (Paused)'
    case 'Recovery':
      return '恢复中 (Recovery)'
    case 'Faulted':
      return '故障 (Faulted)'
    case 'Maintenance':
      return '维护中 (Maintenance)'
    case 'Stopping':
      return '停止中 (Stopping)'
    case 'Unknown':
      return '未知 (Unknown)'
    default:
      return state
  }
}

/**
 * 状态指示轨紧凑运行模式（专为 80~100px 窄单元格设计，不带长括号后缀）
 */
export function formatRailOperatingMode(
  mode: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!mode) return locale === 'zh-CN' ? '未知' : 'Unknown'
  if (locale === 'en-US') return mode
  switch (mode) {
    case 'Automatic':
      return '自动'
    case 'Manual':
      return '手动'
    case 'SemiAuto':
      return '半自动'
    case 'Maintenance':
      return '维护'
    case 'Unknown':
      return '未知'
    default:
      return mode
  }
}

/**
 * 状态指示轨紧凑运行时状态（专为 80~100px 窄单元格设计，不带长括号后缀）
 */
export function formatRailOperatingState(
  state: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!state) return locale === 'zh-CN' ? '未知' : 'Unknown'
  if (locale === 'en-US') return state
  switch (state) {
    case 'Initializing':
      return '初始化中'
    case 'Ready':
      return '就绪'
    case 'Running':
      return '运行中'
    case 'Paused':
      return '暂停'
    case 'Recovery':
      return '恢复中'
    case 'Faulted':
      return '故障'
    case 'Maintenance':
      return '维护中'
    case 'Stopping':
      return '停止中'
    case 'Unknown':
      return '未知'
    default:
      return state
  }
}

/**
 * 状态指示轨紧凑客户端连接状态（专为 80~100px 窄单元格设计，不带长括号后缀）
 * 对齐契约 ClientRuntimeState: Bootstrapping | Live | Stale | Reconnecting | Resyncing | Offline | VersionMismatch
 */
export function formatRailClientState(
  state: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  if (!state) return locale === 'zh-CN' ? '离线' : 'Offline'
  if (locale === 'en-US') {
    return state === 'VersionMismatch' ? 'Version Mismatch' : state
  }
  switch (state) {
    case 'Live':
      return '在线'
    case 'Resyncing':
      return '重同步'
    case 'Reconnecting':
      return '重连中'
    case 'Bootstrapping':
      return '引导中'
    case 'Stale':
      return '数据滞后'
    case 'Offline':
      return '离线'
    case 'VersionMismatch':
      return '版本不兼容'
    // 兼容历史或异常降级分支
    case 'Degraded':
      return '降级'
    case 'Disconnected':
      return '离线'
    default:
      return state
  }
}

export type UnknownOutcomeReason = 'receipt-unconfirmed' | 'reconcile-timeout'

/**
 * 格式化命令已尝试发送但回执丢失，或已受理但查询超时/网络中断导致的 Unknown 结果提示
 * 遵循主 PRD 第 40 行与 SAD 架构不变量：明确保留 Command ID，严禁归为 Failed，警告不可重复提交并指引人工对账。
 */
export function formatCommandUnknownOutcome(
  commandType: string,
  commandId: string,
  locale: SupportedLocale = 'zh-CN',
  reason: UnknownOutcomeReason = 'reconcile-timeout',
): string {
  if (locale === 'en-US') {
    if (reason === 'receipt-unconfirmed') {
      return `${commandType} submission attempted (ID: ${commandId}), but receipt confirmation was lost or timed out. Outcome is Unknown. Do not resubmit; verify audit log or reconcile manually.`
    }
    return `${commandType} accepted (ID: ${commandId}), but reconciliation query timed out or failed. Outcome is Unknown. Do not resubmit; verify audit log or reconcile manually.`
  }
  if (reason === 'receipt-unconfirmed') {
    return `${commandType} 已尝试提交（ID: ${commandId}），但提交回执未确认（网络中断或服务无响应）。当前结果未知 (Unknown)，请勿重复提交，请核对审计日志或联系运维人工对账。`
  }
  return `${commandType} 已受理（ID: ${commandId}），但状态对账超时/网络查询中断。当前结果未知 (Unknown)，请勿重复提交，请核对审计日志或联系运维人工对账。`
}

/**
 * 结构化命令执行异常与结果保真对象
 * 用于在 Vue 组件中保存原始事实，避免过早格式化为静态字符串而丢失语言响应式
 */
export type CommandErrorInfo =
  | {
      kind: 'terminal'
      command: {
        commandType?: string
        state: string
        failureCode?: string | null
        failureDetail?: string | null
      }
    }
  | { kind: 'exception'; commandType: string; cause: unknown }
  | { kind: 'unknownOutcome'; commandType: string; commandId: string; reason: UnknownOutcomeReason }

/**
 * 结构化查询异常与提示对象
 */
export type QueryErrorInfo =
  { key: string; params?: Record<string, unknown> } | { cause: unknown; fallbackKey?: string }

/**
 * 格式化结构化命令错误信息（配合 computed 达成语言切换自适应）
 */
export function formatCommandErrorInfo(
  info: CommandErrorInfo | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string | null {
  if (!info) return null
  switch (info.kind) {
    case 'terminal':
      return formatCommandFailure(info.command, locale)
    case 'exception': {
      const { commandType, cause } = info
      if (cause instanceof ApplicationError) {
        return formatProblemCode(cause.problem, locale)
      }
      return `${commandType} ${formatCommandState('Failed', locale)}: ${cause instanceof Error ? cause.message : String(cause)}`
    }
    case 'unknownOutcome':
      return formatCommandUnknownOutcome(info.commandType, info.commandId, locale, info.reason)
  }
}

/**
 * 格式化结构化查询错误信息（配合 computed 达成语言切换自适应）
 */
export function formatQueryErrorInfo(
  info: QueryErrorInfo | null | undefined,
  locale: SupportedLocale = 'zh-CN',
  t: (key: string, values?: Record<string, unknown>) => string = (k) => k,
): string | null {
  if (!info) return null
  if ('key' in info) {
    return t(info.key, info.params)
  }
  const { cause, fallbackKey } = info
  if (cause instanceof ApplicationError) {
    return formatProblemCode(cause.problem, locale)
  }
  const prefix = t(fallbackKey || 'system.queryFailed')
  return `${prefix}: ${cause instanceof Error ? cause.message : String(cause)}`
}
