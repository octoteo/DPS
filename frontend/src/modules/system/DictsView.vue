<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useSafeI18n, type SupportedLocale } from '@/i18n'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import DictTag from '@/components/DictTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { DictDataResponse, DictSnapshotResponse, DictTypeResponse } from '@/contracts/production'
import {
  formatCommandErrorInfo,
  formatQueryErrorInfo,
  toSupportedLocale,
  type CommandErrorInfo,
  type QueryErrorInfo,
} from '@/utils/formatters'
import { useCommandGate } from '@/security/use-command-gate'
import { useDictStore } from '@/stores/dict.store'

const services = useServices()
const { t, locale } = useSafeI18n()
const currentLocale = computed<SupportedLocale>(() => toSupportedLocale(locale.value))
const dictStore = useDictStore()

// 状态定义
const dictTypes = ref<DictTypeResponse[]>([])
const selectedTypeCode = ref<string | null>(null)
const currentSnapshot = computed<DictSnapshotResponse | null>(() => {
  if (!selectedTypeCode.value) return null
  return dictStore.getSnapshot(selectedTypeCode.value) ?? null
})
const loadingTypes = ref(false)
const loadingSnapshot = ref(false)
const submitting = ref(false)

// 过滤搜索
const typeSearch = ref('')
const dataSearch = ref('')

// 错误与命令追踪
const rawCommandError = ref<CommandErrorInfo | null>(null)
const rawQueryError = ref<QueryErrorInfo | null>(null)
const commandError = computed(() => formatCommandErrorInfo(rawCommandError.value, currentLocale.value))
const queryError = computed(() => formatQueryErrorInfo(rawQueryError.value, currentLocale.value, t))
const errorMessage = computed(() => commandError.value ?? queryError.value)
const command = ref<CommandStatus | null>(null)

// 门禁检查（使用严格与契约对齐的命令字）
const typeSaveGate = useCommandGate('DictType.Save', { targetStateEvidence: true })
const typeDeleteGate = useCommandGate('DictType.Delete', { targetStateEvidence: true })
const dataSaveGate = useCommandGate('DictData.Save', { targetStateEvidence: true })
const dataDeleteGate = useCommandGate('DictData.Delete', { targetStateEvidence: true })

let typesGeneration = 0
let snapshotGeneration = 0
let commandGeneration = 0

// 对话框状态
const typeDialog = reactive({
  open: false,
  isEdit: false,
  version: 1,
  typeInstanceId: '',
  form: {
    code: '',
    name: '',
    isClosed: false,
    orderNo: 10,
    remark: '',
  },
})

const dataDialog = reactive({
  open: false,
  isEdit: false,
  targetId: '',
  version: 1,
  form: {
    value: '',
    label: '',
    orderNo: 10,
    isEnabled: true,
    remark: '',
  },
})

interface DeleteConfirmState {
  open: boolean
  mode: 'type' | 'data'
  title: string
  target: string
  currentState: string
  impact: string
  targetTypeCode: string
  targetTypeInstanceId: string
  targetTypeVersion: number
  targetItemId: string
  targetItemVersion: number
  targetItemLabel: string
  targetItemValue: string
  defaultReason: string
}

const deleteConfirm = reactive<DeleteConfirmState>({
  open: false,
  mode: 'type',
  title: '',
  target: '',
  currentState: '',
  impact: '',
  targetTypeCode: '',
  targetTypeInstanceId: '',
  targetTypeVersion: 1,
  targetItemId: '',
  targetItemVersion: 1,
  targetItemLabel: '',
  targetItemValue: '',
  defaultReason: '',
})

// 计算属性
const filteredTypes = computed(() => {
  const kw = typeSearch.value.trim().toLowerCase()
  if (!kw) return dictTypes.value
  return dictTypes.value.filter((t) => t.code.toLowerCase().includes(kw) || t.name.toLowerCase().includes(kw))
})

const selectedType = computed<DictTypeResponse | null>(() => {
  if (!selectedTypeCode.value) return null
  return dictTypes.value.find((t) => t.code === selectedTypeCode.value) ?? null
})

const dataPage = ref(1)
const dataPageSize = ref(20)
const pagedItems = computed(() => {
  const start = (dataPage.value - 1) * dataPageSize.value
  return filteredItems.value.slice(start, start + dataPageSize.value)
})

const filteredItems = computed<DictDataResponse[]>(() => {
  if (!currentSnapshot.value) return []
  const kw = dataSearch.value.trim().toLowerCase()
  if (!kw) return currentSnapshot.value.items
  return currentSnapshot.value.items.filter(
    (item) => item.value.toLowerCase().includes(kw) || item.label.toLowerCase().includes(kw),
  )
})

onMounted(() => {
  void initialize()
})

onBeforeUnmount(() => {
  typesGeneration += 1
  snapshotGeneration += 1
  commandGeneration += 1
})

watch(selectedTypeCode, (nextCode) => {
  if (nextCode) {
    void loadSnapshot(nextCode)
  }
})

async function initialize(): Promise<void> {
  loadingTypes.value = true
  try {
    await loadTypes()
    if (dictTypes.value.length > 0 && !selectedTypeCode.value) {
      selectedTypeCode.value = dictTypes.value[0]?.code ?? null
    }
  } finally {
    loadingTypes.value = false
  }
}

