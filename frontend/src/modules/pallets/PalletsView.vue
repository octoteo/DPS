<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useToast } from '@/app/use-toast'
import DataTable from '@/components/DataTable.vue'
import DictSelect from '@/components/DictSelect.vue'
import DictTag from '@/components/DictTag.vue'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { Pallet, PalletSavePayload } from '@/contracts/domain'
import { useCommandGate } from '@/security/use-command-gate'
import { formatCommandState } from '@/utils/formatters'
import PalletEditorDialog from './PalletEditorDialog.vue'

type PalletRow = Pallet & { dimensionsDisplay?: unknown; actions?: unknown }

const PALLET_ERROR_MESSAGES: Record<string, string> = {
  DuplicatePalletCode: '托盘编码已存在，请更换编码。',
  PalletCodeImmutable: '托盘编码创建后不可修改。',
  PalletSpecificationIncomplete: '启用托盘前必须补齐完整的正数尺寸与最大载重。',
  ActivePalletRequiresDimensionsAndMaxLoad: '启用托盘前必须补齐完整的正数尺寸与最大载重。',
  InvalidPalletDimensions: '托盘长、宽、高尺寸必须同时为正数或同时留空。',
  InvalidPalletLengthMm: '托盘长度必须在 100～5000 毫米之间。',
  InvalidPalletWidthMm: '托盘宽度必须在 100～5000 毫米之间。',
  InvalidPalletHeightMm: '托盘高度必须在 10～1000 毫米之间。',
  InvalidPalletMaxLoad: '托盘最大载重必须为有效正数。',
  InvalidPalletMaxLoadKg: '托盘最大载重必须在 1～10000 千克之间。',
  InvalidPalletCode: '托盘编码格式不合法，仅允许字母、数字、下划线或连字符。',
  InvalidPalletName: '托盘名称不能为空且长度不能超过 64 个字符。',
  InvalidPalletArea: '所选托盘区域不存在或已停用，请重新选择有效区域。',
  InvalidPalletStatus: '所选托盘状态无效。',
  InvalidPalletPayload: '托盘资料参数不完整，请检查输入后重试。',
  FieldTooLong: '备注内容长度不能超过 512 个字符。',
  PalletCreateVersionNotAllowed: '新建托盘请求参数异常，请刷新页面后重试。',
  ExpectedVersionRequired: '缺少数据并发校验信息，请刷新页面后重试。',
  PalletVersionConflict: '该托盘资料已被其他操作员修改，请刷新列表后重试。',
  PalletNotFound: '未找到目标托盘资料，可能已被删除。',
  ActivePalletCannotBeDeleted: '启用状态的托盘不可直接删除，请先停用该托盘。',
  PalletReferencedByProduction: '该托盘存在关联的生产工位或码垛记录，无法删除。',
}

const services = useServices()
const toast = useToast()
const rows = ref<PalletRow[]>([])
const loading = ref(false)
const error = ref<string | null>(null)
const page = ref(1)
const pageSize = ref(20)
const total = ref(0)
const area = ref('')
const status = ref<'' | Pallet['status']>('')
const search = ref('')

const editorOpen = ref(false)
const selected = ref<Pallet | null>(null)
const saving = ref(false)
const saveError = ref<string | null>(null)

const deleteDialogOpen = ref(false)
const palletToDelete = ref<Pallet | null>(null)
const deleting = ref(false)
const deleteError = ref<string | null>(null)

const command = ref<CommandStatus | null>(null)
const saveGate = useCommandGate('Pallet.Save', { targetStateEvidence: true })
const deleteGate = useCommandGate('Pallet.Delete', { targetStateEvidence: true })
let requestGeneration = 0
let reconcileGeneration = 0

const columns: { key: Extract<keyof PalletRow, string>; label: string }[] = [
  { key: 'code', label: '托盘编码' },
  { key: 'name', label: '托盘名称' },
  { key: 'area', label: '所属区域' },
  { key: 'dimensionsDisplay', label: '托盘尺寸规格（长×宽×高）' },
  { key: 'maxLoadKg', label: '最大载重' },
  { key: 'status', label: '状态' },
  { key: 'notes', label: '备注' },
  { key: 'updatedAt', label: '更新时间' },
  { key: 'actions', label: '操作' },
]

