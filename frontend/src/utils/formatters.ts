import type { ProblemDetails } from '@/contracts/common'
import { ApplicationError } from '@/api/http-client'
import { toSupportedLocale, type SupportedLocale } from '@/i18n/locale'
import type { MessageKey } from '@/i18n/messages'

export { toSupportedLocale, type SupportedLocale }

function localizedText(locale: SupportedLocale, text: Record<SupportedLocale, string>): string {
  return text[locale]
}

function formatLabel(
  value: string | null | undefined,
  locale: SupportedLocale,
  labels: Record<SupportedLocale, Record<string, string>>,
): string {
  const key = value || ''
  const translations = labels[locale]
  return Object.hasOwn(translations, key) ? (translations[key] ?? key) : key
}

/**
 * 尺寸策略本地化与规范化映射
 * 严格依据 PRD 与物理拓扑，NormalizedHorizontalSides 仅代表尺寸判定取长宽 max/min 比对，不代表物理旋转。
 */
const DIMENSION_POLICY_LABELS = {
  'zh-CN': {
    '': '未配置 (Unconfigured)',
    NormalizedHorizontalSides: '水平边长短归一 (NormalizedHorizontalSides)',
    AxisLocked: '长宽轴向固定 (AxisLocked)',
  },
  'en-US': {
    '': 'Unconfigured',
    NormalizedHorizontalSides: 'Normalized Horizontal Sides',
    AxisLocked: 'Axis-Locked',
  },
} satisfies Record<SupportedLocale, Record<'' | 'NormalizedHorizontalSides' | 'AxisLocked', string>>

export function formatDimensionPolicy(
  policy: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  return formatLabel(policy, locale, DIMENSION_POLICY_LABELS)
}

/**
 * 设备能力作用域本地化映射
 */
const CAPABILITY_SCOPE_LABELS = {
  'zh-CN': {
    '': '未配置 (Unconfigured)',
    Mechanical: '机械极限 (Mechanical)',
    Operational: '运行工艺包络 (Operational)',
  },
  'en-US': {
    '': 'Unconfigured',
    Mechanical: 'Mechanical Limit',
    Operational: 'Operational Envelope',
  },
} satisfies Record<SupportedLocale, Record<'' | 'Mechanical' | 'Operational', string>>

export function formatCapabilityScope(
  scope: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  return formatLabel(scope, locale, CAPABILITY_SCOPE_LABELS)
}

/**
 * 能力画像生命周期状态
 */
const CAPABILITY_LIFECYCLE_LABELS = {
  'zh-CN': {
    '': '未知 (Unknown)',
    Draft: '草稿 (Draft)',
    Active: '已生效 (Active)',
    Superseded: '已废弃 (Superseded)',
  },
  'en-US': {
    '': 'Unknown',
    Draft: 'Draft',
    Active: 'Active',
    Superseded: 'Superseded',
  },
} satisfies Record<SupportedLocale, Record<'' | 'Draft' | 'Active' | 'Superseded', string>>

export function formatCapabilityLifecycle(
  lifecycle: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  return formatLabel(lifecycle, locale, CAPABILITY_LIFECYCLE_LABELS)
}

/**
 * 命令生命周期状态本地化
 * 遵循主 PRD 第 40 行，Unknown 代表已派发但远端结果未明，必须提示需人工对账 (Reconcile)。
 */
const COMMAND_STATE_LABELS = {
  'zh-CN': {
    '': '结果未知 (Unknown)',
    Completed: '已完成 (Completed)',
    Executing: '执行中 (Executing)',
    Accepted: '已受理 (Accepted)',
    Validating: '验证中 (Validating)',
    Failed: '失败 (Failed)',
    Rejected: '已拒绝 (Rejected)',
    TimedOut: '超时 (TimedOut)',
    Cancelled: '已取消 (Cancelled)',
    Unknown: '结果未知 (Unknown)',
  },
  'en-US': {
    '': 'Outcome Unknown',
    Completed: 'Completed',
    Executing: 'Executing',
    Accepted: 'Accepted',
    Validating: 'Validating',
    Failed: 'Failed',
    Rejected: 'Rejected',
    TimedOut: 'Timed Out',
    Cancelled: 'Cancelled',
    Unknown: 'Outcome Unknown',
  },
} satisfies Record<
  SupportedLocale,
  Record<
    | ''
    | 'Completed'
    | 'Executing'
    | 'Accepted'
    | 'Validating'
    | 'Failed'
    | 'Rejected'
    | 'TimedOut'
    | 'Cancelled'
    | 'Unknown',
    string
  >
