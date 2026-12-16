<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { computed, onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useToast } from '@/app/use-toast'
import { useSafeI18n, type SupportedLocale } from '@/i18n'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import { formatDisplayVersion } from '@/build/release'
import type { CommandStatus } from '@/contracts/commands'
import type { DeploymentSettings, SystemConfig, SystemConfigs } from '@/contracts/production'
import {
  formatCommandErrorInfo,
  formatQueryErrorInfo,
  formatCommandState,
  toSupportedLocale,
  type CommandErrorInfo,
  type QueryErrorInfo,
} from '@/utils/formatters'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'

export type SettingsViewMode = 'composite' | 'cards' | 'table'

export interface BenchmarkField {
  code: string
  name: string
  groupCode: string
  defaultValue: string
  unit?: string
  isBoolean?: boolean
  description: string
  orderNo: number
}

export interface BenchmarkCard {
  id: string
  title: string
  subtitle: string
  icon: string
  badgeText: string
  fields: BenchmarkField[]
}

const services = useServices()
const toast = useToast()
const { t, locale } = useSafeI18n()
const currentLocale = computed<SupportedLocale>(() => toSupportedLocale(locale.value))
const runtime = useRuntimeStore()
const configs = ref<SystemConfigs | null>(null)
const configPage = ref(1)
const configPageSize = ref(20)
const configTotal = ref(0)
const deployment = ref<DeploymentSettings | null>(null)
const loading = ref(false)
const submitting = ref(false)
const activeView = ref<SettingsViewMode>('composite')

// 核心工业卡片定义：直连 system_configs 数据库表
const benchmarkCards: BenchmarkCard[] = [
  {
    id: 'process-benchmark',
    title: '工艺基准 · 托盘与载荷',
    subtitle: 'Process Pallet & Payload',
    icon: '📦',
    badgeText: '生产工艺事实源',
    fields: [
      {
        code: 'process.pallet.length',
        name: '托盘基准长度',
        groupCode: 'process',
        defaultValue: '1400',
        unit: 'mm',
        description: '标准托盘物理长度，超出将触发越界阻断',
        orderNo: 10,
      },
      {
        code: 'process.pallet.width',
        name: '托盘基准宽度',
        groupCode: 'process',
        defaultValue: '1200',
        unit: 'mm',
        description: '标准托盘物理宽度，超出将触发越界阻断',
        orderNo: 20,
      },
      {
        code: 'process.pallet.height',
        name: '托盘底座高度',
        groupCode: 'process',
        defaultValue: '150',
        unit: 'mm',
        description: '叉车托盘底板厚度高度',
        orderNo: 30,
      },
      {
        code: 'process.pallet.maxHeight',
        name: '堆码安全限高',
        groupCode: 'process',
        defaultValue: '2125',
        unit: 'mm',
        description: '不含托盘底座的箱体码垛高度上限（现场确认 2125mm）',
        orderNo: 40,
      },
      {
        code: 'process.pallet.maxWeight',
        name: '托盘额定载荷',
        groupCode: 'process',
        defaultValue: '3000',
        unit: 'kg',
        description: '托盘结构允许承受的最大安全毛重（现场确认 3000kg）',
        orderNo: 50,
      },
      {
        code: 'process.carton.maxWeight',
        name: '单箱最大重量',
        groupCode: 'process',
        defaultValue: '29',
        unit: 'kg',
        description: '产品单箱最大重量（现场确认 29kg）',
        orderNo: 60,
      },
      {
        code: 'process.carton.defaultTareWeightKg',
        name: '纸箱默认标称皮重',
        groupCode: 'process',
        defaultValue: '1.0',
        unit: 'kg',
        description: '当包装纸箱 BOM 差异数据缺失、为负或异常时回退采用的在线标称皮重',
        orderNo: 65,
      },
      {
        code: 'process.conveyor.maxSpeed',
        name: '进料输送线限速',
        groupCode: 'process',
        defaultValue: '30',
        unit: 'm/min',
        description: '进料端滚筒/皮带输送机最高线速度',
        orderNo: 70,
      },
      {
        code: 'process.scale.decimals',
        name: '称重仪有效小数位数',
        groupCode: 'process',
        defaultValue: '2',
        unit: '位',
        description: 'Modbus 称重仪表原始整型寄存器值缩放小数位数（3 代表 0.001，2 代表 0.01）',
        orderNo: 80,
      },
    ],
  },
  {
    id: 'process-tolerance',
    title: '工艺容差 · 几何与防呆',
    subtitle: 'Process Tolerance & Interlock',
    icon: '📐',
    badgeText: '物理防呆互锁',
    fields: [
      {
        code: 'process.tolerance.overhang',
        name: '边缘外悬容差',
        groupCode: 'process',
        defaultValue: '0',
        unit: 'mm',
        description: '0 表示严格零外悬，超出托盘即阻断',
        orderNo: 110,
      },
      {
        code: 'process.tolerance.boxGap',
        name: '纸箱紧凑间隙',
        groupCode: 'process',
        defaultValue: '2',
        unit: 'mm',
        description: '相邻箱体紧贴防粘连的安全预留间隙',
        orderNo: 120,
      },
      {
        code: 'process.guard.blockOverlap',
        name: '重叠干涉阻断',
        groupCode: 'process',
        defaultValue: 'true',
        isBoolean: true,
        description: '同层纸箱包围盒相交时强制阻断下发',
        orderNo: 130,
      },
      {
        code: 'process.guard.enforceLabelOutward',
        name: '外周标签朝外校验',
        groupCode: 'process',
        defaultValue: 'true',
        isBoolean: true,
        description: '要求托盘四周边缘纸箱的条码标签必须朝向外侧',
        orderNo: 140,
      },
    ],
  },
  {
    id: 'security-settings',
    title: '安全设置 · 会话与准入',
    subtitle: 'Security & Access Control',
    icon: '🛡️',
    badgeText: '工控安全防御',
    fields: [
      {
        code: 'security.session.lifetimeMinutes',
        name: '会话有效时长',
        groupCode: 'security',
        defaultValue: '480',
        unit: 'min',
        description: '登录凭据超时自动登出周期',
        orderNo: 210,
      },
      {
        code: 'security.session.lockoutMinutes',
        name: '无操作锁屏时长',
        groupCode: 'security',
        defaultValue: '15',
        unit: 'min',
        description: '屏幕静止无操作进入锁屏保护的时间',
        orderNo: 220,
      },
      {
        code: 'security.login.singleDeviceEnabled',
        name: '单设备登录互踢',
        groupCode: 'security',
        defaultValue: 'false',
        isBoolean: true,
        description: '同一账号新登录将注销并中断其余旧终端',
        orderNo: 230,
      },
      {
        code: 'security.reauthentication.enabled',
        name: '高风险操作再次认证',
        groupCode: 'security',
        defaultValue: 'true',
        isBoolean: true,
        description:
          '开启（true）时执行高风险工程或安全命令前须完成管理员密码再次认证；设为 false 后全局禁用再次认证校验与弹窗。',
        orderNo: 30,
      },
    ],
  },
  {
    id: 'kinematics-elevation',
    title: '运动安全 · 升降轴标高与干涉',
    subtitle: 'Z-Axis Safety & Interference',
    icon: '🛡️',
    badgeText: '运动学安全基准',
    fields: [
      {
        code: 'kinematics.z.lowInterferenceThreshold',
        name: '低位工件防撞门限',
        groupCode: 'kinematics',
        defaultValue: '1000',
        unit: 'mm',
        description: '垂直升降轴低位防撞干涉门限 (mm)，下降深度超过此值触发低位互锁限制水平高速',
        orderNo: 310,
      },
      {
        code: 'kinematics.z.safeElevation',
        name: '安全跨越与避让标高',
        groupCode: 'kinematics',
        defaultValue: '0',
        unit: 'mm',
        description: '垂直升降轴顶端最高安全标高 (0 mm)，回原点与平移避让安全高度',
        orderNo: 320,
      },
      {
        code: 'kinematics.z.hysteresisBuffer',
        name: '防抖滞环缓冲距离',
        groupCode: 'kinematics',
        defaultValue: '20',
        unit: 'mm',
        description: '临界防振荡滞环（解除干涉需达到门限 + 滞环）',
        orderNo: 330,
      },
      {
        code: 'kinematics.z.standbyElevation',
        name: '默认待料停泊标高',
        groupCode: 'kinematics',
        defaultValue: '0',
        unit: 'mm',
        description: '垂直升降轴默认待料停泊标高 (0 mm)，一键回待料位顶端安全高度',
        orderNo: 340,
      },
    ],
  },
]

