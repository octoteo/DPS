<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useServices } from '@/app/use-services'
import { useSubscriptionStore, setSubscriptionQueryClient } from '@/stores/subscription.store'
import type { SubscriptionItem, SubscriptionDetailResponse } from '@/contracts/subscriptions'
import SubscriptionConfigDialog from './SubscriptionConfigDialog.vue'

const props = defineProps<{
  initialDeviceId?: string
}>()

const emit = defineEmits<{
  'view-detail': [subscriptionId: string]
  'execute-save-draft': [payload: { deviceId: string; publishIntervalMs: number; samplingIntervalMs: number }]
}>()

const services = useServices()
setSubscriptionQueryClient(services.query)
const store = useSubscriptionStore()

const search = ref('')
const statusFilter = ref('')
const deviceFilter = ref('')
const page = ref(1)
const pageSize = ref(20)

// 快速配置弹窗
const configDialogOpen = ref(false)
const selectedSubscription = ref<SubscriptionDetailResponse | null>(null)

const metrics = computed(() => store.metrics)
const items = computed(() => store.items)
const total = computed(() => store.overview?.total || 0)
const loading = computed(() => store.loading)
const error = computed(() => store.error)

onMounted(async () => {
  if (props.initialDeviceId) {
    deviceFilter.value = props.initialDeviceId
  }
  await load()
})

watch(
  () => props.initialDeviceId,
  async (newVal) => {
    if (newVal) {
      deviceFilter.value = newVal
      page.value = 1
      await load()
    }
  },
)

async function load() {
  await store.fetchOverview({
    page: page.value,
    pageSize: pageSize.value,
    keyword: search.value,
    status: statusFilter.value,
    deviceId: deviceFilter.value,
  })
}

function handleSearch() {
  page.value = 1
  void load()
}

function clearDeviceFilter() {
  deviceFilter.value = ''
  handleSearch()
}

async function openConfig(sub: SubscriptionItem) {
  const detail = await store.loadDetail(sub.subscriptionId)
  selectedSubscription.value = detail || {
    ...sub,
    keepAliveCount: 10,
    lifetimeCount: 30,
    maxNotificationsPerPublish: 1000,
  }
  configDialogOpen.value = true
}

async function handleSaveConfig(payload: {
  deviceId: string
  publishIntervalMs: number
  samplingIntervalMs: number
}) {
  emit('execute-save-draft', payload)
  configDialogOpen.value = false
  await load()
}

function getStatusTone(status: string) {
  switch (status) {
    case 'NormalCollecting':
      return 'success'
    case 'PartialAbnormal':
    case 'Connecting':
    case 'Creating':
      return 'warning'
    case 'Faulted':
      return 'danger'
    case 'Stale':
      return 'warning'
    case 'Unestablished':
    case 'Closed':
    default:
      return 'neutral'
  }
}
</script>