onMounted(() => void load())
onBeforeUnmount(() => {
  requestGeneration += 1
  reconcileGeneration += 1
})

async function load(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  error.value = null
  try {
    const result = await services.query.pallets({
      page: page.value,
      pageSize: pageSize.value,
      ...(area.value ? { area: area.value } : {}),
      ...(status.value ? { status: status.value } : {}),
      ...(search.value.trim() ? { search: search.value.trim() } : {}),
    })
    if (generation !== requestGeneration) return
    rows.value = result.items
    total.value = result.total
  } catch (cause) {
    if (generation === requestGeneration) {
      error.value = resolveChineseError(cause, '加载托盘资料失败，请稍后重试。')
    }
  } finally {
    if (generation === requestGeneration) loading.value = false
  }
}

function applyFilters(): void {
  page.value = 1
  void load()
}

function openCreate(): void {
  selected.value = null
  saveError.value = null
  command.value = null
  editorOpen.value = true
}

function openEdit(pallet: Pallet): void {
  selected.value = pallet
  saveError.value = null
  command.value = null
  editorOpen.value = true
}

function openDelete(pallet: Pallet): void {
  palletToDelete.value = pallet
  deleteError.value = null
  deleteDialogOpen.value = true
}

function hasCompletePositiveSpec(pallet: Pallet): boolean {
  return (
    pallet.lengthMm !== null &&
    pallet.lengthMm > 0 &&
    pallet.widthMm !== null &&
    pallet.widthMm > 0 &&
    pallet.heightMm !== null &&
    pallet.heightMm > 0 &&
    // 码垛限高与尺寸/载重同为启用必要条件：后端 Pallet 领域校验已强制，
    // 前端提前拦截可避免操作员提交后才看到拒绝。
    pallet.maxStackHeightMm !== null &&
    pallet.maxStackHeightMm > 0 &&
    pallet.maxLoadKg !== null &&
    pallet.maxLoadKg > 0
  )
}

async function toggleStatus(target: Pallet): Promise<void> {
  if (saving.value) return
  if (!saveGate.value.allowed) {
    error.value = saveGate.value.disabledReason ?? '当前无权修改托盘资料。'
    return
  }
  const targetStatus: Pallet['status'] = target.status === 'Active' ? 'Inactive' : 'Active'
  if (targetStatus === 'Active' && !hasCompletePositiveSpec(target)) {
    error.value = '启用托盘前必须补齐完整的正数尺寸、码垛限高与最大载重，请先点击“编辑”完善资料。'
    return
  }

  saving.value = true
  error.value = null
  const payload: PalletSavePayload = {
    palletId: target.id,
    code: target.code,
    name: target.name,
    area: target.area,
    lengthMm: target.lengthMm,
    widthMm: target.widthMm,
    heightMm: target.heightMm,
    maxStackHeightMm: target.maxStackHeightMm,
    maxLoadKg: target.maxLoadKg,
    status: targetStatus,
    notes: target.notes,
  }
  const reason = targetStatus === 'Active' ? '启用托盘' : '停用托盘'
  const generation = ++reconcileGeneration
  try {
    await services.auth.refreshAntiforgery()
    const receipt = await services.commands.submit(
      'Pallet.Save',
      {
        commandId: createUuid(),
        expectedVersion: target.version,
        clientTimestamp: new Date().toISOString(),
        reason,
        payload,
      },
      { targetStateEvidence: true },
    )
    command.value = {
      commandId: receipt.commandId,
      commandType: 'Pallet.Save',
      state: receipt.currentState,
      version: receipt.version,
      createdAt: receipt.acceptedAt,
      updatedAt: receipt.acceptedAt,
      correlationId: receipt.correlationId,
      failureCode: null,
      failureDetail: null,
    }
    const terminal = await reconcile(receipt.commandId, generation)
    if (terminal.state !== 'Completed') {
      const errText = resolveTerminalError(
        terminal,
        targetStatus === 'Active' ? '启用托盘失败，请稍后重试。' : '停用托盘失败，请稍后重试。',
      )
      error.value = errText
      toast.danger(errText)
      return
    }
    toast.success(targetStatus === 'Active' ? '托盘已启用' : '托盘已停用')
    await load()
  } catch (cause) {
    if (generation === reconcileGeneration) {
      const errText = resolveChineseError(
        cause,
        targetStatus === 'Active' ? '启用托盘失败，请稍后重试。' : '停用托盘失败，请稍后重试。',
      )
      error.value = errText
      toast.danger(errText)
    }
  } finally {
    if (generation === reconcileGeneration) saving.value = false
  }
}