>

export function formatCommandState(
  state: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  return formatLabel(state, locale, COMMAND_STATE_LABELS)
}

/**
 * 客户端运行时连接状态 (SignalR)
 */
const CLIENT_RUNTIME_STATE_LABELS = {
  'zh-CN': {
    '': '离线 (Disconnected)',
    Live: '实时在线 (Live)',
    Resyncing: '数据重同步中 (Resyncing)',
    Reconnecting: '连接重试中 (Reconnecting)',
    Bootstrapping: '系统引导中 (Bootstrapping)',
    Degraded: '降级运行 (Degraded)',
    VersionMismatch: '版本不兼容 (VersionMismatch)',
    Disconnected: '连接断开 (Disconnected)',
  },
  'en-US': {
    '': 'Disconnected',
    Live: 'Live',
    Resyncing: 'Resyncing',
    Reconnecting: 'Reconnecting',
    Bootstrapping: 'Bootstrapping',
    Degraded: 'Degraded',
    VersionMismatch: 'Version Mismatch',
    Disconnected: 'Disconnected',
  },
} satisfies Record<
  SupportedLocale,
  Record<
    | ''
    | 'Live'
    | 'Resyncing'
    | 'Reconnecting'
    | 'Bootstrapping'
    | 'Degraded'
    | 'VersionMismatch'
    | 'Disconnected',
    string
  >
>

export function formatClientRuntimeState(
  state: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  return formatLabel(state, locale, CLIENT_RUNTIME_STATE_LABELS)
}

/**
 * 设备品质与新鲜度状态
 */
const DEVICE_QUALITY_LABELS = {
  'zh-CN': {
    '': '未知 (Unknown)',
    Good: '良好 (Good)',
    Uncertain: '可疑 (Uncertain)',
    Bad: '故障 (Bad)',
    Unknown: '未知 (Unknown)',
  },
  'en-US': {
    '': 'Unknown',
    Good: 'Good',
    Uncertain: 'Uncertain',
    Bad: 'Bad',
    Unknown: 'Unknown',
  },
} satisfies Record<SupportedLocale, Record<'' | 'Good' | 'Uncertain' | 'Bad' | 'Unknown', string>>

export function formatDeviceQuality(
  quality: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  return formatLabel(quality, locale, DEVICE_QUALITY_LABELS)
}

const DEVICE_FRESHNESS_LABELS = {
  'zh-CN': {
    '': '未知 (Unknown)',
    Fresh: '即时 (Fresh)',
    Aging: '延迟 (Aging)',
    Stale: '陈旧 (Stale)',
    Unknown: '未知 (Unknown)',
  },
  'en-US': {
    '': 'Unknown',
    Fresh: 'Fresh',
    Aging: 'Aging',
    Stale: 'Stale',
    Unknown: 'Unknown',
  },
} satisfies Record<SupportedLocale, Record<'' | 'Fresh' | 'Aging' | 'Stale' | 'Unknown', string>>

export function formatDeviceFreshness(
  freshness: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  return formatLabel(freshness, locale, DEVICE_FRESHNESS_LABELS)
}

/**
 * 已知 ProblemCode 解释字典
 */