async function loadTypes(): Promise<void> {
  const gen = ++typesGeneration
  try {
    const res = await services.query.dictTypes()
    if (gen !== typesGeneration) return
    dictTypes.value = res.items
    rawQueryError.value = null
  } catch {
    if (gen === typesGeneration) {
      rawQueryError.value = { key: 'system.queryFailed' }
    }
  }
}

async function loadSnapshot(typeCode: string): Promise<void> {
  const gen = ++snapshotGeneration
  loadingSnapshot.value = true
  try {
    const snapshot = await dictStore.loadSnapshot(typeCode, { force: true, port: services.query })
    if (snapshot && gen === snapshotGeneration) {
      const typeItem = dictTypes.value.find((t) => t.code === typeCode)
      if (typeItem && snapshot.typeVersion > typeItem.version) {
        typeItem.version = snapshot.typeVersion
      }
    }
  } catch {
    if (gen === snapshotGeneration) {
      rawQueryError.value = { key: 'system.queryFailed' }
    }
  } finally {
    if (gen === snapshotGeneration) {
      loadingSnapshot.value = false
    }
  }
}

// 字典类型操作
function openCreateType(): void {
  typeDialog.open = true
  typeDialog.isEdit = false
  typeDialog.version = 1
  typeDialog.typeInstanceId = ''
  typeDialog.form.code = ''
  typeDialog.form.name = ''
  typeDialog.form.isClosed = false
  typeDialog.form.orderNo = (dictTypes.value.length + 1) * 10
  typeDialog.form.remark = ''
}

async function openEditType(type: DictTypeResponse): Promise<void> {
  try {
    await loadTypes()
  } catch {
    // 静默降级使用现有
  }
  const freshType = dictTypes.value.find((t) => t.code === type.code) ?? type
  const snapshot = dictStore.snapshots[type.code]
  const effectiveVersion = Math.max(type.version, freshType.version, snapshot?.typeVersion ?? 0)

  typeDialog.open = true
  typeDialog.isEdit = true
  typeDialog.version = effectiveVersion
  typeDialog.typeInstanceId = freshType.typeInstanceId
  typeDialog.form.code = freshType.code
  typeDialog.form.name = freshType.name
  typeDialog.form.isClosed = freshType.isClosed
  typeDialog.form.orderNo = freshType.orderNo
  typeDialog.form.remark = freshType.remark ?? ''
}

async function submitTypeForm(): Promise<void> {
  const isEdit = typeDialog.isEdit
  const payload = {
    code: typeDialog.form.code.trim(),
    name: typeDialog.form.name.trim(),
    isClosed: typeDialog.form.isClosed,
    orderNo: typeDialog.form.orderNo,
    remark: typeDialog.form.remark.trim() || null,
    typeInstanceId: isEdit ? typeDialog.typeInstanceId : null,
  }
  typeDialog.open = false

  await runCommand(
    'DictType.Save',
    payload,
    {
      reason: isEdit ? `更新字典类型 [${payload.code}]` : `创建字典类型 [${payload.code}]`,
      ...(isEdit ? { expectedVersion: typeDialog.version } : {}),
    },
    async () => {
      await loadTypes()
      if (selectedTypeCode.value === payload.code) {
        await loadSnapshot(payload.code)
      } else {
        selectedTypeCode.value = payload.code
      }
    },
  )
}

async function promptDeleteType(type: DictTypeResponse): Promise<void> {
  if (type.isSystem) return
  try {
    await loadTypes()
  } catch {
    // 静默降级使用现有
  }
  const freshType = dictTypes.value.find((t) => t.code === type.code) ?? type
  const snapshot = dictStore.snapshots[type.code]
  const effectiveVersion = Math.max(type.version, freshType.version, snapshot?.typeVersion ?? 0)

  deleteConfirm.mode = 'type'
  deleteConfirm.title = '删除字典类型'
  deleteConfirm.target = `字典类型【${freshType.name} (${freshType.code})】`
  deleteConfirm.currentState = freshType.isClosed ? '封闭枚举类型' : '开放字典类型'
  deleteConfirm.impact = '将永久物理删除该字典类型及其包含的所有明细项，不可恢复'
  deleteConfirm.targetTypeCode = freshType.code
  deleteConfirm.targetTypeInstanceId = freshType.typeInstanceId
  deleteConfirm.targetTypeVersion = effectiveVersion
  deleteConfirm.defaultReason = `删除字典类型 [${freshType.code}]`
  deleteConfirm.open = true
}

// 字典明细操作
function openCreateData(): void {
  if (!selectedType.value || selectedType.value.isClosed) return
  dataDialog.open = true
  dataDialog.isEdit = false
  dataDialog.targetId = ''
  dataDialog.version = 1
  dataDialog.form.value = ''
  dataDialog.form.label = ''
  dataDialog.form.orderNo = (currentSnapshot.value?.items.length ?? 0) * 10 + 10
  dataDialog.form.isEnabled = true
  dataDialog.form.remark = ''
}