async function save(payload: PalletSavePayload, reason: string): Promise<void> {
  if (!saveGate.value.allowed) {
    saveError.value = saveGate.value.disabledReason ?? '当前无权保存托盘资料。'
    return
  }
  saving.value = true
  saveError.value = null
  command.value = null
  const generation = ++reconcileGeneration
  try {
    await services.auth.refreshAntiforgery()
    const receipt = await services.commands.submit(
      'Pallet.Save',
      {
        commandId: createUuid(),
        ...(selected.value ? { expectedVersion: selected.value.version } : {}),
        clientTimestamp: new Date().toISOString(),
        reason,
        payload,
      },
      { targetStateEvidence: true },
    )
    command.value = {
      commandId: receipt.commandId,
      commandType: 'Pallet.Save',
      state: receipt.currentState,
      version: receipt.version,
      createdAt: receipt.acceptedAt,
      updatedAt: receipt.acceptedAt,
      correlationId: receipt.correlationId,
      failureCode: null,
      failureDetail: null,
    }
    const terminal = await reconcile(receipt.commandId, generation)
    if (terminal.state !== 'Completed') {
      const errText = resolveTerminalError(terminal, '保存托盘资料失败，请稍后重试。')
      saveError.value = errText
      toast.danger(errText)
      return
    }
    toast.success('托盘资料保存成功')
    await load()
    if (generation === reconcileGeneration) editorOpen.value = false
  } catch (cause) {
    if (generation === reconcileGeneration) {
      const errText = resolveChineseError(cause, '保存托盘资料失败，请稍后重试。')
      saveError.value = errText
      toast.danger(errText)
    }
  } finally {
    if (generation === reconcileGeneration) saving.value = false
  }
}

async function confirmDelete(reason: string): Promise<void> {
  if (!palletToDelete.value || deleting.value) return
  if (!deleteGate.value.allowed) {
    const errText = deleteGate.value.disabledReason ?? '当前无权删除托盘资料。'
    deleteError.value = errText
    toast.warning(errText)
    return
  }
  deleting.value = true
  deleteError.value = null
  const target = palletToDelete.value
  const generation = ++reconcileGeneration
  try {
    await services.auth.refreshAntiforgery()
    const receipt = await services.commands.submit(
      'Pallet.Delete',
      {
        commandId: createUuid(),
        expectedVersion: target.version,
        clientTimestamp: new Date().toISOString(),
        reason: reason || '删除托盘',
        payload: {
          palletId: target.id,
        },
      },
      { targetStateEvidence: true },
    )
    command.value = {
      commandId: receipt.commandId,
      commandType: 'Pallet.Delete',
      state: receipt.currentState,
      version: receipt.version,
      createdAt: receipt.acceptedAt,
      updatedAt: receipt.acceptedAt,
      correlationId: receipt.correlationId,
      failureCode: null,
      failureDetail: null,
    }
    const terminal = await reconcile(receipt.commandId, generation)
    if (terminal.state !== 'Completed') {
      const errText = resolveTerminalError(terminal, '删除托盘资料失败，请稍后重试。')
      deleteError.value = errText
      toast.danger(errText)
      return
    }
    toast.success('托盘删除成功')
    deleteDialogOpen.value = false
    await load()
  } catch (cause) {
    if (generation === reconcileGeneration) {
      const errText = resolveChineseError(cause, '删除托盘资料失败，请稍后重试。')
      deleteError.value = errText
      toast.danger(errText)
    }
  } finally {
    if (generation === reconcileGeneration) deleting.value = false
  }
}