const PROBLEM_DESCRIPTIONS: Record<string, Record<SupportedLocale, string>> = {
  RecentReauthenticationRequired: {
    'zh-CN': '需要重新验证管理员密码以完成提权',
    'en-US': 'Re-authentication required with current administrator password',
  },
  InvalidCredentials: {
    'zh-CN': '账号或密码错误',
    'en-US': 'Invalid account or password',
  },
  AccountLocked: {
    'zh-CN': '账号已被锁定',
    'en-US': 'Account is locked',
  },
  AccountDisabled: {
    'zh-CN': '账号已被禁用',
    'en-US': 'Account is disabled',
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
 * 常见底层纯英文报错详情的友好中文化映射字典（AGENTS.md 规则第 16 条）
 */
const KNOWN_ENGLISH_DETAIL_TRANSLATIONS: Record<string, Record<SupportedLocale, string>> = {
  'The credentials are invalid or the account is unavailable.': {
    'zh-CN': '用户名或密码错误，或该账号处于不可用状态。请核对大小写及账号拼写后重试。',
    'en-US': 'The credentials are invalid or the account is unavailable.',
  },
  'The credentials are invalid.': {
    'zh-CN': '用户名或密码错误，请核对大小写及账号拼写后重试。',
    'en-US': 'The credentials are invalid.',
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
  if (!problem) return localizedText(locale, { 'zh-CN': '未知系统错误', 'en-US': 'Unknown system error' })

  const code = problem.code || 'UnknownError'
  let detail = problem.detail || problem.title || ''
  const translated = detail ? KNOWN_ENGLISH_DETAIL_TRANSLATIONS[detail] : undefined
  if (translated) {
    detail = translated[locale]
  }
  const mapping = PROBLEM_DESCRIPTIONS[code]

  const summary = mapping
    ? mapping[locale]
    : localizedText(locale, { 'zh-CN': '操作未成功', 'en-US': 'Operation Failed' })
  const colon = localizedText(locale, { 'zh-CN': '：', 'en-US': ': ' })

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
  const commandType = command.commandType || localizedText(locale, { 'zh-CN': '命令', 'en-US': 'Command' })
  const prefix = `${commandType} ${stateText}`
  const colon = localizedText(locale, { 'zh-CN': '：', 'en-US': ': ' })

  // 针对已派发但结果未明 (Unknown) 的终态，必须明确警示人工对账，绝不可作为常规 Failed 误导操作员
  if (command.state === 'Unknown') {
    const warning = localizedText(locale, {
      'zh-CN': '当前结果未知 (Unknown)，请勿重复提交，请核对审计日志或联系运维人工对账。',
      'en-US': 'Outcome is Unknown. Do not resubmit; verify audit log or reconcile manually.',
    })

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
    const summary = mapping
      ? mapping[locale]
      : localizedText(locale, { 'zh-CN': '操作未成功', 'en-US': 'Operation Failed' })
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
const OPERATING_MODE_LABELS = {
  'zh-CN': {
    '': '未知 (Unknown)',
    Automatic: '自动 (Automatic)',
    Manual: '手动 (Manual)',
    SemiAuto: '半自动 (SemiAuto)',
    Maintenance: '维护 (Maintenance)',
    Unknown: '未知 (Unknown)',
  },
  'en-US': {
    '': 'Unknown',
    Automatic: 'Automatic',
    Manual: 'Manual',
    SemiAuto: 'SemiAuto',
    Maintenance: 'Maintenance',
    Unknown: 'Unknown',
  },
} satisfies Record<
  SupportedLocale,
  Record<'' | 'Automatic' | 'Manual' | 'SemiAuto' | 'Maintenance' | 'Unknown', string>
>

export function formatOperatingMode(
  mode: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  return formatLabel(mode, locale, OPERATING_MODE_LABELS)
}

/**
 * 运行时状态本地化 (Initializing / Ready / Running / Paused / Recovery / Faulted / Maintenance / Stopping / Unknown)
 */
const OPERATING_STATE_LABELS = {
  'zh-CN': {
    '': '未知 (Unknown)',
    Initializing: '初始化中 (Initializing)',
    Ready: '就绪 (Ready)',
    Running: '运行中 (Running)',
    Paused: '暂停 (Paused)',
    Recovery: '恢复中 (Recovery)',
    Faulted: '故障 (Faulted)',
    Maintenance: '维护中 (Maintenance)',
    Stopping: '停止中 (Stopping)',
    Unknown: '未知 (Unknown)',
  },
  'en-US': {
    '': 'Unknown',
    Initializing: 'Initializing',
    Ready: 'Ready',
    Running: 'Running',
    Paused: 'Paused',
    Recovery: 'Recovery',
    Faulted: 'Faulted',
    Maintenance: 'Maintenance',
    Stopping: 'Stopping',
    Unknown: 'Unknown',
  },
} satisfies Record<
  SupportedLocale,
  Record<
    | ''
    | 'Initializing'
    | 'Ready'
    | 'Running'
    | 'Paused'
    | 'Recovery'
    | 'Faulted'
    | 'Maintenance'
    | 'Stopping'
    | 'Unknown',
    string
  >
>

export function formatOperatingState(
  state: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  return formatLabel(state, locale, OPERATING_STATE_LABELS)
}

/**
 * 状态指示轨紧凑运行模式（专为 80~100px 窄单元格设计，不带长括号后缀）
 */
const RAIL_OPERATING_MODE_LABELS = {
  'zh-CN': {
    '': '未知',
    Automatic: '自动',
    Manual: '手动',
    SemiAuto: '半自动',
    Maintenance: '维护',
    Unknown: '未知',
  },
  'en-US': {
    '': 'Unknown',
    Automatic: 'Automatic',
    Manual: 'Manual',
    SemiAuto: 'SemiAuto',
    Maintenance: 'Maintenance',
    Unknown: 'Unknown',
  },
} satisfies Record<
  SupportedLocale,
  Record<'' | 'Automatic' | 'Manual' | 'SemiAuto' | 'Maintenance' | 'Unknown', string>
>

export function formatRailOperatingMode(
  mode: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  return formatLabel(mode, locale, RAIL_OPERATING_MODE_LABELS)
}

/**
 * 状态指示轨紧凑运行时状态（专为 80~100px 窄单元格设计，不带长括号后缀）
 */
const RAIL_OPERATING_STATE_LABELS = {
  'zh-CN': {
    '': '未知',
    Initializing: '初始化中',
    Ready: '就绪',
    Running: '运行中',
    Paused: '暂停',
    Recovery: '恢复中',
    Faulted: '故障',
    Maintenance: '维护中',
    Stopping: '停止中',
    Unknown: '未知',
  },
  'en-US': {
    '': 'Unknown',
    Initializing: 'Initializing',
    Ready: 'Ready',
    Running: 'Running',
    Paused: 'Paused',
    Recovery: 'Recovery',
    Faulted: 'Faulted',
    Maintenance: 'Maintenance',
    Stopping: 'Stopping',
    Unknown: 'Unknown',
  },
} satisfies Record<
  SupportedLocale,
  Record<
    | ''
    | 'Initializing'
    | 'Ready'
    | 'Running'
    | 'Paused'
    | 'Recovery'
    | 'Faulted'
    | 'Maintenance'
    | 'Stopping'
    | 'Unknown',
    string
  >
>

export function formatRailOperatingState(
  state: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  return formatLabel(state, locale, RAIL_OPERATING_STATE_LABELS)
}

/**
 * 状态指示轨紧凑客户端连接状态（专为 80~100px 窄单元格设计，不带长括号后缀）
 * 对齐契约 ClientRuntimeState: Bootstrapping | Live | Stale | Reconnecting | Resyncing | Offline | VersionMismatch
 */
const RAIL_CLIENT_STATE_LABELS = {
  'zh-CN': {
    '': '离线',
    Live: '在线',
    Resyncing: '重同步',
    Reconnecting: '重连中',
    Bootstrapping: '引导中',
    Stale: '数据滞后',
    Offline: '离线',
    VersionMismatch: '版本不兼容',
    Degraded: '降级',
    Disconnected: '离线',
  },
  'en-US': {
    '': 'Offline',
    Live: 'Live',
    Resyncing: 'Resyncing',
    Reconnecting: 'Reconnecting',
    Bootstrapping: 'Bootstrapping',
    Stale: 'Stale',
    Offline: 'Offline',
    VersionMismatch: 'Version Mismatch',
    Degraded: 'Degraded',
    Disconnected: 'Disconnected',
  },
} satisfies Record<
  SupportedLocale,
  Record<
    | ''
    | 'Live'
    | 'Resyncing'
    | 'Reconnecting'
    | 'Bootstrapping'
    | 'Stale'
    | 'Offline'
    | 'VersionMismatch'
    | 'Degraded'
    | 'Disconnected',
    string
  >
>

export function formatRailClientState(
  state: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  return formatLabel(state, locale, RAIL_CLIENT_STATE_LABELS)
}

/**
 * 状态指示轨紧凑设备运行状态（专为 80~100px 窄单元格设计）
 */
const RAIL_DEVICE_STATE_LABELS = {
  'zh-CN': {
    '': '未知',
    Ready: '就绪',
    Connected: '已连接',
    Running: '运行中',
    Connecting: '连接中',
    Reconnecting: '重连中',
    Synchronizing: '同步中',
    Faulted: '故障',
    Degraded: '降级',
    Stopped: '已停止',
    Stopping: '停止中',
    Disabled: '已停用',
    Unconfigured: '未配置',
    Unknown: '未知',
  },
  'en-US': {
    '': 'Unknown',
    Ready: 'Ready',
    Connected: 'Connected',
    Running: 'Running',
    Connecting: 'Connecting',
    Reconnecting: 'Reconnecting',
    Synchronizing: 'Synchronizing',
    Faulted: 'Faulted',
    Degraded: 'Degraded',
    Stopped: 'Stopped',
    Stopping: 'Stopping',
    Disabled: 'Disabled',
    Unconfigured: 'Unconfigured',
    Unknown: 'Unknown',
  },
} satisfies Record<
  SupportedLocale,
  Record<
    | ''
    | 'Ready'
    | 'Connected'
    | 'Running'
    | 'Connecting'
    | 'Reconnecting'
    | 'Synchronizing'
    | 'Faulted'
    | 'Degraded'
    | 'Stopped'
    | 'Stopping'
    | 'Disabled'
    | 'Unconfigured'
    | 'Unknown',
    string
  >
>

export function formatRailDeviceState(
  state: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  return formatLabel(state, locale, RAIL_DEVICE_STATE_LABELS)
}

const RAIL_DEVICE_QUALITY_SHORT = {
  'zh-CN': {
    Good: '优良',
    Uncertain: '可疑',
    Bad: '异常',
    Unknown: '未知',
  },
  'en-US': {
    Good: 'Good',
    Uncertain: 'Uncertain',
    Bad: 'Bad',
    Unknown: 'Unknown',
  },
}

const RAIL_DEVICE_FRESHNESS_SHORT = {
  'zh-CN': {
    Fresh: '实时',
    Aging: '滞后',
    Stale: '超时',
    Unknown: '未知',
  },
  'en-US': {
    Fresh: 'Fresh',
    Aging: 'Aging',
    Stale: 'Stale',
    Unknown: 'Unknown',
  },
}

export function formatRailDeviceQuality(
  quality: string | null | undefined,
  freshness: string | null | undefined,
  locale: SupportedLocale = 'zh-CN',
): string {
  const qDict = RAIL_DEVICE_QUALITY_SHORT[locale] ?? RAIL_DEVICE_QUALITY_SHORT['zh-CN']
  const fDict = RAIL_DEVICE_FRESHNESS_SHORT[locale] ?? RAIL_DEVICE_FRESHNESS_SHORT['zh-CN']
  const qStr = (quality && qDict[quality as keyof typeof qDict]) ?? (locale === 'en-US' ? 'Unknown' : '未知')
  const fStr = (freshness && fDict[freshness as keyof typeof fDict]) ?? (locale === 'en-US' ? 'Unknown' : '未知')
  return `${qStr}/${fStr}`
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
  if (reason === 'receipt-unconfirmed') {
    return localizedText(locale, {
      'zh-CN': `${commandType} 已尝试提交（ID: ${commandId}），但提交回执未确认（网络中断或服务无响应）。当前结果未知 (Unknown)，请勿重复提交，请核对审计日志或联系运维人工对账。`,
      'en-US': `${commandType} submission attempted (ID: ${commandId}), but receipt confirmation was lost or timed out. Outcome is Unknown. Do not resubmit; verify audit log or reconcile manually.`,
    })
  }
  return localizedText(locale, {
    'zh-CN': `${commandType} 已受理（ID: ${commandId}），但状态对账超时/网络查询中断。当前结果未知 (Unknown)，请勿重复提交，请核对审计日志或联系运维人工对账。`,
    'en-US': `${commandType} accepted (ID: ${commandId}), but reconciliation query timed out or failed. Outcome is Unknown. Do not resubmit; verify audit log or reconcile manually.`,
  })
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
  { key: MessageKey; params?: Record<string, unknown> } | { cause: unknown; fallbackKey?: MessageKey }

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
  t: (key: MessageKey, values?: Record<string, unknown>) => string = (k) => k,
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