function openEditData(item: DictDataResponse): void {
  dataDialog.open = true
  dataDialog.isEdit = true
  dataDialog.targetId = item.id
  dataDialog.version = item.version
  dataDialog.form.value = item.value
  dataDialog.form.label = item.label
  dataDialog.form.orderNo = item.orderNo
  dataDialog.form.isEnabled = item.isEnabled
  dataDialog.form.remark = item.remark ?? ''
}

async function refreshAfterDataChange(typeCode: string): Promise<void> {
  await Promise.all([loadSnapshot(typeCode), loadTypes()])
}

async function submitDataForm(): Promise<void> {
  if (!selectedType.value) return
  const isEdit = dataDialog.isEdit
  const payload = {
    id: isEdit ? dataDialog.targetId : null,
    typeCode: selectedType.value.code,
    typeInstanceId: selectedType.value.typeInstanceId,
    label: dataDialog.form.label.trim(),
    value: dataDialog.form.value.trim(),
    isEnabled: dataDialog.form.isEnabled,
    orderNo: dataDialog.form.orderNo,
    remark: dataDialog.form.remark.trim() || null,
  }
  dataDialog.open = false

  await runCommand(
    'DictData.Save',
    payload,
    {
      reason: isEdit
        ? `更新字典项 [${payload.typeCode}:${payload.value}]`
        : `创建字典项 [${payload.typeCode}:${payload.value}]`,
      ...(isEdit ? { expectedVersion: dataDialog.version } : {}),
    },
    async () => {
      await refreshAfterDataChange(payload.typeCode)
    },
  )
}

async function toggleDataEnabled(item: DictDataResponse): Promise<void> {
  if (item.isCore && item.isEnabled) return
  if (!selectedType.value) return
  const nextEnabled = !item.isEnabled
  const payload = {
    id: item.id,
    typeCode: selectedType.value.code,
    typeInstanceId: selectedType.value.typeInstanceId,
    label: item.label,
    value: item.value,
    isEnabled: nextEnabled,
    orderNo: item.orderNo,
    remark: item.remark,
  }

  await runCommand(
    'DictData.Save',
    payload,
    {
      reason: `${nextEnabled ? '启用' : '停用'}字典项 [${item.value}]`,
      expectedVersion: item.version,
    },
    async () => {
      if (selectedType.value) await refreshAfterDataChange(selectedType.value.code)
    },
  )
}

function promptDeleteData(item: DictDataResponse): void {
  if (selectedType.value?.isClosed || item.isCore) return
  deleteConfirm.mode = 'data'
  deleteConfirm.title = '删除字典项'
  deleteConfirm.target = `字典项【${item.label} (${item.value})】`
  deleteConfirm.currentState = item.isEnabled ? '当前处于启用状态' : '当前处于停用状态'
  deleteConfirm.impact = '将永久物理删除该字典明细项。若被业务引用，系统将拒绝执行'
  deleteConfirm.targetItemId = item.id
  deleteConfirm.targetItemVersion = item.version
  deleteConfirm.targetItemLabel = item.label
  deleteConfirm.targetItemValue = item.value
  deleteConfirm.targetTypeCode = selectedType.value?.code ?? ''
  deleteConfirm.targetTypeInstanceId = selectedType.value?.typeInstanceId ?? ''
  deleteConfirm.defaultReason = `删除字典项 [${selectedType.value?.code ?? ''}:${item.label}]`
  deleteConfirm.open = true
}

async function handleConfirmDelete(confirmedReason?: string): Promise<void> {
  deleteConfirm.open = false
  if (deleteConfirm.mode === 'type') {
    const typeCode = deleteConfirm.targetTypeCode
    await runCommand(
      'DictType.Delete',
      {
        code: typeCode,
        typeInstanceId: deleteConfirm.targetTypeInstanceId,
      },
      {
        reason: confirmedReason || `删除字典类型 [${typeCode}]`,
        expectedVersion: deleteConfirm.targetTypeVersion,
      },
      async () => {
        selectedTypeCode.value = null
        await loadTypes()
        if (dictTypes.value.length > 0) {
          selectedTypeCode.value = dictTypes.value[0]?.code ?? null
        }
      },
    )
  } else {
    const typeCode = deleteConfirm.targetTypeCode
    await runCommand(
      'DictData.Delete',
      {
        id: deleteConfirm.targetItemId,
        typeCode,
        typeInstanceId: deleteConfirm.targetTypeInstanceId,
        value: deleteConfirm.targetItemValue,
      },
      {
        reason: confirmedReason || `删除字典项 [${typeCode}:${deleteConfirm.targetItemLabel}]`,
        expectedVersion: deleteConfirm.targetItemVersion,
      },
      async () => {
        await refreshAfterDataChange(typeCode)
      },
    )
  }
}