async function reconcile(commandId: string, generation: number): Promise<CommandStatus> {
  for (let attempt = 0; attempt < 150; attempt += 1) {
    if (generation !== reconcileGeneration) throw new Error('命令对账已取消。')
    const current = await services.commands.get(commandId)
    command.value = current
    if (['Completed', 'Rejected', 'Failed', 'TimedOut', 'Cancelled', 'Unknown'].includes(current.state))
      return current
    await new Promise((resolve) => window.setTimeout(resolve, 100))
  }
  throw new Error('命令对账超时，请刷新列表确认托盘最新状态。')
}

function formatDimensions(pallet: Pallet): string {
  if (pallet.lengthMm !== null && pallet.widthMm !== null && pallet.heightMm !== null) {
    return `${String(pallet.lengthMm)} × ${String(pallet.widthMm)} × ${String(pallet.heightMm)} 毫米`
  }
  return '待配置'
}

function formatMaxLoad(pallet: Pallet): string {
  if (pallet.maxLoadKg !== null) {
    return `${String(pallet.maxLoadKg)} 千克`
  }
  return '待配置'
}

function formatTimestamp(value: string): string {
  if (!value) return '—'
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return value
  return date.toLocaleString('zh-CN', { hour12: false })
}

function formatCommandTitle(commandType: string): string {
  if (commandType === 'Pallet.Save') return '保存托盘资料'
  if (commandType === 'Pallet.Delete') return '删除托盘资料'
  return '托盘资料操作'
}

function resolveTerminalError(terminal: CommandStatus, fallback: string): string {
  const mapped = terminal.failureCode ? PALLET_ERROR_MESSAGES[terminal.failureCode] : undefined
  return mapped ?? fallback
}

