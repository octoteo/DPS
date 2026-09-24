<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import DataTable from '@/components/DataTable.vue'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { Material, MaterialSavePayload } from '@/contracts/domain'
import { useCommandGate } from '@/security/use-command-gate'
import MaterialDetailDrawer from './MaterialDetailDrawer.vue'
import MaterialEditorDialog from './MaterialEditorDialog.vue'

type MaterialRow = Material & { actions?: unknown }

const services = useServices()
const rows = ref<MaterialRow[]>([])
const loading = ref(false)
const error = ref<string | null>(null)
const page = ref(1)
const pageSize = 50
const total = ref(0)
const kind = ref<'' | Material['kind']>('')
const status = ref<'' | Material['status']>('')
const search = ref('')

const editorOpen = ref(false)
const selected = ref<Material | null>(null)
const saving = ref(false)
const saveError = ref<string | null>(null)

const drawerOpen = ref(false)
const detailMaterialId = ref<string | null>(null)

const deleteDialogOpen = ref(false)
const materialToDelete = ref<Material | null>(null)
const deleting = ref(false)
const deleteError = ref<string | null>(null)

const command = ref<CommandStatus | null>(null)
const saveGate = useCommandGate('Material.Save', { targetStateEvidence: true })
const deleteGate = useCommandGate('Material.Delete', { targetStateEvidence: true })
const importGate = useCommandGate('Material.Import')
let requestGeneration = 0
let reconcileGeneration = 0

const pageStart = computed(() => (total.value === 0 ? 0 : (page.value - 1) * pageSize + 1))
const pageEnd = computed(() => Math.min(total.value, page.value * pageSize))
const hasNext = computed(() => page.value * pageSize < total.value)
const columns: { key: Extract<keyof MaterialRow, string>; label: string }[] = [
  { key: 'code', label: '物料编码' },
  { key: 'name', label: '物料名称' },
  { key: 'spec', label: '规格型号' },
  { key: 'kind', label: '类型' },
  { key: 'dimensionsMm', label: '包装尺寸 L×W×H' },
  { key: 'barcode', label: 'Barcode / GTIN' },
  { key: 'status', label: '状态' },
  { key: 'palletizingEligibility', label: '码垛资格' },
  { key: 'version', label: 'Version' },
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
    const result = await services.query.materials({
      page: page.value,
      pageSize,
      ...(kind.value ? { kind: kind.value } : {}),
      ...(status.value ? { status: status.value } : {}),
      ...(search.value.trim() ? { search: search.value.trim() } : {}),
    })
    if (generation !== requestGeneration) return
    rows.value = result.items
    total.value = result.total
  } catch (cause) {
    if (generation === requestGeneration) error.value = message(cause, '物料查询失败')
  } finally {
    if (generation === requestGeneration) loading.value = false
  }
}

function applyFilters(): void {
  page.value = 1
  void load()
}
function movePage(delta: number): void {
  page.value += delta
  void load()
}
function openCreate(): void {
  selected.value = null
  saveError.value = null
  command.value = null
  editorOpen.value = true
}
function openEdit(material: Material): void {
  selected.value = material
  saveError.value = null
  command.value = null
  editorOpen.value = true
}
function openDetail(material: Material): void {
  detailMaterialId.value = material.id
  drawerOpen.value = true
}
function openDelete(material: Material): void {
  materialToDelete.value = material
  deleteError.value = null
  deleteDialogOpen.value = true
}

const deactivateDialogOpen = ref(false)
const materialToDeactivate = ref<Material | null>(null)
const deactivating = ref(false)
const deactivateError = ref<string | null>(null)

function openDeactivate(material: Material): void {
  materialToDeactivate.value = material
  deactivateError.value = null
  deactivateDialogOpen.value = true
}