// 核心命令执行与对账机制（保持与 DPS 工业规范 100% 一致）
async function runCommand(
  commandType: 'DictType.Save' | 'DictType.Delete' | 'DictData.Save' | 'DictData.Delete',
  payload: unknown,
  options: { reason: string; expectedVersion?: number },
  onSuccess: () => Promise<void>,
): Promise<void> {
  submitting.value = true
  rawCommandError.value = null
  const gen = ++commandGeneration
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

    const terminal = await reconcile(receipt.commandId, gen)
    command.value = terminal
    if (terminal.state !== 'Completed') {
      rawCommandError.value = { kind: 'terminal', command: terminal }
      if (terminal.failureCode?.includes('VersionConflict') || terminal.failureDetail?.includes('version')) {
        void loadTypes()
        if (selectedTypeCode.value) {
          void loadSnapshot(selectedTypeCode.value)
        }
      }
      return
    }

    // 读写时序解耦：执行成功回调
    try {
      await onSuccess()
    } catch (cause) {
      rawQueryError.value = { cause, fallbackKey: 'system.queryFailed' }
    }
  } catch (cause) {
    if (gen === commandGeneration) {
      const isDefinitiveRejection =
        !accepted &&
        (!sendAttempted ||
          (cause instanceof ApplicationError &&
            cause.problem.status >= 400 &&
            cause.problem.status < 500 &&
            cause.problem.status !== 408))

      if (isDefinitiveRejection) {
        rawCommandError.value = { kind: 'exception', commandType, cause }
        if (
          cause instanceof ApplicationError &&
          (cause.problem.code.includes('VersionConflict') || cause.problem.detail.includes('version'))
        ) {
          void loadTypes()
          if (selectedTypeCode.value) {
            void loadSnapshot(selectedTypeCode.value)
          }
        }
      } else {
        command.value = {
          commandId: trackingCommandId,
          commandType,
          version: 1,
          createdAt: new Date().toISOString(),
          updatedAt: new Date().toISOString(),
          correlationId: trackingCommandId,
          failureCode: null,
          failureDetail: null,
          state: 'Unknown',
        }
        rawCommandError.value = {
          kind: 'unknownOutcome',
          commandType,
          commandId: trackingCommandId,
          reason: accepted ? 'reconcile-timeout' : 'receipt-unconfirmed',
        }
      }
    }
  } finally {
    if (gen === commandGeneration) {
      submitting.value = false
    }
  }
}

async function reconcile(commandId: string, gen: number): Promise<CommandStatus> {
  for (let attempt = 0; attempt < 150; attempt += 1) {
    if (gen !== commandGeneration) throw new Error('Command reconciliation cancelled.')
    const current = await services.commands.get(commandId)
    if (['Completed', 'Rejected', 'Failed', 'TimedOut', 'Cancelled', 'Unknown'].includes(current.state)) {
      return current
    }
    await new Promise((resolve) => setTimeout(resolve, 200))
  }
  throw new Error('Command reconciliation timed out.')
}
</script>