function resolveChineseError(cause: unknown, fallback: string): string {
  if (cause instanceof ApplicationError) {
    const code = cause.problem.code
    const mapped = code ? PALLET_ERROR_MESSAGES[code] : undefined
    return mapped ?? fallback
  }
  if (cause instanceof Error) {
    const mapped = PALLET_ERROR_MESSAGES[cause.message]
    if (mapped) return mapped
  }
  return fallback
}
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>托盘管理</h1>
        <p>托盘基础资料维护 · 物理尺寸与载重主数据</p>
      </div>
      <div class="page-actions">
        <IndustrialButton
          variant="primary"
          :disabled="!saveGate.allowed"
          :disabled-reason="saveGate.disabledReason"
          @click="openCreate"
        >
          新建托盘
        </IndustrialButton>
      </div>
    </header>

    <section class="pallet-toolbar" aria-label="托盘资料筛选">
      <input v-model="search" maxlength="64" placeholder="搜索托盘编码或名称" @keyup.enter="applyFilters" />
      <DictSelect v-model="area" type-code="PalletArea" placeholder="全部区域" clearable />
      <DictSelect v-model="status" type-code="PalletStatus" placeholder="全部状态" clearable />
      <IndustrialButton :busy="loading" @click="applyFilters">查询</IndustrialButton>
    </section>

    <article v-if="command" class="card command-state">
      <div>
        <strong>{{ formatCommandTitle(command.commandType) }}</strong>
        <small class="mono">指令标识：{{ command.commandId }}</small>
      </div>
      <StatusTag
        :tone="
          command.state === 'Completed'
            ? 'success'
            : ['Failed', 'Rejected', 'TimedOut', 'Unknown'].includes(command.state)
              ? 'danger'
              : 'warning'
        "
        :label="formatCommandState(command.state)"
      />
    </article>

    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>

    <article class="card">
      <header class="card__head">托盘基础资料</header>
      <div v-if="loading" class="empty-state">正在加载托盘资料…</div>
      <DataTable v-else :columns="columns" :rows="rows" row-key="id">
        <template #cell-code="{ row }">
          <span class="mono">{{ row.code }}</span>
        </template>
        <template #cell-area="{ row }">
          <DictTag type-code="PalletArea" :value="row.area" />
        </template>
        <template #cell-dimensionsDisplay="{ row }">
          <span :class="{ 'muted-spec': row.lengthMm === null }">
            {{ formatDimensions(row) }}
          </span>
        </template>
        <template #cell-maxLoadKg="{ row }">
          <span :class="{ 'muted-spec': row.maxLoadKg === null }">
            {{ formatMaxLoad(row) }}
          </span>
        </template>
        <template #cell-status="{ row }">
          <DictTag type-code="PalletStatus" :value="row.status" />
        </template>
        <template #cell-notes="{ row }">
          <span>{{ row.notes || '—' }}</span>
        </template>
        <template #cell-updatedAt="{ row }">
          <span class="mono">{{ formatTimestamp(row.updatedAt) }}</span>
        </template>
        <template #cell-actions="{ row }">
          <div class="row-actions">
            <IndustrialButton
              size="sm"
              :disabled="!saveGate.allowed"
              :disabled-reason="saveGate.disabledReason"
              @click="openEdit(row)"
            >
              编辑
            </IndustrialButton>
            <IndustrialButton
              v-if="row.status === 'Active'"
              size="sm"
              variant="danger"
              :busy="saving"
              :disabled="!saveGate.allowed"
              :disabled-reason="saveGate.disabledReason"
              @click="toggleStatus(row)"
            >
              停用
            </IndustrialButton>
            <IndustrialButton
              v-else
              size="sm"
              variant="primary"
              :busy="saving"
              :disabled="!saveGate.allowed"
              :disabled-reason="saveGate.disabledReason"
              @click="toggleStatus(row)"
            >
              启用
            </IndustrialButton>
            <IndustrialButton
              size="sm"
              variant="danger"
              :disabled="!deleteGate.allowed || row.status === 'Active'"
              :disabled-reason="
                row.status === 'Active' ? '请先停用托盘后再删除。' : deleteGate.disabledReason
              "
              @click="openDelete(row)"
            >
              删除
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
    </article>

    <PalletEditorDialog
      :open="editorOpen"
      :pallet="selected"
      :busy="saving"
      :error="saveError"
      @close="editorOpen = false"
      @save="save"
    />

    <HighRiskConfirmDialog
      :open="deleteDialogOpen"
      title="删除托盘资料"
      :target="palletToDelete ? `${palletToDelete.code}（${palletToDelete.name}）` : ''"
      :current-state="palletToDelete?.status === 'Active' ? '启用' : '停用'"
      impact="物理删除该停用状态的托盘基础资料记录，此操作不可撤销。"
      :requires-reason="false"
      default-reason="删除托盘"
      :external-error="deleteError"
      :extra-blocked-reason="deleting ? '正在执行删除与对账…' : null"
      @close="deleteDialogOpen = false"
      @confirm="confirmDelete"
    />
  </div>
</template>

<style scoped>
.row-actions {
  display: flex;
  align-items: center;
  gap: 6px;
}

.pallet-toolbar {
  display: grid;
  grid-template-columns: minmax(220px, 1fr) 180px 180px auto;
  gap: 8px;
  margin-bottom: 10px;
}

.pallet-toolbar input,
.pallet-toolbar select {
  min-height: var(--dps-touch);
  padding: 8px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.muted-spec {
  color: var(--dps-muted);
}

.inline-alert {
  margin-bottom: 10px;
  padding: 9px 12px;
  color: var(--dps-danger);
  background: color-mix(in srgb, var(--dps-danger) 8%, transparent);
  border: 1px solid color-mix(in srgb, var(--dps-danger) 30%, var(--dps-border));
}

.pager {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 8px;
  padding: 9px 10px;
  border-top: 1px solid var(--dps-border);
}

.pager span {
  margin-right: auto;
  color: var(--dps-muted);
  font-family: var(--dps-font-mono);
}

.command-state {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 10px;
  padding: 10px 12px;
  border-left: 3px solid var(--dps-warning);
}

.command-state strong,
.command-state small {
  display: block;
}

.command-state small {
  margin-top: 3px;
  color: var(--dps-muted);
}

@media (width <= 1100px) {
  .pallet-toolbar {
    grid-template-columns: 1fr 1fr;
  }
}
</style>