<template>
  <div class="subscription-management-tab">
    <!-- 顶部 4 个核心 KPI 卡片（受关键字/设备过滤，不受状态单选过滤） -->
    <section class="grid kpis-bar">
      <article class="card kpi">
        <div class="kpi__label">计划订阅总数</div>
        <div class="kpi__value">{{ metrics.totalPlanned }}</div>
        <span class="kpi__unit">条连接</span>
      </article>
      <article class="card kpi">
        <div class="kpi__label">已建立订阅</div>
        <div class="kpi__value text-success">{{ metrics.establishedCount }}</div>
        <span class="kpi__unit">条在线</span>
      </article>
      <article class="card kpi">
        <div class="kpi__label">有异常订阅</div>
        <div class="kpi__value text-danger">{{ metrics.abnormalCount }}</div>
        <span class="kpi__unit">项需排查</span>
      </article>
      <article class="card kpi">
        <div class="kpi__label">未建立订阅</div>
        <div class="kpi__value text-muted">{{ metrics.unestablishedCount }}</div>
        <span class="kpi__unit">待生效</span>
      </article>
    </section>

    <!-- 检索与工具栏 -->
    <section class="card filter-bar">
      <div class="filter-controls">
        <input
          v-model="search"
          type="search"
          class="dps-input search-input"
          placeholder="搜索订阅名称、端点或设备编号…"
          @keyup.enter="handleSearch"
        />
        <select v-model="statusFilter" class="dps-select" @change="handleSearch">
          <option value="">全部采集状态</option>
          <option value="NormalCollecting">正常采集</option>
          <option value="PartialAbnormal">部分异常</option>
          <option value="Unestablished">未建立</option>
          <option value="Faulted">采集故障</option>
          <option value="Connecting">连接中</option>
          <option value="Creating">建立中</option>
          <option value="Stale">数据失鲜</option>
          <option value="Closed">已关闭</option>
        </select>
        <IndustrialButton :busy="loading" @click="handleSearch">查询</IndustrialButton>
        <IndustrialButton v-if="deviceFilter" tone="neutral" @click="clearDeviceFilter">
          清除设备定位 ({{ deviceFilter }})
        </IndustrialButton>
      </div>
    </section>

    <!-- 异常状态展示 -->
    <article v-if="error" class="card empty-state" role="alert">
      <div>
        <StatusTag tone="danger" label="查询失败" />
        <p>{{ error }}</p>
        <IndustrialButton @click="load">重试</IndustrialButton>
      </div>
    </article>

    <article v-else-if="loading && items.length === 0" class="card empty-state">
      正在读取 OPC UA 订阅数据…
    </article>

    <article v-else-if="items.length === 0" class="card empty-state">未查询到匹配的计划订阅记录。</article>

    <!-- 订阅数据表格 -->
    <section v-else class="card table-card">
      <div class="table-container">
        <table class="dps-table">
          <thead>
            <tr>
              <th>订阅名称</th>
              <th>终结点地址 (Endpoint)</th>
              <th>关联逻辑设备</th>
              <th style="width: 110px">采集状态</th>
              <th style="width: 120px">监控点位</th>
              <th style="width: 90px">发布周期</th>
              <th style="width: 160px">最近发布时间</th>
              <th style="width: 140px">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="sub in items" :key="sub.subscriptionId">
              <td>
                <strong>{{ sub.subscriptionName }}</strong>
                <div v-if="sub.hasPendingDraft" class="draft-badge-row">
                  <span class="draft-tag">包含未生效草稿</span>
                </div>
              </td>
              <td>
                <code>{{ sub.endpointUrl }}</code>
              </td>
              <td>
                <div class="devices-wrap">
                  <span
                    v-for="d in sub.associatedDevices"
                    :key="d.deviceId"
                    class="device-chip"
                    :class="{ 'device-chip--draft': d.hasDraft }"
                  >
                    {{ d.deviceName }} ({{ d.deviceId }})
                  </span>
                </div>
              </td>
              <td>
                <StatusTag :tone="getStatusTone(sub.status)" :label="sub.statusText" />
              </td>
              <td>
                <span>{{ sub.activePointsCount }} / {{ sub.totalPointsCount }} 点</span>
              </td>
              <td>{{ sub.publishingIntervalMs }} ms</td>
              <td>{{ sub.lastPublishTimeUtc || '-' }}</td>
              <td>
                <div class="row-actions">
                  <IndustrialButton @click="emit('view-detail', sub.subscriptionId)">
                    查看详情
                  </IndustrialButton>
                  <IndustrialButton @click="openConfig(sub)"> 配置订阅 </IndustrialButton>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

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

    <!-- 配置订阅弹窗 -->
    <SubscriptionConfigDialog
      :open="configDialogOpen"
      :subscription="selectedSubscription"
      @close="configDialogOpen = false"
      @save="handleSaveConfig"
    />
  </div>
</template>

<style scoped>
.subscription-management-tab {
  box-sizing: border-box;
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.kpis-bar {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 1rem;
}

.kpi {
  padding: 1.25rem;
  display: flex;
  flex-direction: column;
  gap: 0.375rem;
  background: #fff;
}

.kpi__label {
  font-size: 0.8125rem;
  color: #64748b;
  font-weight: 500;
}

.kpi__value {
  font-size: 1.875rem;
  font-weight: 700;
  color: #0f172a;
  line-height: 1;
}

.kpi__unit {
  font-size: 0.75rem;
  color: #94a3b8;
}

.text-success {
  color: #16a34a !important;
}

.text-danger {
  color: #dc2626 !important;
}

.text-muted {
  color: #64748b !important;
}

.filter-bar {
  padding: 1rem 1.25rem;
}

.filter-controls {
  display: flex;
  gap: 0.75rem;
  align-items: center;
  flex-wrap: wrap;
}

.search-input {
  min-width: 260px;
}

.table-card {
  flex: 1;
  min-height: 220px;
  display: flex;
  flex-direction: column;
  padding: 0;
  overflow: hidden;
}

.table-container {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.dps-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.8125rem;
  text-align: left;
}

.dps-table th {
  position: sticky;
  top: 0;
  z-index: 2;
  background: #f8fafc;
  color: #475569;
  font-weight: 600;
  padding: 0.75rem 1rem;
  border-bottom: 1px solid #e2e8f0;
  white-space: nowrap;
}

.dps-table td {
  padding: 0.75rem 1rem;
  border-bottom: 1px solid #f1f5f9;
  color: #1e293b;
}

.devices-wrap {
  display: flex;
  gap: 0.375rem;
  flex-wrap: wrap;
}

.device-chip {
  background: #f1f5f9;
  padding: 0.125rem 0.5rem;
  border-radius: 4px;
  font-size: 0.75rem;
  color: #334155;
  border: 1px solid #e2e8f0;
}

.device-chip--draft {
  border-color: #f59e0b;
  background: #fffbeb;
  color: #b45309;
}

.draft-badge-row {
  margin-top: 0.25rem;
}

.draft-tag {
  background: #fef3c7;
  color: #b45309;
  font-size: 0.6875rem;
  padding: 0.125rem 0.375rem;
  border-radius: 3px;
  font-weight: 600;
}

.row-actions {
  display: flex;
  gap: 0.5rem;
}

.pager {
  flex-shrink: 0;
  padding: 0.875rem 1.25rem;
  border-top: 1px solid #e2e8f0;
  display: flex;
  justify-content: flex-end;
}

.empty-state {
  padding: 3rem 1.5rem;
  text-align: center;
  color: #64748b;
}
</style>