<template>
  <div class="dicts-view">
    <!-- 顶部工业看板标题栏 -->
    <header class="dicts-header">
      <div class="dicts-header__title-group">
        <h1 class="dicts-header__title">数据字典</h1>
        <span class="dicts-header__badge">共 {{ dictTypes.length }} 个类型</span>
      </div>
      <div class="dicts-header__actions">
        <IndustrialButton tone="secondary" :disabled="loadingTypes || submitting" @click="initialize">
          {{ loadingTypes ? '刷新中…' : '刷新类型' }}
        </IndustrialButton>
        <IndustrialButton
          tone="primary"
          :disabled="!typeSaveGate.allowed || submitting"
          @click="openCreateType"
        >
          + 新增字典类型
        </IndustrialButton>
      </div>
    </header>

    <!-- 全局告警或异常提示 -->
    <div v-if="errorMessage" class="dicts-alert dicts-alert--error" role="alert">
      <span class="dicts-alert__icon">⚠️</span>
      <span class="dicts-alert__text">{{ errorMessage }}</span>
    </div>

    <!-- 主体分栏：左侧类型列表，右侧明细看板 -->
    <div class="dicts-body">
      <!-- 左侧：字典类型面板 -->
      <aside class="dicts-types-panel">
        <div class="dicts-panel-header">
          <input
            v-model="typeSearch"
            type="search"
            class="dps-input dps-input--sm dicts-search"
            placeholder="搜索字典类型…"
          />
        </div>

        <ul class="dicts-types-list" role="listbox">
          <li
            v-for="type in filteredTypes"
            :key="type.code"
            class="dicts-type-card"
            :class="{ 'dicts-type-card--active': type.code === selectedTypeCode }"
            role="option"
            :aria-selected="type.code === selectedTypeCode"
            @click="selectedTypeCode = type.code"
          >
            <div class="dicts-type-card__main">
              <div class="dicts-type-card__header">
                <span class="dicts-type-card__name">{{ type.name }}</span>
                <span class="dicts-type-card__code">{{ type.code }}</span>
              </div>
              <div class="dicts-type-card__meta">
                <span v-if="type.isSystem" class="dicts-pill dicts-pill--system" title="系统内置类型"
                  >内置</span
                >
                <span
                  v-if="type.isClosed"
                  class="dicts-pill dicts-pill--closed"
                  title="封闭枚举：禁止增删明细"
                  >封闭</span
                >
              </div>
            </div>

            <div class="dicts-type-card__actions" @click.stop>
              <button
                type="button"
                class="dicts-icon-btn"
                title="编辑类型"
                :disabled="!typeSaveGate.allowed || submitting"
                @click="openEditType(type)"
              >
                ✏️
              </button>
              <button
                type="button"
                class="dicts-icon-btn dicts-icon-btn--danger"
                :title="type.isSystem ? '系统内置字典类型不可删除' : '删除类型'"
                :disabled="type.isSystem || !typeDeleteGate.allowed || submitting"
                @click="promptDeleteType(type)"
              >
                🗑️
              </button>
            </div>
          </li>
        </ul>
      </aside>

      <!-- 右侧：字典明细管理面板 -->
      <main class="dicts-detail-panel">
        <template v-if="selectedType">
          <!-- 选中类型的信息栏 -->
          <div class="dicts-detail-header">
            <div class="dicts-detail-header__info">
              <div class="dicts-detail-header__title-row">
                <h2 class="dicts-detail-header__title">{{ selectedType.name }}</h2>
                <span class="dicts-detail-header__code">[{{ selectedType.code }}]</span>
                <span v-if="selectedType.isClosed" class="dicts-pill dicts-pill--closed">封闭枚举</span>
                <span v-if="selectedType.isSystem" class="dicts-pill dicts-pill--system">系统内置</span>
              </div>
              <p v-if="selectedType.remark" class="dicts-detail-header__desc">{{ selectedType.remark }}</p>
            </div>

            <!-- 封闭类型防护警示 -->
            <div v-if="selectedType.isClosed" class="dicts-closed-warning">
              <span class="dicts-closed-warning__icon">🔒</span>
              <span
                >受业务安全规范约束，当前类型为封闭枚举，<strong>禁止新增或物理删除</strong>字典项明细。</span
              >
            </div>

            <!-- 明细工具栏 -->
            <div class="dicts-detail-toolbar">
              <input
                v-model="dataSearch"
                type="search"
                class="dps-input dps-input--sm dicts-search"
                placeholder="搜索字典项编码/名称…"
              />
              <div class="dicts-detail-toolbar__actions">
                <IndustrialButton
                  tone="secondary"
                  :disabled="loadingSnapshot || submitting"
                  @click="loadSnapshot(selectedType.code)"
                >
                  {{ loadingSnapshot ? '加载中…' : '刷新明细' }}
                </IndustrialButton>
                <IndustrialButton
                  tone="primary"
                  :disabled="selectedType.isClosed || !dataSaveGate.allowed || submitting"
                  :title="selectedType.isClosed ? '封闭枚举禁止新增明细' : '新增字典数据项'"
                  @click="openCreateData"
                >
                  + 新增数据项
                </IndustrialButton>
              </div>
            </div>
          </div>

          <!-- 明细表格 -->
          <div class="dicts-table-wrapper">
            <table class="dicts-table">
              <thead>
                <tr>
                  <th style="width: 70px">排序</th>
                  <th>数据编码 (Value)</th>
                  <th>显示文本 (Label)</th>
                  <th style="width: 120px">标签预览</th>
                  <th style="width: 100px">属性</th>
                  <th style="width: 90px">状态</th>
                  <th style="width: 160px; text-align: right">操作</th>
                </tr>
              </thead>
              <tbody>
                <tr v-if="loadingSnapshot && filteredItems.length === 0">
                  <td colspan="7" class="dicts-table__empty">加载明细数据中…</td>
                </tr>
                <tr v-else-if="filteredItems.length === 0">
                  <td colspan="7" class="dicts-table__empty">暂无字典明细数据</td>
                </tr>
                <template v-else>
                  <tr v-for="item in pagedItems" :key="item.id">
                    <td class="dicts-table__order">{{ item.orderNo }}</td>
                    <td class="dicts-table__code font-mono">{{ item.value }}</td>
                    <td class="dicts-table__label font-medium">{{ item.label }}</td>
                    <td>
                      <DictTag :type-code="selectedType.code" :value="item.value" />
                    </td>
                    <td>
                      <span
                        v-if="item.isCore"
                        class="dicts-pill dicts-pill--core"
                        title="核心项：禁止停用和删除"
                        >核心</span
                      >
                      <span v-else class="dicts-muted-text">-</span>
                    </td>
                    <td>
                      <span
                        class="dicts-status"
                        :class="item.isEnabled ? 'dicts-status--enabled' : 'dicts-status--disabled'"
                      >
                        {{ item.isEnabled ? '已启用' : '已停用' }}
                      </span>
                    </td>
                    <td style="text-align: right">
                      <div class="dicts-row-actions">
                        <button
                          type="button"
                          class="dicts-link-btn"
                          :disabled="!dataSaveGate.allowed || submitting"
                          @click="openEditData(item)"
                        >
                          编辑
                        </button>
                        <button
                          type="button"
                          class="dicts-link-btn"
                          :class="item.isEnabled ? 'dicts-link-btn--warning' : 'dicts-link-btn--success'"
                          :title="
                            item.isCore && item.isEnabled
                              ? '系统核心项禁止停用'
                              : item.isEnabled
                                ? '停用此项'
                                : '启用此项'
                          "
                          :disabled="
                            Boolean((item.isCore && item.isEnabled) || !dataSaveGate.allowed || submitting)
                          "
                          @click="toggleDataEnabled(item)"
                        >
                          {{ item.isEnabled ? '停用' : '启用' }}
                        </button>
                        <button
                          type="button"
                          class="dicts-link-btn dicts-link-btn--danger"
                          :title="
                            selectedType.isClosed
                              ? '封闭枚举禁止删除明细'
                              : item.isCore
                                ? '核心项禁止删除'
                                : '删除明细'
                          "
                          :disabled="
                            Boolean(
                              selectedType.isClosed || item.isCore || !dataDeleteGate.allowed || submitting,
                            )
                          "
                          @click="promptDeleteData(item)"
                        >
                          删除
                        </button>
                      </div>
                    </td>
                  </tr>
                </template>
              </tbody>
            </table>
          </div>
          <footer class="dicts-pager">
            <IndustrialPagination
              :page="dataPage"
              :page-size="dataPageSize"
              :total="filteredItems.length"
              size="dense"
              layout="simple"
              :show-page-size="true"
              @update:page="(p) => (dataPage = p)"
              @update:page-size="
                (s) => {
                  dataPageSize = s
                  dataPage = 1
                }
              "
            />
          </footer>
        </template>
        <div v-else class="dicts-empty-selection">请在左侧选择一个字典类型查看明细</div>
      </main>
    </div>

    <!-- 对话框：新增/编辑字典类型 -->
    <div v-if="typeDialog.open" class="dps-modal-backdrop" @click="typeDialog.open = false">
      <div class="dps-modal" @click.stop>
        <div class="dps-modal__header">
          <h3 class="dps-modal__title">{{ typeDialog.isEdit ? '编辑字典类型' : '新增字典类型' }}</h3>
          <button type="button" class="dps-modal__close" @click="typeDialog.open = false">×</button>
        </div>
        <form class="dps-modal__body" @submit.prevent="submitTypeForm">
          <div class="dps-form-item">
            <label class="dps-label required">类型编码 (Code)</label>
            <input
              v-model="typeDialog.form.code"
              type="text"
              class="dps-input"
              required
              :disabled="typeDialog.isEdit"
              placeholder="例如：UnitOfMeasure"
            />
          </div>
          <div class="dps-form-item">
            <label class="dps-label required">类型名称 (Name)</label>
            <input
              v-model="typeDialog.form.name"
              type="text"
              class="dps-input"
              required
              placeholder="例如：计量单位"
            />
          </div>
          <div class="dps-form-item">
            <label class="dps-checkbox-label">
              <input v-model="typeDialog.form.isClosed" type="checkbox" />
              <span>设为封闭枚举类型（严格禁止增删明细项）</span>
            </label>
          </div>
          <div class="dps-form-item">
            <label class="dps-label">排序号</label>
            <input
              v-model.number="typeDialog.form.orderNo"
              type="number"
              class="dps-input"
              min="0"
              step="1"
            />
          </div>
          <div class="dps-form-item">
            <label class="dps-label">备注说明</label>
            <textarea
              v-model="typeDialog.form.remark"
              class="dps-textarea"
              rows="3"
              placeholder="说明此字典类型的业务用途…"
            />
          </div>
          <div class="dps-modal__footer">
            <IndustrialButton tone="secondary" type="button" @click="typeDialog.open = false">
              取消
            </IndustrialButton>
            <IndustrialButton tone="primary" type="submit" :disabled="submitting">
              {{ submitting ? '保存中…' : '保存' }}
            </IndustrialButton>
          </div>
        </form>
      </div>
    </div>

    <!-- 对话框：新增/编辑字典数据项 -->
    <div v-if="dataDialog.open" class="dps-modal-backdrop" @click="dataDialog.open = false">
      <div class="dps-modal" @click.stop>
        <div class="dps-modal__header">
          <h3 class="dps-modal__title">{{ dataDialog.isEdit ? '编辑字典项' : '新增字典项' }}</h3>
          <button type="button" class="dps-modal__close" @click="dataDialog.open = false">×</button>
        </div>
        <form class="dps-modal__body" @submit.prevent="submitDataForm">
          <div class="dps-form-item">
            <label class="dps-label required">数据编码 (Value)</label>
            <input
              v-model="dataDialog.form.value"
              type="text"
              class="dps-input"
              required
              :disabled="dataDialog.isEdit"
              placeholder="例如：kg 或 box"
            />
          </div>
          <div class="dps-form-item">
            <label class="dps-label required">显示文本 (Label)</label>
            <input
              v-model="dataDialog.form.label"
              type="text"
              class="dps-input"
              required
              placeholder="例如：千克 或 箱"
            />
          </div>
          <div class="dps-form-item">
            <label class="dps-label">排序号</label>
            <input
              v-model.number="dataDialog.form.orderNo"
              type="number"
              class="dps-input"
              min="0"
              step="1"
            />
          </div>
          <div class="dps-form-item">
            <label class="dps-checkbox-label">
              <input v-model="dataDialog.form.isEnabled" type="checkbox" />
              <span>立即启用</span>
            </label>
          </div>
          <div class="dps-form-item">
            <label class="dps-label">备注说明</label>
            <textarea
              v-model="dataDialog.form.remark"
              class="dps-textarea"
              rows="3"
              placeholder="选填备注…"
            />
          </div>
          <div class="dps-modal__footer">
            <IndustrialButton tone="secondary" type="button" @click="dataDialog.open = false">
              取消
            </IndustrialButton>
            <IndustrialButton tone="primary" type="submit" :disabled="submitting">
              {{ submitting ? '保存中…' : '保存' }}
            </IndustrialButton>
          </div>
        </form>
      </div>
    </div>

    <!-- 高风险确认对话框 -->
    <HighRiskConfirmDialog
      :open="deleteConfirm.open"
      :title="deleteConfirm.title"
      :target="deleteConfirm.target"
      :current-state="deleteConfirm.currentState"
      :impact="deleteConfirm.impact"
      :default-reason="deleteConfirm.defaultReason"
      requires-reason
      requires-reauthentication
      @confirm="handleConfirmDelete"
      @close="deleteConfirm.open = false"
    />
  </div>