const cardValues = reactive<Record<string, string>>({})
const originalCardValues = reactive<Record<string, string>>({})
const cardSaveTarget = ref<{ card: BenchmarkCard; dirtyFields: BenchmarkField[] } | null>(null)
const rawCommandError = ref<CommandErrorInfo | null>(null)
const rawQueryError = ref<QueryErrorInfo | null>(null)
const commandError = computed(() => formatCommandErrorInfo(rawCommandError.value, currentLocale.value))
const queryError = computed(() => formatQueryErrorInfo(rawQueryError.value, currentLocale.value, t))
const error = computed(() => commandError.value ?? queryError.value)
const command = ref<CommandStatus | null>(null)
const createOpen = ref(false)
const editTarget = ref<SystemConfig | null>(null)
const deleteTarget = ref<SystemConfig | null>(null)
const createForm = reactive({
  code: '',
  name: '',
  value: '',
  groupCode: '',
  orderNo: 100,
  remark: '',
})
const editForm = reactive({
  name: '',
  value: '',
  remark: '',
})
const saveGate = useCommandGate('SystemConfig.Save', { targetStateEvidence: true })
const deleteGate = useCommandGate('SystemConfig.Delete', { targetStateEvidence: true })
let requestGeneration = 0
let commandGeneration = 0

const groupFilter = ref('')
const searchFilter = ref('')

const deploymentUnavailableReason = computed(() => t('system.deploymentUnavailableReason'))