async function confirmDeactivate(reason: string): Promise<void> {
  if (!materialToDeactivate.value || deactivating.value) return
  deactivating.value = true
  deactivateError.value = null
  const target = materialToDeactivate.value
  const payload: MaterialSavePayload = {
    materialId: target.id,
    code: target.code,
    name: target.name,
    spec: target.spec ?? null,
    kind: target.kind,
    status: 'Inactive',
    lengthMm: target.dimensionsMm?.length ?? target.lengthMm ?? null,
    widthMm: target.dimensionsMm?.width ?? target.widthMm ?? null,
    heightMm: target.dimensionsMm?.height ?? target.heightMm ?? null,
    unitOfMeasure: target.unitOfMeasure,
    barcode: target.barcode ?? null,
    gtin: target.gtin ?? null,
    tareWeightKg: target.tareWeightKg ?? null,
    enabledForPalletizing: target.enabledForPalletizing,
    notes: target.notes ?? null,
  }
  const generation = ++reconcileGeneration
  try {
    await services.auth.refreshAntiforgery()
    const receipt = await services.commands.submit(
      'Material.Save',
      {
        commandId: crypto.randomUUID(),
        expectedVersion: target.version,
        clientTimestamp: new Date().toISOString(),
        reason,
        payload,
      },
      { targetStateEvidence: true },
    )
    command.value = {
      commandId: receipt.commandId,
      commandType: 'Material.Save',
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
      deactivateError.value = `${terminal.failureCode ?? terminal.state}：${terminal.failureDetail ?? '停用失败。'}`
      return
    }
    deactivateDialogOpen.value = false
    drawerOpen.value = false
    await load()
  } catch (cause) {
    if (generation === reconcileGeneration) deactivateError.value = message(cause, '停用失败')
  } finally {
    if (generation === reconcileGeneration) deactivating.value = false
  }
}

async function quickActivate(target: Material): Promise<void> {
  if (saving.value) return
  saving.value = true
  error.value = null
  const payload: MaterialSavePayload = {
    materialId: target.id,
    code: target.code,
    name: target.name,
    spec: target.spec ?? null,
    kind: target.kind,
    status: 'Active',
    lengthMm: target.dimensionsMm?.length ?? target.lengthMm ?? null,
    widthMm: target.dimensionsMm?.width ?? target.widthMm ?? null,
    heightMm: target.dimensionsMm?.height ?? target.heightMm ?? null,
    unitOfMeasure: target.unitOfMeasure,
    barcode: target.barcode ?? null,
    gtin: target.gtin ?? null,
    tareWeightKg: target.tareWeightKg ?? null,
    enabledForPalletizing: target.enabledForPalletizing,
    notes: target.notes ?? null,
  }
  const generation = ++reconcileGeneration
  try {
    await services.auth.refreshAntiforgery()
    const receipt = await services.commands.submit(
      'Material.Save',
      {
        commandId: crypto.randomUUID(),
        expectedVersion: target.version,
        clientTimestamp: new Date().toISOString(),
        reason: '快捷启用物料',
        payload,
      },
      { targetStateEvidence: true },
    )
    command.value = {
      commandId: receipt.commandId,
      commandType: 'Material.Save',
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
      error.value = `${terminal.failureCode ?? terminal.state}：${terminal.failureDetail ?? '启用失败。'}`
      return
    }
    await load()
  } catch (cause) {
    if (generation === reconcileGeneration) error.value = message(cause, '启用失败')
  } finally {
    if (generation === reconcileGeneration) saving.value = false
  }
}

async function confirmDelete(reason: string): Promise<void> {
  if (!materialToDelete.value || deleting.value) return
  deleting.value = true
  deleteError.value = null
  const target = materialToDelete.value
  const generation = ++reconcileGeneration
  try {
    await services.auth.refreshAntiforgery()
    const receipt = await services.commands.submit(
      'Material.Delete',
      {
        commandId: crypto.randomUUID(),
        expectedVersion: target.version,
        clientTimestamp: new Date().toISOString(),
        reason,
        payload: {
          materialId: target.id,
        },
      },
      { targetStateEvidence: true },
    )
    command.value = {
      commandId: receipt.commandId,
      commandType: 'Material.Delete',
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
      deleteError.value = `${terminal.failureCode ?? terminal.state}：${terminal.failureDetail ?? '删除失败。'}`
      return
    }
    deleteDialogOpen.value = false
    drawerOpen.value = false
    await load()
  } catch (cause) {
    if (generation === reconcileGeneration) deleteError.value = message(cause, 'Material.Delete 失败')
  } finally {
    if (generation === reconcileGeneration) deleting.value = false
  }
}