</template>

<style scoped>
.dicts-view {
  display: flex;
  flex-direction: column;
  height: 100%;
  gap: 16px;
  padding: 16px 24px;
  background-color: var(--dps-bg);
  color: var(--dps-text);
  box-sizing: border-box;
}

.dicts-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  border-bottom: 1px solid var(--dps-border);
  padding-bottom: 12px;
}

.dicts-header__title-group {
  display: flex;
  align-items: center;
  gap: 12px;
}

.dicts-header__title {
  font-size: 20px;
  font-weight: 700;
  margin: 0;
  letter-spacing: -0.02em;
  color: var(--dps-text);
}

.dicts-header__badge {
  font-size: 12px;
  padding: 2px 8px;
  border-radius: 999px;
  background-color: var(--dps-surface-2);
  color: var(--dps-muted);
}

.dicts-header__actions {
  display: flex;
  gap: 8px;
}

.dicts-alert {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 10px 14px;
  border-radius: var(--dps-radius, 4px);
  font-size: 13px;
}

.dicts-alert--error {
  background-color: color-mix(in srgb, var(--dps-danger) 15%, transparent);
  border: 1px solid var(--dps-danger);
  color: var(--dps-danger);
}

.dicts-body {
  display: flex;
  flex: 1;
  gap: 16px;
  min-height: 0;
}