const deploymentSections = computed(() => {
  const settings = deployment.value
  if (!settings) return []
  return [
    {
      title: t('system.groupSecurity'),
      fields: [
        { label: t('system.transportMode'), value: settings.transportMode },
        { label: t('system.sessionLifetime'), value: String(settings.sessionLifetimeMinutesDefault) },
      ],
    },
    {
      title: t('system.groupQueue'),
      fields: [
        { label: t('system.productionQueue'), value: String(settings.runtimeQueueCapacity) },
        { label: t('system.executionQueue'), value: String(settings.executionQueueCapacity) },
        { label: t('system.outboxBatchSize'), value: String(settings.outboxBatchSize) },
        { label: t('system.outboxPollInterval'), value: String(settings.outboxPollIntervalMilliseconds) },
      ],
    },
    {
      title: t('system.groupComm'),
      fields: [
        { label: t('system.defaultTimeout'), value: String(settings.communicationDefaultTimeoutMs) },
        { label: t('system.reconnectInterval'), value: String(settings.communicationReconnectMinMs) },
        { label: t('system.reconnectMaxInterval'), value: String(settings.communicationReconnectMaxMs) },
      ],
    },
    {
      title: t('system.groupPersistence'),
      fields: [
        { label: t('system.busyTimeout'), value: String(settings.persistenceBusyTimeoutSeconds) },
        {
          label: '系统版本',
          value: formatDisplayVersion(settings.hmiReleaseId || settings.serverReleaseId),
        },
        { label: 'API Contract', value: settings.apiContractVersion },
        { label: 'Realtime Contract', value: settings.realtimeContractVersion },
      ],
    },
    {
      title: t('system.siteConstraints'),
      fields: settings.siteConstraints.map((constraint) => ({
        label: constraint.key,
        value: constraint.value,
      })),
    },
  ].filter((section) => section.fields.length > 0)
})

onMounted(() => void initialize())
onBeforeUnmount(() => {
  requestGeneration += 1
  commandGeneration += 1
})

async function initialize(): Promise<void> {
  loading.value = true
  try {
    await Promise.all([loadConfigs(), loadDeployment()])
  } finally {
    loading.value = false
  }
}

function syncCardValues(): void {
  const items = configs.value?.items ?? []
  for (const card of benchmarkCards) {
    for (const field of card.fields) {
      const found = items.find((item) => item.code === field.code)
      const val = found?.value ?? field.defaultValue
      cardValues[field.code] = val
      originalCardValues[field.code] = val
    }
  }
}

function isCardDirty(card: BenchmarkCard): boolean {
  return card.fields.some((f) => cardValues[f.code] !== originalCardValues[f.code])
}

function getCardDirtyFields(card: BenchmarkCard): BenchmarkField[] {
  return card.fields.filter((f) => cardValues[f.code] !== originalCardValues[f.code])
}

function resetCardValues(card: BenchmarkCard): void {
  for (const field of card.fields) {
    cardValues[field.code] = originalCardValues[field.code] ?? field.defaultValue
  }
}

function openCardSave(card: BenchmarkCard): void {
  const dirtyFields = getCardDirtyFields(card)
  if (dirtyFields.length === 0) return
  cardSaveTarget.value = { card, dirtyFields }
}

async function submitCardSave(reason: string): Promise<void> {
  const target = cardSaveTarget.value
  cardSaveTarget.value = null
  if (!target) return
  for (const field of target.dirtyFields) {
    const existing = configs.value?.items.find((item) => item.code === field.code)
    await runCommand(
      'SystemConfig.Save',
      {
        code: field.code,
        name: field.name,
        value: cardValues[field.code] ?? field.defaultValue,
        groupCode: field.groupCode,
        orderNo: field.orderNo,
        remark: field.description,
      },
      {
        reason,
        ...(existing?.version !== undefined ? { expectedVersion: existing.version } : {}),
      },
    )
  }
}

async function loadConfigs(): Promise<void> {
  const generation = ++requestGeneration
  try {
    const projection = await services.query.systemConfigs({
      page: configPage.value,
      pageSize: configPageSize.value,
      ...(groupFilter.value.trim() ? { group: groupFilter.value.trim() } : {}),
      ...(searchFilter.value.trim() ? { search: searchFilter.value.trim() } : {}),
    })
    if (generation !== requestGeneration) return
    configs.value = projection
    configTotal.value = projection.total
    syncCardValues()
    rawQueryError.value = null
  } catch {
    if (generation === requestGeneration) rawQueryError.value = { key: 'system.queryFailedConfigs' }
  }
}

async function loadDeployment(): Promise<void> {
  try {
    deployment.value = await services.query.deploymentSettings()
  } catch {
    deployment.value = null
  }
}

function createDisabledReason(): string | null {
  if (!saveGate.value.allowed) return saveGate.value.disabledReason
  return null
}

// 表单完整性在对话框内校验（确认按钮阻断），不得阻塞打开对话框的入口按钮。
function createFormBlockedReason(): string | null {
  if (!createForm.code.trim()) return t('system.mustFillCode')
  if (!createForm.name.trim()) return t('system.mustFillName')
  return null
}

function editFormBlockedReason(): string | null {
  if (!editForm.name.trim()) return t('system.mustFillName')
  return null
}

function editDisabledReason(): string | null {
  if (submitting.value) return t('system.configProcessing')
  return saveGate.value.disabledReason ?? null
}

function deleteDisabledReason(config: SystemConfig): string | null {
  if (config.isSystem) return t('system.builtinParamCannotDelete')
  if (submitting.value) return t('system.configProcessing')
  return deleteGate.value.disabledReason ?? null
}

function openEdit(config: SystemConfig): void {
  editForm.name = config.name
  editForm.value = config.value ?? ''
  editForm.remark = config.remark ?? ''
  editTarget.value = config
}

