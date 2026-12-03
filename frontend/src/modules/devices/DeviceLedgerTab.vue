<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ApplicationError } from '@/api/http-client'
import type { DeviceLedgerPageRequest } from '@/api/query-client'
import { useServices } from '@/app/use-services'
import type { CommandStatus } from '@/contracts/commands'
import DataTable from '@/components/DataTable.vue'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type {
  DeviceLedgerItem,
  DeviceLedgerPageResponse,
  DeviceLedgerSavePayload,
  DeviceProfileTemplate,
} from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useDeviceHealthStore } from '@/stores/device-health.store'
import DeviceDetailDrawer from './DeviceDetailDrawer.vue'
import DeviceEditorDialog from './DeviceEditorDialog.vue'

const DEVICE_ERROR_MESSAGES: Record<string, string> = {
  DeviceIdRequired: '设备编号不能为空。',
  DeviceNameRequired: '设备名称不能为空。',
  DeviceTypeRequired: '请选择有效的设备分类。',
  InvalidDeviceType: '所选设备分类不存在或已被停用。',
  DeviceProfileRequired: '请选择设备描述模板。',
  DeviceProtocolRequired: '通信协议不能为空。',
  InvalidDeviceProtocol: '不支持的通信协议。',
  InvalidConnectionProfile: '通信连接配置格式错误。',
  DeviceEndpointNotConfigured: '连接地址未配置或使用了现场占位地址，启用前必须配置真实有效地址。',
  EndpointProtocolMismatch: 'OPC UA 终结点协议头必须为 opc.tcp://。',
  OpcUaEndpointHostMismatch: 'OPC UA 终结点主机与配置的主机 IP/域名不一致。',
  OpcUaEndpointPortMismatch: 'OPC UA 终结点端口与配置的端口号不一致。',
  DeviceActivationInProgress: '该设备当前正处于激活生效处理流程中，请勿重复提交。',
  DeviceBindingCompilationFailed: '底层通信绑定校验失败，请核查点位与操作映射配置。',
  DeviceVersionConflict: '设备台账已被其他操作员修改，请刷新列表后重试。',
  ExpectedVersionRequired: '缺少并发校验版本信息，请刷新重试。',
  DeviceCreateVersionNotAllowed: '新建设备时无需传递预期版本。',
  DictItemReferencedByDevice: '存在关联该设备分类的设备台账，禁止删除字典项。',
  DeviceNotFound: '未找到指定的目标设备。',
  CandidateRuntimeProbeTimeout:
    '设备通信沙箱探测超时。存在未就绪的设备连接，请核查对应硬件供电与网络；若现场暂未接入该设备，请在台账中将其设为停用（取消勾选“启用此设备连接”）后再执行激活。',
  ConnectionEndpointMismatch: '终结点地址与配置的主机端口不匹配。',
  CandidateCompileFailed: '候选设备通信点位编译失败，请核查点位配置。',
  CandidateProbeFailed: '候选设备运行时探测失败。',
  CandidateUnavailable: '候选设备配置快照不可用，请重新保存草稿后激活。',
}

type DeviceRow = DeviceLedgerItem & {
  typeDisplay?: unknown
  qualityDisplay?: unknown
  activationDisplay?: unknown
  actions?: unknown
}

const route = typeof useRoute === 'function' ? useRoute() : undefined
const router = typeof useRouter === 'function' ? useRouter() : undefined
const services = useServices()
const runtime = useRuntimeStore()
const healthStore = useDeviceHealthStore()

const rows = ref<DeviceRow[]>([])
const profiles = ref<DeviceProfileTemplate[]>([])
const loading = ref(false)
const error = ref<string | null>(null)
const page = ref(1)
const pageSize = ref(20)
const total = ref(0)
const search = ref('')
const enabledFilter = ref<'' | 'true' | 'false'>('')
const deviceTypeFilter = ref('')
const protocolFilter = ref('')
const activationFilter = ref<'' | 'active' | 'pendingDraft' | 'unactivated' | 'activating'>('')

const editorOpen = ref(false)
const selectedDevice = ref<DeviceLedgerItem | null>(null)
const saving = ref(false)
const saveError = ref<string | null>(null)

const detailDrawerOpen = ref(false)
const selectedDetailDevice = ref<DeviceLedgerItem | null>(null)

const activateDialogOpen = ref(false)
const deviceToActivate = ref<DeviceLedgerItem | null>(null)
const activating = ref(false)
const activateError = ref<string | null>(null)

