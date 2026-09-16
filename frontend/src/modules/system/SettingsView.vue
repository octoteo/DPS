<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useSafeI18n } from '@/i18n'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { DeploymentSettings, SystemConfig, SystemConfigs } from '@/contracts/production'
import {
  formatProblemCode,
  formatCommandState,
  toSupportedLocale,
  type SupportedLocale,
} from '@/utils/formatters'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const { t, locale } = useSafeI18n()
const currentLocale = computed<SupportedLocale>(() => toSupportedLocale(locale.value))
const runtime = useRuntimeStore()
const configs = ref<SystemConfigs | null>(null)
const deployment = ref<DeploymentSettings | null>(null)
const loading = ref(false)
const submitting = ref(false)
const error = ref<string | null>(null)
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

const deploymentUnavailableReason = '部署参数查询需要 System.Read 权限；当前账号无法查看部署生效值。'

const deploymentSections = computed(() => {
  const settings = deployment.value
  if (!settings) return []
  return [
    {
      title: '安全与会话',
      fields: [
        { label: '传输模式', value: settings.transportMode },
        { label: '会话时长默认（分钟）', value: String(settings.sessionLifetimeMinutesDefault) },
      ],
    },
    {
      title: '运行时队列',
      fields: [
        { label: '生产队列容量', value: String(settings.runtimeQueueCapacity) },
        { label: '执行队列容量', value: String(settings.executionQueueCapacity) },
        { label: 'Outbox 批大小', value: String(settings.outboxBatchSize) },
        { label: 'Outbox 轮询间隔 ms', value: String(settings.outboxPollIntervalMilliseconds) },
      ],
    },
    {
      title: '设备通信',
      fields: [
        { label: '默认请求超时 ms', value: String(settings.communicationDefaultTimeoutMs) },
        { label: '重连最小间隔 ms', value: String(settings.communicationReconnectMinMs) },
        { label: '重连最大间隔 ms', value: String(settings.communicationReconnectMaxMs) },
      ],
    },
    {
      title: '持久化与发布',
      fields: [
        { label: '数据库忙超时 s', value: String(settings.persistenceBusyTimeoutSeconds) },
        { label: 'Server Release', value: settings.serverReleaseId },
        { label: 'HMI Release', value: settings.hmiReleaseId },
        { label: 'API Contract', value: settings.apiContractVersion },
        { label: 'Realtime Contract', value: settings.realtimeContractVersion },
      ],
    },
    {
      title: '现场工艺约束',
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

async function loadConfigs(): Promise<void> {
  const generation = ++requestGeneration
  try {
    const projection = await services.query.systemConfigs({
      page: 1,
      pageSize: 200,
      ...(groupFilter.value.trim() ? { group: groupFilter.value.trim() } : {}),
      ...(searchFilter.value.trim() ? { search: searchFilter.value.trim() } : {}),
    })
    if (generation !== requestGeneration) return
    configs.value = projection
    error.value = null
  } catch {
    if (generation === requestGeneration) error.value = '系统参数查询失败，列表以最后投影为准'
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
  if (!createForm.code.trim()) return '必须填写参数编码'
  if (!createForm.name.trim()) return '必须填写参数名称'
  return null
}

function editFormBlockedReason(): string | null {
  if (!editForm.name.trim()) return '必须填写参数名称'
  return null
}

function editDisabledReason(): string | null {
  if (submitting.value) return '参数命令正在处理'
  return saveGate.value.disabledReason ?? null
}

function deleteDisabledReason(config: SystemConfig): string | null {
  if (config.isSystem) return '内置参数不可删除，可清空其值'
  if (submitting.value) return '参数命令正在处理'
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
  error.value = null
  const generation = ++commandGeneration
  try {
    await services.auth.refreshAntiforgery()
    const receipt = await services.commands.submit(
      commandType,
      {
        commandId: crypto.randomUUID(),
        reason: options.reason,
        ...(options.expectedVersion === undefined ? {} : { expectedVersion: options.expectedVersion }),
        clientTimestamp: new Date().toISOString(),
        payload,
      },
      { targetStateEvidence: true },
    )
    command.value = await reconcile(receipt.commandId, generation)
    if (command.value.state !== 'Completed') {
      error.value = `${command.value.failureCode ?? command.value.state}：${command.value.failureDetail ?? '结果需要人工对账。'}`
    }
    await loadConfigs()
  } catch (cause) {
    if (generation === commandGeneration) {
      error.value =
        cause instanceof ApplicationError
          ? formatProblemCode(cause.problem, currentLocale.value)
          : `${commandType} 失败`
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
          ＋ 新增参数
        </IndustrialButton>
        <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
      </div>
    </header>
    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>
    <p v-else-if="command?.state === 'Completed'" class="inline-success" role="status">
      {{ command.commandType }} {{ formatCommandState('Completed', currentLocale) }} ·
      <span class="mono">{{ command.commandId }}</span>
    </p>

    <section class="card">
      <div class="card__head">
        系统参数（在线可改 · 共 {{ configs?.total ?? 0 }} 项）
        <div class="filter-row">
          <input
            v-model="groupFilter"
            class="filter-input"
            placeholder="按分组过滤（如 security）"
            @change="loadConfigs"
          />
          <input
            v-model="searchFilter"
            class="filter-input"
            placeholder="按编码/名称搜索"
            @change="loadConfigs"
          />
          <IndustrialButton :busy="loading" @click="loadConfigs"> 查询 </IndustrialButton>
        </div>
      </div>
      <div class="table-responsive">
        <table class="config-table" :aria-busy="loading">
          <thead>
            <tr>
              <th>编码</th>
              <th>名称</th>
              <th>当前值</th>
              <th>分组</th>
              <th>类型</th>
              <th>版本</th>
              <th>备注</th>
              <th>操作</th>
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
                  :label="config.isSystem ? '内置' : '自定义'"
                />
              </td>
              <td class="mono">v{{ config.version }}</td>
              <td class="remark-cell">{{ config.remark ?? '—' }}</td>
              <td>
                <div class="action-cell">
                  <IndustrialButton
                    :busy="submitting && editTarget?.code === config.code"
                    :disabled="Boolean(editDisabledReason())"
                    :disabled-reason="editDisabledReason()"
                    @click="openEdit(config)"
                  >
                    编辑
                  </IndustrialButton>
                  <IndustrialButton
                    variant="danger"
                    :disabled="Boolean(deleteDisabledReason(config))"
                    :disabled-reason="deleteDisabledReason(config)"
                    @click="deleteTarget = config"
                  >
                    删除
                  </IndustrialButton>
                </div>
              </td>
            </tr>
            <tr v-if="!configs || configs.items.length === 0">
              <td colspan="8" class="empty-state">没有匹配的系统参数</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <section class="card">
      <div class="card__head">部署参数（appsettings 生效值 · 只读）</div>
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
      <p class="boundary-note">
        部署参数（工艺基准/调度策略/通信与持久化事实）由部署配置文件持有，运行时不提供在线写入口；
        修改走受控变更流程。系统参数（上表）在线修改经审计命令管道。
      </p>
    </section>

    <HighRiskConfirmDialog
      :open="createOpen"
      title="新增系统参数"
      :target="createForm.code || '新参数'"
      current-state="创建后立即可被消费方读取；消费方对缺失/非法值回落部署默认"
      impact="新增自定义参数（非内置）；编码创建后不可变，删除需再次执行高风险命令。"
      :extra-blocked-reason="createFormBlockedReason()"
      requires-reason
      requires-reauthentication
      @close="createOpen = false"
      @confirm="submitCreate"
    >
      <label class="dialog-field">
        <span>参数编码（点分标识，创建后不可变，如 hmi.report.pageSize）</span>
        <input v-model="createForm.code" maxlength="128" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>参数名称</span>
        <input v-model="createForm.name" maxlength="64" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>参数值（字符串存储，消费方按类型解析）</span>
        <input v-model="createForm.value" maxlength="512" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>分组编码（可选）</span>
        <input v-model="createForm.groupCode" maxlength="64" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>排序（可选，默认 100）</span>
        <input v-model.number="createForm.orderNo" type="number" min="0" max="9999" />
      </label>
      <label class="dialog-field">
        <span>备注（可选）</span>
        <input v-model="createForm.remark" maxlength="256" autocomplete="off" />
      </label>
    </HighRiskConfirmDialog>

    <HighRiskConfirmDialog
      :open="editTarget !== null"
      title="编辑系统参数"
      :target="editTarget ? `${editTarget.code}（v${editTarget.version}）` : 'Unknown'"
      :current-state="
        editTarget
          ? `${editTarget.name} = ${editTarget.value ?? '（空）'}${editTarget.isSystem ? ' · 内置参数（编码/分组保持不变）' : ''}`
          : 'Unknown'
      "
      impact="修改立即生效并写透消费缓存；expectedVersion 必须命中当前版本（乐观并发）。"
      :extra-blocked-reason="editFormBlockedReason()"
      requires-reason
      requires-reauthentication
      @close="editTarget = null"
      @confirm="submitEdit"
    >
      <label class="dialog-field">
        <span>参数名称</span>
        <input v-model="editForm.name" maxlength="64" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>参数值（字符串存储，消费方按类型解析；留空表示清除）</span>
        <input v-model="editForm.value" maxlength="512" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>备注（可选）</span>
        <input v-model="editForm.remark" maxlength="256" autocomplete="off" />
      </label>
    </HighRiskConfirmDialog>

    <HighRiskConfirmDialog
      :open="deleteTarget !== null"
      title="删除系统参数"
      :target="deleteTarget ? `${deleteTarget.code}（v${deleteTarget.version}）` : 'Unknown'"
      :current-state="
        deleteTarget ? `${deleteTarget.name} = ${deleteTarget.value ?? '（空）'} · 自定义参数` : 'Unknown'
      "
      impact="删除后消费方立即回落部署默认值（fail-closed）；不可撤销，需重建参数。"
      requires-reason
      requires-reauthentication
      @close="deleteTarget = null"
      @confirm="submitDelete"
    />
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
  color: var(--dps-muted);
  font-weight: 600;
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
  overflow-x: auto;
  -webkit-overflow-scrolling: touch;
}
</style>