/* 左侧面板 */
.dicts-types-panel {
  width: 320px;
  display: flex;
  flex-direction: column;
  gap: 12px;
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 6px);
  background-color: var(--dps-surface);
  padding: 12px;
  overflow: hidden;
}

.dicts-types-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
  list-style: none;
  margin: 0;
  padding: 0;
  overflow-y: auto;
  flex: 1;
}

.dicts-type-card {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 10px 12px;
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  background-color: var(--dps-surface-2);
  cursor: pointer;
  transition: all 0.15s ease;
}

.dicts-type-card:hover {
  border-color: var(--dps-primary);
  background-color: color-mix(in srgb, var(--dps-primary) 10%, var(--dps-surface-2));
}

.dicts-type-card--active {
  border-color: var(--dps-primary);
  background-color: color-mix(in srgb, var(--dps-primary) 18%, var(--dps-surface-2));
}

.dicts-type-card__main {
  display: flex;
  flex-direction: column;
  gap: 4px;
  min-width: 0;
}

.dicts-type-card__header {
  display: flex;
  align-items: baseline;
  gap: 6px;
}

.dicts-type-card__name {
  font-size: 14px;
  font-weight: 600;
  color: var(--dps-text);
}

.dicts-type-card__code {
  font-size: 11px;
  color: var(--dps-muted);
  font-family: var(--dps-font-mono, monospace);
}

.dicts-type-card__meta {
  display: flex;
  align-items: center;
  gap: 6px;
}

.dicts-type-card__actions {
  display: flex;
  gap: 4px;
}

.dicts-icon-btn {
  background: none;
  border: none;
  font-size: 12px;
  cursor: pointer;
  padding: 4px;
  border-radius: var(--dps-radius, 3px);
  color: var(--dps-muted);
  opacity: 0.75;
  transition:
    background-color 0.15s ease,
    opacity 0.15s ease;
}

.dicts-icon-btn:disabled {
  opacity: 0.25;
  cursor: not-allowed;
}

.dicts-icon-btn:hover:not(:disabled) {
  opacity: 1;
  color: var(--dps-text);
  background-color: var(--dps-surface-3);
}

/* 右侧看板 */
.dicts-detail-panel {
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 12px;
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 6px);
  background-color: var(--dps-surface);
  padding: 16px;
  overflow: hidden;
}

.dicts-detail-header {
  display: flex;
  flex-direction: column;
  gap: 10px;
  border-bottom: 1px solid var(--dps-border);
  padding-bottom: 12px;
}

.dicts-detail-header__title-row {
  display: flex;
  align-items: baseline;
  gap: 10px;
}

.dicts-detail-header__title {
  margin: 0;
  font-size: 18px;
  font-weight: 700;
  color: var(--dps-text);
}

.dicts-detail-header__code {
  font-family: var(--dps-font-mono, monospace);
  font-size: 13px;
  color: var(--dps-muted);
}

.dicts-detail-header__desc {
  margin: 0;
  font-size: 12px;
  color: var(--dps-muted);
}

.dicts-closed-warning {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 6px 12px;
  border-radius: var(--dps-radius, 4px);
  font-size: 12px;
  background-color: color-mix(in srgb, var(--dps-warning) 12%, transparent);
  border: 1px solid var(--dps-warning);
  color: var(--dps-warning);
}