let requestGeneration = 0

// 全局统计卡片指标（独立于单页分页，防止指标失真）
const globalMetrics = ref({
  enabledCount: 0,
  activeCount: 0,
  draftCount: 0,
})

const enabledCount = computed(() =>
  total.value <= pageSize.value
    ? rows.value.filter((d) => d.enabled).length
    : globalMetrics.value.enabledCount,
)
const activeCount = computed(() =>
  total.value <= pageSize.value
    ? rows.value.filter((d) => d.activeRevision !== null).length
    : globalMetrics.value.activeCount,
)
const draftCount = computed(() =>
  total.value <= pageSize.value
    ? rows.value.filter((d) => d.activeRevision === null || d.activeRevision !== d.revision).length
    : globalMetrics.value.draftCount,
)

const emit = defineEmits<{
  'view-subscription': [deviceId: string]
}>()

const columns: { key: Extract<keyof DeviceRow, string>; label: string }[] = [
  { key: 'deviceId', label: '设备编号' },
  { key: 'name', label: '设备名称' },
  { key: 'typeDisplay', label: '分类' },
  { key: 'protocol', label: '通信协议' },
  { key: 'enabled', label: '启用状态' },
  { key: 'criticality', label: '关键度' },
  { key: 'qualityDisplay', label: '运行质量' },
  { key: 'observationSummary', label: '采集摘要' },
  { key: 'activationDisplay', label: '配置生效状态' },
  { key: 'actions', label: '操作' },
]

onMounted(async () => {
  if (typeof route?.query.search === 'string' && route.query.search) {
    search.value = route.query.search
  }
  await loadProfiles()
  await load()
  void healthStore.poll(services.query).catch(() => {})
})

async function loadProfiles(): Promise<void> {
  try {
    const res = await services.query.deviceProfiles()
    profiles.value = res.profiles
  } catch {
    // 忽略预加载错误
  }
}

function matchActivationFilter(d: DeviceLedgerItem, filter: string): boolean {
  if (filter === 'active') {
    return (
      d.activeRevision !== null &&
      d.activeRevision === d.revision &&
      (!d.activationPhase || d.activationPhase === 'None')
    )
  }
  if (filter === 'pendingDraft') {
    return d.activeRevision !== null && d.activeRevision !== d.revision
  }
  if (filter === 'unactivated') {
    return d.activeRevision === null
  }
  if (filter === 'activating') {
    return Boolean(d.activationPhase && d.activationPhase !== 'None')
  }
  return true
}

async function fetchAllMatchingDevices(
  baseParams: Omit<DeviceLedgerPageRequest, 'page' | 'pageSize'>,
): Promise<DeviceLedgerItem[]> {
  const firstPage = await services.query.deviceLedger({
    ...baseParams,
    page: 1,
    pageSize: 200,
  })
  let allItems = [...firstPage.items]
  if (firstPage.total > 200) {
    const totalPages = Math.ceil(firstPage.total / 200)
    const promises: Promise<DeviceLedgerPageResponse>[] = []
    for (let p = 2; p <= totalPages; p++) {
      promises.push(services.query.deviceLedger({ ...baseParams, page: p, pageSize: 200 }))
    }
    const restPages = await Promise.all(promises)
    for (const pageRes of restPages) {
      allItems = allItems.concat(pageRes.items)
    }
  }
  return allItems
}

async function load(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  error.value = null
  try {
    const baseParams: Omit<DeviceLedgerPageRequest, 'page' | 'pageSize'> = {
      search: search.value,
    }
    if (enabledFilter.value === 'true') {
      baseParams.enabled = true
    } else if (enabledFilter.value === 'false') {
      baseParams.enabled = false
    }
    if (deviceTypeFilter.value) {
      baseParams.deviceType = deviceTypeFilter.value
    }
    if (protocolFilter.value) {
      baseParams.protocol = protocolFilter.value
    }

    if (activationFilter.value) {
      // 存在配置状态筛选：必须在分页前完成筛选，确保结果和总数精确一致
      const allItems = await fetchAllMatchingDevices(baseParams)
      if (generation !== requestGeneration) return

      const filteredItems = allItems.filter((d) => matchActivationFilter(d, activationFilter.value))
      total.value = filteredItems.length
      const start = (page.value - 1) * pageSize.value
      rows.value = filteredItems.slice(start, start + pageSize.value)
    } else {
      // 无配置状态筛选：直接按服务端分页
      const queryParams: DeviceLedgerPageRequest = {
        ...baseParams,
        page: page.value,
        pageSize: pageSize.value,
      }
      const result = await services.query.deviceLedger(queryParams)
      if (generation !== requestGeneration) return

      rows.value = result.items
      total.value = result.total
    }

    void refreshMetrics()
  } catch (cause) {
    if (generation !== requestGeneration) return
    error.value = localizeError(cause)
  } finally {
    if (generation === requestGeneration) loading.value = false
  }
}