async function submitCreate(reason: string): Promise<void> {
  createOpen.value = false
  const payload = {
    code: createForm.code.trim(),
    name: createForm.name.trim(),
    value: createForm.value,
    groupCode: createForm.groupCode.trim() || null,
    orderNo: createForm.orderNo,
    remark: createForm.remark.trim() || null,
  }
  createForm.code = ''
  createForm.name = ''
  createForm.value = ''
  createForm.groupCode = ''
  createForm.orderNo = 100
  createForm.remark = ''
  if (!payload.code || !payload.name) return
  await runCommand('SystemConfig.Save', payload, { reason })
}

async function submitEdit(reason: string): Promise<void> {
  const target = editTarget.value
  editTarget.value = null
  if (!target) return
  await runCommand(
    'SystemConfig.Save',
    {
      code: target.code,
      name: editForm.name.trim(),
      value: editForm.value,
      groupCode: target.groupCode,
      orderNo: target.orderNo,
      remark: editForm.remark.trim() || null,
    },
    { reason, expectedVersion: target.version },
  )
}

async function submitDelete(reason: string): Promise<void> {
  const target = deleteTarget.value
  deleteTarget.value = null
  if (!target) return
  await runCommand('SystemConfig.Delete', { code: target.code }, { reason })
}

async function runCommand(
  commandType: 'SystemConfig.Save' | 'SystemConfig.Delete',
  payload: unknown,
  options: { reason: string; expectedVersion?: number },
): Promise<void> {
  submitting.value = true
  rawCommandError.value = null
  const generation = ++commandGeneration
  const initialCommandId = createUuid()
  let trackingCommandId: string = initialCommandId
  let sendAttempted = false
  let accepted = false
  try {
    await services.auth.refreshAntiforgery()
    sendAttempted = true
    const receipt = await services.commands.submit(
      commandType,
      {
        commandId: initialCommandId,
        reason: options.reason,
        ...(options.expectedVersion === undefined ? {} : { expectedVersion: options.expectedVersion }),
        clientTimestamp: new Date().toISOString(),
        payload,
      },
      { targetStateEvidence: true },
    )
    accepted = true
    trackingCommandId = receipt.commandId
    command.value = {
      commandId: receipt.commandId,
      commandType,
      state: receipt.currentState,
      version: receipt.version,
      createdAt: receipt.acceptedAt,
      updatedAt: receipt.acceptedAt,
      correlationId: receipt.correlationId,
      failureCode: null,
      failureDetail: null,
    }
    const terminal = await reconcile(receipt.commandId, generation)
    command.value = terminal
    if (terminal.state !== 'Completed') {
      rawCommandError.value = { kind: 'terminal', command: terminal }
      toast.danger(
        `${terminal.failureCode ?? terminal.state}：${terminal.failureDetail ?? '命令未完成，需要人工对账'}`,
      )
    } else {
      toast.success(`${commandType} 操作成功完成`)
      if (typeof services.query.bootstrap === 'function') {
        try {
          runtime.bootstrap = await services.query.bootstrap()
        } catch {
          // 刷新 bootstrap 失败不影响本次保存结果
        }
      }
    }
    // 读写时序彻底解耦：写命令使命已在 terminal 达成；随后的后台列表刷新哪怕失败，也绝不反向污染写状态机
    try {
      await loadConfigs()
    } catch (queryCause) {
      rawQueryError.value = { cause: queryCause, fallbackKey: 'system.queryFailed' }
    }
  } catch (cause) {
    if (generation === commandGeneration) {
      // 区分：确定未发送 / 服务端明确拒绝 VS 请求已尝试发送、结果无法确认 (Unknown)
      // 只有在尚未受理（!accepted）的前提下：
      // - 确定未发送：本地校验未过、refreshAntiforgery 失败（sendAttempted 为 false）；
      // - 明确拒绝：服务端返回确定性 4xx 错误（排除 408 请求超时）或前端门禁拦截；
      // 一旦 accepted 为 true，任何后续查询异常（无论 4xx、5xx 还是断网）绝不能推翻写命令已受理的事实，必须判定为 Unknown！
      const isDefinitiveRejection =
        !accepted &&
        (!sendAttempted ||
          (cause instanceof ApplicationError &&
            cause.problem.status >= 400 &&
            cause.problem.status < 500 &&
            cause.problem.status !== 408))

      if (isDefinitiveRejection) {
        // 确定未发送或服务端明确返回 4xx 拒绝受理
        rawCommandError.value = { kind: 'exception', commandType, cause }
        const errInfo = formatCommandErrorInfo(rawCommandError.value, currentLocale.value)
        if (errInfo) toast.danger(errInfo)
      } else {
        // 请求已尝试发送，但因网络中断、服务无响应/5xx、超时或响应回执无法确认；
        // 或命令已获得受理但在后续对账查询中超时或网络中断。
        // 遵循主 PRD 第 40 行与 SAD 架构不变量：此时不能判定为 Failed 或未受理，必须显式保持 Unknown 终态并保留 commandId，警告不可重复提交并指引人工对账。
        command.value = {
          commandId: trackingCommandId,
          commandType,
          version: command.value?.commandId === trackingCommandId ? command.value.version : 1,
          createdAt:
            command.value?.commandId === trackingCommandId
              ? command.value.createdAt
              : new Date().toISOString(),
          updatedAt: new Date().toISOString(),
          correlationId:
            command.value?.commandId === trackingCommandId ? command.value.correlationId : trackingCommandId,
          failureCode: null,
          failureDetail: null,
          state: 'Unknown',
        }
        const unknownReason = accepted ? 'reconcile-timeout' : 'receipt-unconfirmed'
        rawCommandError.value = {
          kind: 'unknownOutcome',
          commandType,
          commandId: trackingCommandId,
          reason: unknownReason,
        }
        const errInfo = formatCommandErrorInfo(rawCommandError.value, currentLocale.value)
        if (errInfo) toast.danger(errInfo)
      }
    }
  } finally {
    if (generation === commandGeneration) submitting.value = false
  }
}