async function save(payload: MaterialSavePayload): Promise<void> {
  if (!saveGate.value.allowed) {
    saveError.value = saveGate.value.disabledReason ?? 'Material.Save 已阻断。'
    return
  }
  saving.value = true
  saveError.value = null
  command.value = null
  const generation = ++reconcileGeneration
  try {
    await services.auth.refreshAntiforgery()
    const receipt = await services.commands.submit(
      'Material.Save',
      {
        commandId: crypto.randomUUID(),
        ...(selected.value ? { expectedVersion: selected.value.version } : {}),
        clientTimestamp: new Date().toISOString(),
        payload,
      },
      { targetStateEvidence: true },
    )
    command.value = {
      commandId: receipt.commandId,
      commandType: 'Material.Save',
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
      saveError.value = `${terminal.failureCode ?? terminal.state}：${terminal.failureDetail ?? '需要人工对账。'}`
      return
    }
    await load()
    if (generation === reconcileGeneration) editorOpen.value = false
  } catch (cause) {
    if (generation === reconcileGeneration) saveError.value = message(cause, 'Material.Save 失败')
  } finally {
    if (generation === reconcileGeneration) saving.value = false
  }
}

async function reconcile(commandId: string, generation: number): Promise<CommandStatus> {
  for (let attempt = 0; attempt < 150; attempt += 1) {
    if (generation !== reconcileGeneration) throw new Error('Command reconciliation cancelled.')
    const current = await services.commands.get(commandId)
    command.value = current
    if (['Completed', 'Rejected', 'Failed', 'TimedOut', 'Cancelled', 'Unknown'].includes(current.state))
      return current
    await new Promise((resolve) => window.setTimeout(resolve, 100))
  }
  throw new Error(
    'Command reconciliation timed out; outcome is Unknown until Server reconciliation completes.',
  )
}