async function refreshMetrics(): Promise<void> {
  try {
    const items = await fetchAllMatchingDevices({})
    globalMetrics.value = {
      enabledCount: items.filter((d) => d.enabled).length,
      activeCount: items.filter((d) => d.activeRevision !== null).length,
      draftCount: items.filter((d) => d.activeRevision === null || d.activeRevision !== d.revision).length,
    }
  } catch {
    // 忽略异常，降级为当前页
  }
}

function handleSearch(): void {
  page.value = 1
  void load()
}

function openCreate(): void {
  selectedDevice.value = null
  saveError.value = null
  editorOpen.value = true
}

function openEdit(device: DeviceLedgerItem): void {
  selectedDevice.value = device
  saveError.value = null
  editorOpen.value = true
}

async function reconcile(commandId: string, maxAttempts = 180): Promise<CommandStatus> {
  for (let attempt = 0; attempt < maxAttempts; attempt += 1) {
    const current = await services.commands.get(commandId)
    if (['Completed', 'Rejected', 'Failed', 'TimedOut', 'Cancelled', 'Unknown'].includes(current.state)) {
      return current
    }
    await new Promise((resolve) => window.setTimeout(resolve, 200))
  }
  throw new Error('命令执行等待超时，请稍后刷新查看。')
}

function syncSelectedDetailDevice(): void {
  if (selectedDetailDevice.value) {
    const updated = rows.value.find((d: DeviceRow) => d.deviceId === selectedDetailDevice.value?.deviceId)
    if (updated) {
      selectedDetailDevice.value = updated
    }
  }
}

function formatTerminalError(code: string, detail: string | null): string {
  if (DEVICE_ERROR_MESSAGES[code]) {
    if (detail && detail.includes('未就绪设备:')) {
      const extra = detail.substring(detail.indexOf('(未就绪设备:'))
      return `${DEVICE_ERROR_MESSAGES[code]} ${extra}`
    }
    return DEVICE_ERROR_MESSAGES[code]
  }
  return detail ? `${code}: ${detail}` : code
}

async function handleSaveDraft(data: { payload: DeviceLedgerSavePayload; reason: string }): Promise<void> {
  saving.value = true
  saveError.value = null
  try {
    await services.auth.refreshAntiforgery()
    const commandId = createUuid()
    const requestPayload = {
      commandId,
      payload: data.payload,
      reason: data.reason,
      clientTimestamp: new Date().toISOString(),
      ...(selectedDevice.value ? { expectedVersion: selectedDevice.value.revision } : {}),
    }

    await services.commands.submit('Device.LedgerSave', requestPayload, { targetStateEvidence: true })
    const terminal = await reconcile(commandId)
    if (terminal.state !== 'Completed') {
      saveError.value = formatTerminalError(terminal.failureCode || terminal.state, terminal.failureDetail)
      return
    }

    editorOpen.value = false
    await load()
    syncSelectedDetailDevice()
  } catch (cause) {
    saveError.value = localizeError(cause)
  } finally {
    saving.value = false
  }
}

function openActivate(device: DeviceLedgerItem): void {
  deviceToActivate.value = device
  activateError.value = null
  activateDialogOpen.value = true
}

async function handleConfirmActivate(reasonText: string): Promise<void> {
  if (!deviceToActivate.value) return
  activating.value = true
  activateError.value = null
  try {
    await services.auth.refreshAntiforgery()
    const commandId = createUuid()
    await services.commands.submit(
      'Device.LedgerActivate',
      {
        commandId,
        payload: { deviceId: deviceToActivate.value.deviceId },
        reason: reasonText || `激活设备 ${deviceToActivate.value.deviceId} 新配置`,
        expectedVersion: deviceToActivate.value.revision,
        clientTimestamp: new Date().toISOString(),
      },
      { targetStateEvidence: true },
    )

    const terminal = await reconcile(commandId)
    if (terminal.state !== 'Completed') {
      activateError.value = formatTerminalError(
        terminal.failureCode || terminal.state,
        terminal.failureDetail,
      )
      return
    }

    activateDialogOpen.value = false
    await load()
    syncSelectedDetailDevice()
  } catch (cause) {
    activateError.value = localizeError(cause)
  } finally {
    activating.value = false
  }
}