async function reconcile(commandId: string, generation: number): Promise<CommandStatus> {
  for (let attempt = 0; attempt < 150; attempt += 1) {
    if (generation !== commandGeneration) throw new Error('Command reconciliation cancelled.')
    const current = await services.commands.get(commandId)
    if (['Completed', 'Rejected', 'Failed', 'TimedOut', 'Cancelled', 'Unknown'].includes(current.state))
      return current
    await new Promise((resolve) => window.setTimeout(resolve, 100))
  }
  throw new Error('Command reconciliation timed out; outcome remains Unknown until Server reconciliation.')
}
</script>

<template>
  <div class="page settings-page">
    <header class="page-head">
      <div>
        <h1>{{ t('system.settingsTitle') }}</h1>
        <p class="page-sub">
          {{ t('system.settingsSubtitle') }}
        </p>
      </div>
      <div class="page-actions">
        <IndustrialButton
          :disabled="Boolean(createDisabledReason()) || submitting"
          :disabled-reason="createDisabledReason()"
          @click="createOpen = true"
        >
          {{ t('system.addConfig') }}
        </IndustrialButton>
        <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
      </div>
    </header>
    <p v-if="error" class="inline-alert" role="alert">
      {{ error }}
      <template v-if="command?.commandId && !error.includes(command.commandId)">
        · <span class="mono">{{ command.commandId }}</span>
      </template>
    </p>
    <p v-else-if="command?.state === 'Completed'" class="inline-success" role="status">
      {{ command.commandType }} {{ formatCommandState('Completed', currentLocale) }} ·
      <span class="mono">{{ command.commandId }}</span>
    </p>

    <!-- 视图模式切片器 -->
    <div class="view-switcher-bar">
      <div class="seg-pill" role="group" aria-label="设置视图模式">
        <button
          type="button"
          :class="{ active: activeView === 'composite' }"
          @click="activeView = 'composite'"
        >
          <span class="full-text">📑 复合联动视图</span>
          <span class="short-text">复合</span>
        </button>
        <button type="button" :class="{ active: activeView === 'cards' }" @click="activeView = 'cards'">
          <span class="full-text">⚙️ 核心工艺卡片</span>
          <span class="short-text">卡片</span>
        </button>
        <button type="button" :class="{ active: activeView === 'table' }" @click="activeView = 'table'">
          <span class="full-text">📋 全量参数台账</span>
          <span class="short-text">台账</span>
        </button>
      </div>
    </div>

    <!-- 核心工业卡片区域（复合模式与卡片模式下呈现） -->
    <section v-if="activeView === 'composite' || activeView === 'cards'" class="benchmark-cards-grid">
      <article
        v-for="card in benchmarkCards"
        :key="card.id"
        class="card industrial-benchmark-card"
        :class="{ 'card--dirty': isCardDirty(card) }"
      >
        <div class="benchmark-card__head">
          <div class="benchmark-card__title-group">
            <span class="benchmark-card__icon" aria-hidden="true">{{ card.icon }}</span>
            <div>
              <h2 class="benchmark-card__title">{{ card.title }}</h2>
              <span class="benchmark-card__subtitle">{{ card.subtitle }}</span>
            </div>
          </div>
          <div class="benchmark-card__meta">
            <span v-if="isCardDirty(card)" class="dirty-badge">● 未保存修改</span>
            <span class="benchmark-card__tag">{{ card.badgeText }}</span>
          </div>
        </div>

        <div class="benchmark-card__body">
          <div v-for="field in card.fields" :key="field.code" class="benchmark-field-row">
            <div class="field-meta">
              <label :for="`input-${field.code}`" class="field-name">{{ field.name }}</label>
              <span class="field-desc">{{ field.description }}</span>
            </div>
            <div class="field-ctrl">
              <!-- 布尔类型切换按钮 -->
              <template v-if="field.isBoolean">
                <button
                  :id="`input-${field.code}`"
                  type="button"
                  class="tactile-switch"
                  :class="{ active: cardValues[field.code] === 'true' }"
                  @click="cardValues[field.code] = cardValues[field.code] === 'true' ? 'false' : 'true'"
                >
                  <span class="switch-handle" />
                  <span class="switch-label">{{
                    cardValues[field.code] === 'true' ? '已启用' : '已关闭'
                  }}</span>
                </button>
              </template>
              <!-- 文本/数值输入控件 -->
              <template v-else>
                <div class="unit-input-wrap">
                  <input
                    :id="`input-${field.code}`"
                    v-model="cardValues[field.code]"
                    class="industrial-input mono"
                    type="text"
                    maxlength="64"
                  />
                  <span v-if="field.unit" class="unit-addon">{{ field.unit }}</span>
                </div>
              </template>
            </div>
          </div>
        </div>

        <div class="benchmark-card__foot">
          <IndustrialButton
            variant="default"
            :disabled="!isCardDirty(card) || submitting"
            @click="resetCardValues(card)"
          >
            还原配置
          </IndustrialButton>
          <IndustrialButton
            variant="primary"
            :busy="submitting && cardSaveTarget?.card.id === card.id"
            :disabled="!isCardDirty(card) || submitting || !saveGate.allowed"
            :disabled-reason="saveGate.disabledReason"
            @click="openCardSave(card)"
          >
            保存卡片修改
          </IndustrialButton>
        </div>
      </article>
    </section>

    <!-- 全量参数台账表格（复合模式与列表模式下呈现） -->
    <section v-if="activeView === 'composite' || activeView === 'table'" class="card">
      <div class="card__head">
        {{ t('system.runtimeConfigsTitle', { count: configs?.total ?? 0 }) }}
        <div class="filter-row">
          <input
            v-model="groupFilter"
            class="filter-input"
            :placeholder="t('system.filterByGroupPlaceholder')"
            @change="loadConfigs"
          />
          <input
            v-model="searchFilter"
            class="filter-input"
            :placeholder="t('system.searchByCodeOrNamePlaceholder')"
            @change="loadConfigs"
          />
          <IndustrialButton :busy="loading" @click="loadConfigs"> {{ t('system.query') }} </IndustrialButton>
        </div>
      </div>
      <div class="table-responsive">
        <table class="config-table" :aria-busy="loading">
          <thead>
            <tr>
              <th>{{ t('common.code') }}</th>
              <th>{{ t('common.name') }}</th>
              <th>{{ t('system.colValue') }}</th>
              <th>{{ t('system.colGroup') }}</th>
              <th>{{ t('system.colType') }}</th>
              <th>{{ t('system.colRemark') }}</th>
              <th>{{ t('common.actions') }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="config in configs?.items ?? []" :key="config.code">
              <td class="mono">{{ config.code }}</td>
              <td>{{ config.name }}</td>
              <td class="mono">{{ config.value ?? '—' }}</td>
              <td class="mono">{{ config.groupCode ?? '—' }}</td>
              <td>
                <StatusTag
                  :tone="config.isSystem ? 'info' : 'success'"
                  :label="config.isSystem ? t('system.builtIn') : t('system.customRole')"
                />
              </td>
              <td class="remark-cell">{{ config.remark ?? '—' }}</td>
              <td>
                <div class="action-cell">
                  <IndustrialButton
                    :busy="submitting && editTarget?.code === config.code"
                    :disabled="Boolean(editDisabledReason())"
                    :disabled-reason="editDisabledReason()"
                    @click="openEdit(config)"
                  >
                    {{ t('common.edit') }}
                  </IndustrialButton>
                  <IndustrialButton
                    variant="danger"
                    :disabled="Boolean(deleteDisabledReason(config))"
                    :disabled-reason="deleteDisabledReason(config)"
                    @click="deleteTarget = config"
                  >
                    {{ t('common.delete') }}
                  </IndustrialButton>
                </div>
              </td>
            </tr>
            <tr v-if="!configs || configs.items.length === 0">
              <td colspan="7" class="empty-state">{{ t('system.noMatchingConfigs') }}</td>
            </tr>
          </tbody>
        </table>
      </div>
      <footer class="pager">
        <IndustrialPagination
          :page="configPage"
          :page-size="configPageSize"
          :total="configTotal"
          :loading="loading"
          layout="full"
          @update:page="
            (p) => {
              configPage = p
              void loadConfigs()
            }
          "
          @update:page-size="
            (s) => {
              configPageSize = s
              configPage = 1
              void loadConfigs()
            }
          "
        />
      </footer>
    </section>

    <section class="card">
      <div class="card__head">{{ t('system.deploymentSettingsTitle') }}</div>
      <p v-if="!deployment" class="empty-state">{{ deploymentUnavailableReason }}</p>
      <div v-else class="settings-grid">
        <section v-for="section in deploymentSections" :key="section.title" class="settings-card">
          <div class="settings-card__title">{{ section.title }}</div>
          <div class="settings-card__body">
            <label v-for="field in section.fields" :key="field.label" class="setting-field">
              <span>{{ field.label }}</span>
              <input type="text" :value="field.value" readonly disabled />
            </label>
          </div>
        </section>
      </div>
    </section>

    <HighRiskConfirmDialog
      :open="createOpen"
      :title="t('system.addConfigTitle')"
      :target="createForm.code || t('system.newConfigTarget')"
      :current-state="t('system.addConfigCurrentState')"
      :impact="t('system.addConfigImpact')"
      :extra-blocked-reason="createFormBlockedReason()"
      requires-reason
      requires-reauthentication
      @close="createOpen = false"
      @confirm="submitCreate"
    >
      <label class="dialog-field">
        <span>{{ t('system.fieldCode') }}</span>
        <input v-model="createForm.code" maxlength="128" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldName') }}</span>
        <input v-model="createForm.name" maxlength="64" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldValue') }}</span>
        <input v-model="createForm.value" maxlength="512" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldGroup') }}</span>
        <input v-model="createForm.groupCode" maxlength="64" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldOrder') }}</span>
        <input v-model.number="createForm.orderNo" type="number" min="0" max="9999" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldRemark') }}</span>
        <input v-model="createForm.remark" maxlength="256" autocomplete="off" />
      </label>
    </HighRiskConfirmDialog>

    <HighRiskConfirmDialog
      :open="editTarget !== null"
      :title="t('system.editConfigTitle')"
      :target="editTarget ? `${editTarget.name} (${editTarget.code})` : 'Unknown'"
      :current-state="
        editTarget
          ? `${editTarget.name} = ${editTarget.value ?? t('system.emptyValue')}${editTarget.isSystem ? ` · ${t('system.systemReserved')}` : ''}`
          : 'Unknown'
      "
      :impact="t('system.editConfigImpact')"
      :extra-blocked-reason="editFormBlockedReason()"
      requires-reason
      requires-reauthentication
      @close="editTarget = null"
      @confirm="submitEdit"
    >
      <label class="dialog-field">
        <span>{{ t('system.fieldName') }}</span>
        <input v-model="editForm.name" maxlength="64" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.editFieldValueHint') }}</span>
        <input v-model="editForm.value" maxlength="512" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldRemark') }}</span>
        <input v-model="editForm.remark" maxlength="256" autocomplete="off" />
      </label>
    </HighRiskConfirmDialog>

    <HighRiskConfirmDialog
      :open="deleteTarget !== null"
      :title="t('system.deleteConfigTitle')"
      :target="deleteTarget ? `${deleteTarget.name} (${deleteTarget.code})` : 'Unknown'"
      :current-state="
        deleteTarget
          ? `${deleteTarget.name} = ${deleteTarget.value ?? t('system.emptyValue')} · ${t('system.customConfig')}`
          : 'Unknown'
      "
      :impact="t('system.deleteConfigImpact')"
      requires-reason
      requires-reauthentication
      @close="deleteTarget = null"
      @confirm="submitDelete"
    />

    <!-- 工业卡片批量保存高风险确认对话框 -->
    <HighRiskConfirmDialog
      :open="Boolean(cardSaveTarget)"
      :title="`确认保存：${cardSaveTarget?.card.title ?? ''}`"
      :target="`共 ${cardSaveTarget?.dirtyFields.length ?? 0} 项工艺参数变更`"
      current-state="当前参数已被修改待写入"
      impact="修改工艺基准与几何容差将实时生效并约束配方排布、越界阻断与安全边界校验。"
      requires-reason
      requires-reauthentication
      @close="cardSaveTarget = null"
      @confirm="submitCardSave"
    >
      <div class="dirty-summary-box">
        <p class="summary-desc">即将原子提交以下参数变更至 SQLite system_configs 业务表：</p>
        <ul class="dirty-list">
          <li v-for="f in cardSaveTarget?.dirtyFields ?? []" :key="f.code" class="dirty-item">
            <span class="dirty-name">{{ f.name }}</span>
            <span class="mono dirty-diff">
              <span class="val-old">{{ originalCardValues[f.code] ?? f.defaultValue }}</span>
              <span class="arrow">→</span>
              <strong class="val-new">{{ cardValues[f.code] ?? f.defaultValue }} {{ f.unit ?? '' }}</strong>
            </span>
          </li>
        </ul>
      </div>
    </HighRiskConfirmDialog>
  </div>
</template>

<style scoped>
.page-head {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: 12px;
}

.page-head h1 {
  margin: 0;
  font: 800 22px var(--dps-font-display);
}

.page-sub {
  margin: 4px 0 0;
  color: var(--dps-muted);
  font-size: 12px;
}

.page-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.inline-alert {
  margin-top: 10px;
  padding: 8px 10px;
  background: rgb(200 77 87 / 12%);
  border-left: 3px solid var(--dps-danger);
}

.inline-success {
  margin-top: 10px;
  padding: 8px 10px;
  color: var(--dps-success);
  background: color-mix(in srgb, var(--dps-success) 8%, transparent);
  border-left: 3px solid var(--dps-success);
}

.card {
  margin-top: 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

.card__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font: 700 11px var(--dps-font-mono);
  letter-spacing: 0.05em;
}

.filter-row {
  display: flex;
  gap: 6px;
  align-items: center;
}

.filter-input {
  min-height: 32px;
  padding: 5px 8px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  font-size: 11px;
}

.config-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
}