function dimensions(material: Material): string {
  const d = material.dimensionsMm
  return d ? `${String(d.length)} × ${String(d.width)} × ${String(d.height)} mm` : '—'
}
function message(cause: unknown, fallback: string): string {
  if (cause instanceof ApplicationError)
    return `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
  return cause instanceof Error ? cause.message : fallback
}
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>物料管理</h1>
        <p>FinishedGoods 与 Packaging 统一主数据 · 不猜测历史语义</p>
      </div>
      <div class="page-actions">
        <IndustrialButton
          :disabled="!saveGate.allowed"
          :disabled-reason="saveGate.disabledReason"
          @click="openCreate"
          >新建物料</IndustrialButton
        ><IndustrialButton variant="primary" disabled :disabled-reason="importGate.disabledReason"
          >导入 Dry Run</IndustrialButton
        >
      </div>
    </header>
    <section class="material-toolbar" aria-label="Material filters">
      <input
        v-model="search"
        maxlength="128"
        placeholder="搜索编码、名称或规格"
        @keyup.enter="applyFilters"
      /><select v-model="kind">
        <option value="">全部类型</option>
        <option value="FinishedGoods">FinishedGoods</option>
        <option value="Packaging">Packaging</option></select
      ><select v-model="status">
        <option value="">全部状态</option>
        <option value="Active">Active</option>
        <option value="Inactive">Inactive</option>
        <option value="NeedsMapping">NeedsMapping</option></select
      ><IndustrialButton :busy="loading" @click="applyFilters">查询</IndustrialButton>
    </section>
    <article v-if="command" class="card command-state">
      <div>
        <strong>{{ command.commandType }}</strong
        ><small class="mono">{{ command.commandId }} · {{ command.correlationId }}</small>
      </div>
      <StatusTag
        :tone="
          command.state === 'Completed'
            ? 'success'
            : ['Failed', 'Rejected', 'TimedOut', 'Unknown'].includes(command.state)
              ? 'danger'
              : 'warning'
        "
        :label="command.state"
      />
    </article>
    <article class="card">
      <header class="card__head">
        物料主数据 <span class="grow" /><StatusTag tone="info" label="Server Pagination" />
      </header>
      <div v-if="loading" class="empty-state">正在读取 Server Material Projection…</div>
      <div v-else-if="error" class="empty-state" role="alert">{{ error }}</div>
      <DataTable v-else :columns="columns" :rows="rows" row-key="id">
        <template #cell-code="{ row }">
          <button class="material-link" type="button" @click="openDetail(row)">
            {{ row.code }}
          </button>
        </template>
        <template #cell-spec="{ row }">
          <span>{{ row.spec || '—' }}</span>
        </template>
        <template #cell-dimensionsMm="{ row }">{{ dimensions(row) }}</template>
        <template #cell-kind="{ row }">
          <StatusTag :tone="row.kind === 'Packaging' ? 'warning' : 'info'" :label="row.kind" />
        </template>
        <template #cell-barcode="{ row }">
          <span class="mono">{{ row.barcode ?? row.gtin ?? '—' }}</span>
        </template>
        <template #cell-status="{ row }">
          <StatusTag
            :tone="row.status === 'Active' ? 'success' : row.status === 'NeedsMapping' ? 'danger' : 'neutral'"
            :label="row.status"
          />
        </template>
        <template #cell-palletizingEligibility="{ row }">
          <span :title="row.palletizingEligibility.disabledReason ?? undefined">
            <StatusTag
              :tone="row.palletizingEligibility.eligible ? 'success' : 'danger'"
              :label="
                row.palletizingEligibility.eligible
                  ? `Eligible · r${String(row.palletizingEligibility.capabilityRevision)}`
                  : (row.palletizingEligibility.code ?? 'Ineligible')
              "
            />
          </span>
        </template>
        <template #cell-actions="{ row }">
          <div class="row-actions">
            <IndustrialButton size="sm" @click="openDetail(row)">详情</IndustrialButton>
            <IndustrialButton size="sm" @click="openEdit(row)">编辑</IndustrialButton>
            <IndustrialButton
              v-if="row.status === 'Active'"
              size="sm"
              variant="danger"
              :disabled="!saveGate.allowed"
              :disabled-reason="saveGate.disabledReason"
              @click="openDeactivate(row)"
            >
              停用
            </IndustrialButton>
            <IndustrialButton
              v-else-if="row.status === 'Inactive'"
              size="sm"
              variant="primary"
              :disabled="!saveGate.allowed"
              :disabled-reason="saveGate.disabledReason"
              @click="quickActivate(row)"
            >
              启用
            </IndustrialButton>
            <IndustrialButton
              v-if="row.status === 'NeedsMapping'"
              size="sm"
              variant="danger"
              :disabled="!deleteGate.allowed"
              :disabled-reason="deleteGate.disabledReason"
              @click="openDelete(row)"
            >
              删除
            </IndustrialButton>
          </div>
        </template>
      </DataTable>
      <footer class="pager">
        <span>{{ pageStart }}–{{ pageEnd }} / {{ total }}</span
        ><IndustrialButton :disabled="page <= 1" disabled-reason="已是第一页。" @click="movePage(-1)"
          >上一页</IndustrialButton
        ><IndustrialButton :disabled="!hasNext" disabled-reason="已是最后一页。" @click="movePage(1)"
          >下一页</IndustrialButton
        >
      </footer>
    </article>
    <MaterialEditorDialog
      :open="editorOpen"
      :material="selected"
      :busy="saving"
      :error="saveError"
      @close="editorOpen = false"
      @save="save"
    />
    <MaterialDetailDrawer
      :open="drawerOpen"
      :material-id="detailMaterialId"
      @close="drawerOpen = false"
      @edit="
        (m) => {
          drawerOpen = false
          openEdit(m)
        }
      "
      @delete="(m) => openDelete(m)"
    />
    <HighRiskConfirmDialog
      :open="deleteDialogOpen"
      title="删除物料"
      :target="materialToDelete?.code ?? ''"
      :current-state="materialToDelete?.status ?? ''"
      impact="物理删除该草稿态物料。该操作不可撤销。"
      requires-reason
      default-reason="删除草稿物料"
      :external-error="deleteError"
      :extra-blocked-reason="deleting ? '正在执行删除与对账...' : null"
      @close="deleteDialogOpen = false"
      @confirm="confirmDelete"
    />
    <HighRiskConfirmDialog
      :open="deactivateDialogOpen"
      title="停用物料"
      :target="materialToDeactivate?.code ?? ''"
      :current-state="materialToDeactivate?.status ?? ''"
      impact="停用物料将联动使关联已发布配方版本失效（进入 NeedsRevalidation 状态）。"
      requires-reason
      default-reason="业务停用物料"
      :external-error="deactivateError"
      :extra-blocked-reason="deactivating ? '正在执行停用与对账...' : null"
      @close="deactivateDialogOpen = false"
      @confirm="confirmDeactivate"
    />
  </div>
</template>

<style scoped>
.grow {
  flex: 1;
}

.row-actions {
  display: flex;
  align-items: center;
  gap: 6px;
}

.material-toolbar {
  display: grid;
  grid-template-columns: minmax(220px, 1fr) 180px 180px auto;
  gap: 8px;
  margin-bottom: 10px;
}

.material-toolbar input,
.material-toolbar select {
  min-height: var(--dps-touch);
  padding: 8px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.material-link {
  padding: 0;
  color: var(--dps-info);
  background: transparent;
  border: 0;
  font: 700 12px var(--dps-font-mono);
  cursor: pointer;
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
  .material-toolbar {
    grid-template-columns: 1fr 1fr;
  }
}
</style>