function localizeError(cause: unknown): string {
  if (cause instanceof ApplicationError) {
    const code = cause.problem.code
    const detail = cause.problem.detail || cause.problem.title
    if (code && DEVICE_ERROR_MESSAGES[code]) {
      if (detail && detail.includes('未就绪设备:')) {
        const extra = detail.substring(detail.indexOf('(未就绪设备:'))
        return `${DEVICE_ERROR_MESSAGES[code]} ${extra}`
      }
      return DEVICE_ERROR_MESSAGES[code]
    }
    return detail || '操作执行失败。'
  }
  if (cause instanceof Error) {
    return cause.message
  }
  return '发生未知异常，请重试。'
}

function formatDeviceType(type: string): string {
  const map: Record<string, string> = {
    Robot: '码垛机器人',
    Conveyor: '输送线',
    Camera: '条码相机',
    Scale: '称重机',
    Plc: 'PLC控制器',
  }
  return map[type] ?? type
}

function openDetail(device: DeviceLedgerItem): void {
  selectedDetailDevice.value = device
  detailDrawerOpen.value = true
}

function navigateToDiagnostics(deviceId: string): void {
  if (router) {
    void router.push({ path: '/diagnostics', query: { deviceId } })
  }
}

function getRuntimeDevice(deviceId: string) {
  return runtime.snapshot?.devices.find((d) => d.deviceId === deviceId) ?? null
}