.config-table th,
.config-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--dps-border);
  text-align: left;
  vertical-align: top;
}

.config-table th {
  position: sticky;
  top: 0;
  z-index: 2;
  background: var(--dps-surface-2, #f7f4ed);
  color: var(--dps-muted);
  font-weight: 600;
  white-space: nowrap;
}

.remark-cell {
  max-width: 220px;
  color: var(--dps-muted);
  font-size: 11px;
}

.mono {
  font-family: var(--dps-font-mono);
}

.empty-state {
  padding: 16px;
  color: var(--dps-muted);
  text-align: center;
}

.action-cell {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
}

.settings-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(260px, 1fr));
  gap: 10px;
  padding: 12px;
}

.settings-card {
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.settings-card__title {
  padding: 8px 10px;
  border-bottom: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font: 700 11px var(--dps-font-mono);
}

.settings-card__body {
  display: grid;
  gap: 10px;
  padding: 10px;
}

.setting-field {
  display: grid;
  gap: 4px;
  color: var(--dps-muted);
  font-size: 11px;
}

.setting-field input {
  min-height: 32px;
  padding: 5px 8px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 3px;
  font-size: 11px;
}

.boundary-note {
  margin: 0;
  padding: 10px 12px;
  border-top: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font-size: 11px;
}

.dialog-field {
  display: grid;
  gap: 6px;
  margin: 0 14px 12px;
}

.dialog-field span {
  color: var(--dps-muted);
  font-size: 11px;
}

.dialog-field input {
  min-height: 38px;
  padding: 7px 9px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.table-responsive {
  width: 100%;
  max-height: 54vh;
  overflow: auto;
  -webkit-overflow-scrolling: touch;
}

/* 视图模式切片器 */
.view-switcher-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  margin-top: 14px;
  flex-wrap: wrap;
}

/* 核心工业卡片网格 */
.benchmark-cards-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(360px, 1fr));
  gap: 16px;
  margin-top: 14px;
}