.dicts-detail-toolbar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
}

.dicts-detail-toolbar__actions {
  display: flex;
  gap: 8px;
}

.dicts-search {
  max-width: 240px;
}

/* 表格样式 */
.dicts-table-wrapper {
  flex: 1;
  overflow-y: auto;
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  background-color: var(--dps-surface);
}

.dicts-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13px;
  text-align: left;
}

.dicts-table th {
  position: sticky;
  top: 0;
  background-color: var(--dps-surface-2);
  padding: 8px 12px;
  border-bottom: 1px solid var(--dps-border);
  font-weight: 600;
  color: var(--dps-muted);
  z-index: 1;
}

.dicts-table td {
  padding: 8px 12px;
  border-bottom: 1px solid var(--dps-border);
  vertical-align: middle;
}

.dicts-table tr:hover td {
  background-color: color-mix(in srgb, var(--dps-primary) 6%, transparent);
}

.dicts-table__empty {
  text-align: center;
  color: var(--dps-muted);
  padding: 32px !important;
}

.dicts-table__order {
  color: var(--dps-muted);
  font-family: var(--dps-font-mono, monospace);
}

.dicts-pill {
  display: inline-block;
  padding: 1px 6px;
  border-radius: 999px;
  font-size: 10px;
  font-weight: 600;
  line-height: 1.2;
}

.dicts-pill--system {
  background-color: color-mix(in srgb, var(--dps-info) 15%, transparent);
  color: var(--dps-info);
  border: 1px solid var(--dps-info);
}

.dicts-pill--closed {
  background-color: color-mix(in srgb, var(--dps-warning) 15%, transparent);
  color: var(--dps-warning);
  border: 1px solid var(--dps-warning);
}

.dicts-pill--core {
  background-color: color-mix(in srgb, var(--dps-danger) 15%, transparent);
  color: var(--dps-danger);
  border: 1px solid var(--dps-danger);
}

.dicts-status {
  font-size: 11px;
  font-weight: 600;
}

.dicts-status--enabled {
  color: var(--dps-success);
}

.dicts-status--disabled {
  color: var(--dps-muted);
}

.dicts-row-actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}

.dicts-link-btn {
  background: none;
  border: none;
  padding: 2px 4px;
  color: var(--dps-primary);
  font-size: 12px;
  cursor: pointer;
  border-radius: var(--dps-radius, 2px);
}

.dicts-link-btn:disabled {
  color: var(--dps-muted);
  cursor: not-allowed;
  text-decoration: none;
}

.dicts-link-btn:hover:not(:disabled) {
  text-decoration: underline;
}

.dicts-link-btn--warning {
  color: var(--dps-warning);
}

.dicts-link-btn--danger {
  color: var(--dps-danger);
}

.dicts-empty-selection {
  display: flex;
  align-items: center;
  justify-content: center;
  height: 100%;
  color: var(--dps-muted);
  font-size: 14px;
}

/* 模态弹窗样式 */
.dps-modal-backdrop {
  position: fixed;
  inset: 0;
  background-color: rgb(0 0 0 / 60%);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 999;
}

.dps-modal {
  width: 480px;
  max-width: 90vw;
  background-color: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: var(--dps-radius, 8px);
  box-shadow: var(--dps-shadow);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.dps-modal__header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 14px 18px;
  border-bottom: 1px solid var(--dps-border);
}

.dps-modal__title {
  margin: 0;
  font-size: 16px;
  font-weight: 700;
  color: var(--dps-text);
}

.dps-modal__close {
  background: none;
  border: none;
  color: var(--dps-muted);
  font-size: 20px;
  cursor: pointer;
  padding: 0 4px;
  line-height: 1;
}

.dps-modal__close:hover {
  color: var(--dps-text);
}

.dps-modal__body {
  padding: 18px;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.dps-form-item {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.dps-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-muted);
}

.dps-label.required::after {
  content: ' *';
  color: var(--dps-danger);
}

.dps-input,
.dps-textarea {
  width: 100%;
  padding: 8px 10px;
  background-color: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  color: var(--dps-text);
  font-size: 13px;
  font-family: inherit;
  outline: none;
  box-sizing: border-box;
  transition:
    border-color 0.15s ease,
    box-shadow 0.15s ease;
}

.dps-input:focus,
.dps-textarea:focus {
  border-color: var(--dps-primary);
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--dps-primary) 25%, transparent);
}

.dps-input:disabled,
.dps-textarea:disabled {
  background-color: var(--dps-surface-3);
  color: var(--dps-muted);
  cursor: not-allowed;
  opacity: 0.75;
}

.dps-input--sm {
  padding: 4px 8px;
  font-size: 12px;
}

.dps-checkbox-label {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  font-size: 13px;
  color: var(--dps-text);
  cursor: pointer;
  user-select: none;
}

.dps-modal__footer {
  display: flex;
  justify-content: flex-end;
  gap: 10px;
  padding-top: 10px;
  border-top: 1px solid var(--dps-border);
}

.dicts-pager {
  padding: 6px 10px;
  border-top: 1px solid var(--dps-border);
}
</style>