function getEndpointNotice(device: DeviceLedgerItem | null): string {
  if (!device) return '未配置'
  try {
    const conn = JSON.parse(device.connectionProfile || '{}') as Record<string, unknown>
    const endpointUrl = typeof conn.endpointUrl === 'string' ? conn.endpointUrl : null
    const host = typeof conn.host === 'string' ? conn.host : '127.0.0.1'
    const port = typeof conn.port === 'number' || typeof conn.port === 'string' ? String(conn.port) : '4840'
    return endpointUrl || `${host}:${port}`
  } catch {
    return '配置解析异常'
  }
}
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>设备台账与通信管理</h1>
        <p>统一管理现场设备主数据、通信协议与配置草稿，提供受控确定性激活与通信状态看板。</p>
      </div>
      <div class="page-actions">
        <RouterLink class="page-link" to="/diagnostics">设备诊断</RouterLink>
        <RouterLink class="page-link" to="/observability">通信观测</RouterLink>
        <IndustrialButton tone="primary" @click="openCreate">新建设备</IndustrialButton>
      </div>
    </header>

    <!-- 顶部核心指标 -->
    <section class="grid kpis-bar">
      <article class="card kpi">
        <div class="kpi__label">设备总数</div>
        <div class="kpi__value">{{ total }}</div>
        <span class="kpi__unit">台</span>
      </article>
      <article class="card kpi">
        <div class="kpi__label">已启用通信</div>
        <div class="kpi__value">{{ enabledCount }}</div>
        <span class="kpi__unit">台启用</span>
      </article>
      <article class="card kpi">
        <div class="kpi__label">配置已生效</div>
        <div class="kpi__value">{{ activeCount }}</div>
        <span class="kpi__unit">台运行</span>
      </article>
      <article class="card kpi">
        <div class="kpi__label">存在待生效草稿</div>
        <div class="kpi__value">{{ draftCount }}</div>
        <span class="kpi__unit">项变更</span>
      </article>
    </section>

    <!-- 检索与工具栏 -->
    <section class="card filter-bar">
      <div class="filter-controls">
        <input
          v-model="search"
          type="search"
          name="device_search_filter"
          autocomplete="off"
          autocorrect="off"
          autocapitalize="off"
          spellcheck="false"
          role="searchbox"
          class="dps-input search-input"
          placeholder="搜索设备编号或名称…"
          @keyup.enter="handleSearch"
        />
        <select v-model="deviceTypeFilter" class="dps-select" @change="handleSearch">
          <option value="">全部设备分类</option>
          <option value="Robot">码垛机器人</option>
          <option value="Conveyor">输送线系统</option>
          <option value="Camera">工业条码相机</option>
          <option value="BarcodeScanner">条码扫码器</option>
          <option value="Scale">在线称重机</option>
          <option value="Plc">PLC控制器</option>
        </select>
        <select v-model="protocolFilter" class="dps-select" @change="handleSearch">
          <option value="">全部通信协议</option>
          <option value="OpcUa">OPC UA 工业协议</option>
          <option value="CustomTcp">自定义 TCP 协议</option>
          <option value="ModbusTcp">Modbus TCP 协议</option>
        </select>
        <select v-model="activationFilter" class="dps-select" @change="handleSearch">
          <option value="">全部配置状态</option>
          <option value="active">已生效运行</option>
          <option value="pendingDraft">包含新草稿待生效</option>
          <option value="unactivated">草稿未激活</option>
          <option value="activating">激活处理中</option>
        </select>
        <select v-model="enabledFilter" class="dps-select" @change="handleSearch">
          <option value="">全部启用状态</option>
          <option value="true">仅启用</option>
          <option value="false">仅停用</option>
        </select>
        <IndustrialButton :busy="loading" @click="handleSearch">查询</IndustrialButton>
      </div>
    </section>

    <article v-if="error" class="card empty-state" role="alert">
      <div>
        <StatusTag tone="danger" label="查询失败" />
        <p>{{ error }}</p>
        <IndustrialButton @click="load">重试</IndustrialButton>
      </div>
    </article>

    <article v-else-if="loading && rows.length === 0" class="card empty-state">正在读取设备台账数据…</article>

    <article v-else-if="rows.length === 0" class="card empty-state">未查询到匹配的设备台账记录。</article>

    <section v-else class="card table-card">
      <DataTable :columns="columns" :rows="rows" row-key="deviceId">
        <template #cell-typeDisplay="{ row }">
          <span>{{ formatDeviceType(row.deviceType) }}</span>
        </template>

        <template #cell-enabled="{ row }">
          <StatusTag :tone="row.enabled ? 'success' : 'neutral'" :label="row.enabled ? '已启用' : '已停用'" />
        </template>

        <template #cell-criticality="{ row }">
          <StatusTag
            :tone="row.criticality === 'Critical' ? 'danger' : 'neutral'"
            :label="row.criticality === 'Critical' ? '核心关键' : '普通设备'"
          />
        </template>

        <template #cell-qualityDisplay="{ row }">
          <span v-if="!row.enabled" class="text-muted">已停用</span>
          <template v-else>
            <span v-if="getRuntimeDevice(row.deviceId)">
              <StatusTag
                :tone="getRuntimeDevice(row.deviceId)?.quality === 'Good' ? 'success' : 'danger'"
                :label="getRuntimeDevice(row.deviceId)?.quality === 'Good' ? '通信良好' : '通信异常'"
              />
            </span>
            <span v-else class="text-muted">未启动</span>
          </template>
        </template>

        <template #cell-observationSummary="{ row }">
          <span :class="{ 'text-muted': row.protocol !== 'OpcUa' }">
            {{ row.observationSummary || (row.protocol === 'OpcUa' ? '暂无数据' : '不适用') }}
          </span>
        </template>

        <template #cell-activationDisplay="{ row }">
          <StatusTag
            v-if="row.activationPhase && row.activationPhase !== 'None'"
            tone="warning"
            label="激活处理中"
          />
          <StatusTag v-else-if="row.activeRevision === null" tone="warning" label="草稿未激活" />
          <StatusTag v-else-if="row.activeRevision !== row.revision" tone="info" label="有新草稿待生效" />
          <StatusTag v-else tone="success" label="已生效运行" />
        </template>

        <template #cell-actions="{ row }">
          <div class="row-actions">
            <IndustrialButton
              :disabled="row.protocol !== 'OpcUa'"
              :title="
                row.protocol !== 'OpcUa' ? '非 OPC UA 设备不适用订阅管理' : '前往订阅管理查看此设备点位采集'
              "
              @click="emit('view-subscription', row.deviceId)"
            >
              查看订阅
            </IndustrialButton>
            <IndustrialButton @click="openDetail(row)">查看配置</IndustrialButton>
            <IndustrialButton @click="navigateToDiagnostics(row.deviceId)">工程诊断</IndustrialButton>
            <IndustrialButton @click="openEdit(row)">编辑草稿</IndustrialButton>
            <IndustrialButton
              v-if="row.activeRevision !== row.revision || row.activeRevision === null"
              tone="primary"
              @click="openActivate(row)"
            >
              生效激活
            </IndustrialButton>
          </div>
        </template>
      </DataTable>
      <footer class="pager">
        <IndustrialPagination
          :page="page"
          :page-size="pageSize"
          :total="total"
          :loading="loading"
          size="compact"
          :show-page-size="true"
          @update:page="
            (p) => {
              page = p
              void load()
            }
          "
          @update:page-size="
            (s) => {
              pageSize = s
              page = 1
              void load()
            }
          "
        />
      </footer>
    </section>

    <!-- 设备配置详情抽屉 -->
    <DeviceDetailDrawer
      :open="detailDrawerOpen"
      :device="selectedDetailDevice"
      :profiles="profiles"
      @close="detailDrawerOpen = false"
      @edit="openEdit"
      @activate="openActivate"
      @diagnose="navigateToDiagnostics"
    />

    <!-- 设备编辑弹窗 -->
    <DeviceEditorDialog
      :open="editorOpen"
      :device="selectedDevice"
      :profiles="profiles"
      :saving="saving"
      :error="saveError"
      @close="editorOpen = false"
      @save="handleSaveDraft"
    />

    <!-- 高风险激活确认弹窗 -->
    <HighRiskConfirmDialog
      v-if="activateDialogOpen && deviceToActivate"
      :open="activateDialogOpen"
      title="确认激活设备配置"
      :target="`设备 [${deviceToActivate.deviceId}] ${deviceToActivate.name}`"
      current-state="当前配置待切换"
      impact="激活新配置将建立新的通信通道并重新发布运行图。切换期间相关业务将短暂挂起，若为生产 Modbus 且未签署点表将被阻断。"
      :requires-reason="true"
      default-reason="激活设备新配置"
      :requires-reauthentication="true"
      :external-busy="activating"
      :external-busy-text="`正在连接 ${getEndpointNotice(deviceToActivate)} 并执行全图沙箱探测，请耐心等待（最长约 30 秒）…`"
      :external-error="activateError"
      @close="activateDialogOpen = false"
      @confirm="handleConfirmActivate"
    >
      <div v-if="deviceToActivate" class="activation-endpoint-notice">
        <span class="notice-label">目标通信端点：</span>
        <code>{{ getEndpointNotice(deviceToActivate) }}</code>
        <p class="notice-tip">
          点击确认提交后，系统将自动发起沙箱连通性探测。若设备未开机或端口错误，系统将在约 30
          秒超时后安全拦截并在此呈现详细阻断原因。
        </p>
      </div>
    </HighRiskConfirmDialog>
  </div>