.industrial-benchmark-card {
  display: flex;
  flex-direction: column;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
  box-shadow: var(--dps-shadow-sm, 0 1px 3px rgb(0 0 0 / 5%));
  transition:
    border-color 0.2s,
    box-shadow 0.2s;
}

.industrial-benchmark-card.card--dirty {
  border-color: var(--dps-primary);
  box-shadow: 0 0 0 1px color-mix(in srgb, var(--dps-primary) 30%, transparent);
}

.benchmark-card__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 12px 14px;
  background: color-mix(in srgb, var(--dps-surface-2) 60%, transparent);
  border-bottom: 1px solid var(--dps-border);
}

.benchmark-card__title-group {
  display: flex;
  align-items: center;
  gap: 10px;
}

.benchmark-card__icon {
  font-size: 20px;
  line-height: 1;
}

.benchmark-card__title {
  margin: 0;
  font: 700 13px var(--dps-font-display);
  color: var(--dps-text);
}

.benchmark-card__subtitle {
  display: block;
  font-size: 10px;
  color: var(--dps-muted);
  font-family: var(--dps-font-mono);
}

.benchmark-card__meta {
  display: flex;
  align-items: center;
  gap: 8px;
}

.dirty-badge {
  font-size: 11px;
  font-weight: 700;
  color: #d97706;
  background: color-mix(in srgb, #f59e0b 16%, transparent);
  padding: 2px 6px;
  border-radius: 3px;
  animation: pulse-dirty 2s infinite ease-in-out;
}

@keyframes pulse-dirty {
  0%,
  100% {
    opacity: 1;
  }

  50% {
    opacity: 0.6;
  }
}

.benchmark-card__tag {
  font-size: 11px;
  font-family: var(--dps-font-mono);
  color: var(--dps-muted);
  padding: 2px 6px;
  background: var(--dps-surface-3);
  border-radius: 3px;
}

.benchmark-card__body {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 14px;
  flex: 1;
}

.benchmark-field-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  padding-bottom: 8px;
  border-bottom: 1px dashed color-mix(in srgb, var(--dps-border) 60%, transparent);
}