</template>

<style scoped>
.page {
  box-sizing: border-box;
  height: 100%;
  min-height: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.page-link {
  min-height: 36px;
  display: inline-flex;
  align-items: center;
  padding: 0 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  color: inherit;
  text-decoration: none;
}

.page-link:hover {
  background: var(--dps-surface-2);
}

.kpis-bar {
  grid-template-columns: repeat(4, 1fr);
  margin-bottom: 12px;
}

.filter-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 10px 14px;
  margin-bottom: 12px;
}

.filter-controls {
  display: flex;
  align-items: center;
  gap: 10px;
}

.search-input {
  width: 240px;
}

.dps-input,
.dps-select {
  height: 34px;
  padding: 0 10px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  color: inherit;
  font: inherit;
}

.pager {
  flex-shrink: 0;
  padding: 8px 12px;
  border-top: 1px solid var(--dps-border);
}

.table-card {
  flex: 1;
  min-height: 220px;
  display: flex;
  flex-direction: column;
  padding: 0;
  overflow: hidden;
}

/* stylelint-disable-next-line selector-pseudo-class-no-unknown */
.table-card :deep(.data-table-region) {
  flex: 1;
  min-height: 0;
  max-height: none;
}

.row-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.text-muted {
  color: var(--dps-muted);
  font-size: 12px;
}

.activation-endpoint-notice {
  margin: 0 14px 12px;
  padding: 10px 12px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  font-size: 12px;
}

.activation-endpoint-notice code {
  display: inline-block;
  margin-left: 6px;
  padding: 2px 6px;
  background: color-mix(in srgb, var(--dps-primary) 8%, transparent);
  border-radius: 3px;
  font-family: var(--dps-font-mono, monospace);
  font-weight: 600;
  color: var(--dps-primary);
}

.activation-endpoint-notice .notice-tip {
  margin: 6px 0 0;
  color: var(--dps-muted);
  font-size: 11px;
  line-height: 1.4;
}
</style>