.benchmark-field-row:last-child {
  border-bottom: none;
  padding-bottom: 0;
}

.field-meta {
  display: flex;
  flex-direction: column;
  gap: 2px;
  flex: 1;
}

.field-name {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-text);
  cursor: pointer;
}

.field-desc {
  font-size: 11px;
  color: var(--dps-muted);
  line-height: 1.3;
}

.field-ctrl {
  flex-shrink: 0;
  width: 140px;
}

.unit-input-wrap {
  display: flex;
  align-items: center;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  overflow: hidden;
  transition: border-color 0.15s;
}

.unit-input-wrap:focus-within {
  border-color: var(--dps-primary);
  box-shadow: 0 0 0 1px var(--dps-primary);
}

.industrial-input {
  width: 100%;
  min-height: 32px;
  padding: 4px 8px;
  background: transparent;
  border: none;
  font-size: 12px;
  color: var(--dps-text);
  text-align: right;
  outline: none;
}

.unit-addon {
  padding: 0 8px;
  background: var(--dps-surface-3);
  color: var(--dps-muted);
  font-size: 11px;
  font-family: var(--dps-font-mono);
  border-left: 1px solid var(--dps-border);
  line-height: 32px;
  user-select: none;
}

/* 工业触控开关 */
.tactile-switch {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  width: 100%;
  height: 32px;
  padding: 2px 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  cursor: pointer;
  transition: all 0.2s;
}

.tactile-switch:hover {
  border-color: var(--dps-border-strong);
}

.tactile-switch.active {
  background: color-mix(in srgb, var(--dps-primary) 12%, transparent);
  border-color: var(--dps-primary);
}

.switch-handle {
  width: 14px;
  height: 14px;
  border-radius: 50%;
  background: var(--dps-muted);
  transition: all 0.2s;
}

.tactile-switch.active .switch-handle {
  background: var(--dps-primary);
  box-shadow: 0 0 6px var(--dps-primary);
}

.switch-label {
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-text);
}

.benchmark-card__foot {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 8px;
  padding: 10px 14px;
  background: color-mix(in srgb, var(--dps-surface-2) 40%, transparent);
  border-top: 1px solid var(--dps-border);
}

/* 变更差分确认展示 */
.dirty-summary-box {
  padding: 10px 14px;
}

.summary-desc {
  margin: 0 0 10px;
  font-size: 12px;
  color: var(--dps-text);
}

.dirty-list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.dirty-item {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 6px 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  font-size: 12px;
}

.dirty-name {
  font-weight: 600;
  color: var(--dps-text);
}

.dirty-diff {
  display: flex;
  align-items: center;
  gap: 6px;
}

.val-old {
  color: var(--dps-muted);
  text-decoration: line-through;
}

.arrow {
  color: var(--dps-muted);
}

.val-new {
  color: var(--dps-success);
}

.pager {
  padding: 8px 12px;
  border-top: 1px solid var(--dps-border);
}
</style>
