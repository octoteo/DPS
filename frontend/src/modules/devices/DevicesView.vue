<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useServices } from '@/app/use-services'
import { useToast } from '@/app/use-toast'
import DeviceLedgerTab from './DeviceLedgerTab.vue'
import SubscriptionManagementTab from './subscriptions/SubscriptionManagementTab.vue'
import SubscriptionDetailView from './subscriptions/SubscriptionDetailView.vue'
import { formatCommandError, resyncCoordinatorSafely, submitAndReconcile } from '@/utils/command-reconcile'

type MainTab = 'ledger' | 'subscriptions'

const route = typeof useRoute === 'function' ? useRoute() : undefined
const router = typeof useRouter === 'function' ? useRouter() : undefined
const services = useServices()

const currentTab = ref<MainTab>('ledger')
const activeSubscriptionId = ref<string | null>(null)
const filterDeviceId = ref<string>('')
const toast = useToast()

onMounted(() => {
  syncFromRoute()
})

watch(
  () => route?.query,
  () => {
    syncFromRoute()
  },
)

function syncFromRoute() {
  if (route?.query.tab === 'subscriptions') {
    currentTab.value = 'subscriptions'
    if (typeof route.query.subId === 'string' && route.query.subId) {
      activeSubscriptionId.value = route.query.subId
    } else {
      activeSubscriptionId.value = null
    }
    if (typeof route.query.deviceId === 'string' && route.query.deviceId) {
      filterDeviceId.value = route.query.deviceId
    }
  } else {
    currentTab.value = 'ledger'
    activeSubscriptionId.value = null
  }
}

function switchTab(tab: MainTab) {
  currentTab.value = tab
  activeSubscriptionId.value = null
  if (router && route) {
    void router.push({
      query: { ...route.query, tab, subId: undefined, deviceId: undefined },
    })
  }
}

function handleViewSubscription(deviceId: string) {
  currentTab.value = 'subscriptions'
  filterDeviceId.value = deviceId
  activeSubscriptionId.value = null
  if (router && route) {
    void router.push({
      query: { ...route.query, tab: 'subscriptions', deviceId },
    })
  }
}

function handleViewDetail(subscriptionId: string) {
  activeSubscriptionId.value = subscriptionId
  if (router && route) {
    void router.push({
      query: { ...route.query, tab: 'subscriptions', subId: subscriptionId },
    })
  }
}

function handleBackToList() {
  activeSubscriptionId.value = null
  if (router && route) {
    void router.push({
      query: { ...route.query, tab: 'subscriptions', subId: undefined },
    })
  }
}

function showToast(msg: string) {
  toast.show(msg, { tone: msg.includes('失败') || msg.includes('未找到') ? 'danger' : 'success' })
}

// 调度命令执行
async function handleResync(subscriptionId: string) {
  try {
    await services.auth.refreshAntiforgery()
    const commandId = createUuid()
    await submitAndReconcile(
      services,
      'Observation.Resynchronize',
      {
        commandId,
        reason: '操作员触发重新同步订阅基线',
        clientTimestamp: new Date().toISOString(),
        payload: { subscriptionId },
      },
      { prerequisites: { targetStateEvidence: true } },
    )
    await resyncCoordinatorSafely(services, 'Observation resynchronized')
    showToast(`订阅 ${subscriptionId} 重新同步已完成。`)
  } catch (err) {
    showToast(`重新同步失败: ${formatCommandError(err)}`)
  }
}

async function handleRebuild(payload: { subscriptionId: string; reason?: string | undefined } | string) {
  const subId = typeof payload === 'string' ? payload : payload.subscriptionId
  const opReason =
    typeof payload === 'string'
      ? '操作员确认重建底层采集资源'
      : payload.reason?.trim() || '操作员确认重建底层采集资源'
  try {
    await services.auth.refreshAntiforgery()
    const commandId = createUuid()
    await submitAndReconcile(
      services,
      'Observation.Rebuild',
      {
        commandId,
        reason: opReason,
        clientTimestamp: new Date().toISOString(),
        payload: { subscriptionId: subId },
      },
      { prerequisites: { targetStateEvidence: true } },
    )
    await resyncCoordinatorSafely(services, 'Observation rebuilt')
    showToast(`订阅 ${subId} 采集资源重建成功。`)
  } catch (err) {
    showToast(`重建失败: ${formatCommandError(err)}`)
  }
}

async function handleDiscardDraft(deviceId: string) {
  try {
    await services.auth.refreshAntiforgery()
    const commandId = createUuid()
    await submitAndReconcile(
      services,
      'Device.LedgerDraftDiscard',
      {
        commandId,
        reason: '操作员放弃未生效设备草稿',
        clientTimestamp: new Date().toISOString(),
        payload: { deviceId },
      },
      { prerequisites: { targetStateEvidence: true } },
    )
    await resyncCoordinatorSafely(services, 'Device ledger draft discarded')
    showToast(`设备 ${deviceId} 的未生效草稿已成功撤销，并已恢复为当前激活运行配置。`)
  } catch (err) {
    showToast(`放弃草稿失败: ${formatCommandError(err)}`)
  }
}

async function handleSaveDraft(payload: {
  deviceId: string
  publishIntervalMs: number
  samplingIntervalMs: number
}) {
  try {
    // 读取现有设备台账草稿
    const pageRes = await services.query.deviceLedger({ search: payload.deviceId })
    const existing = pageRes.items.find((d) => d.deviceId === payload.deviceId)
    if (!existing) {
      showToast(`未找到目标设备 ${payload.deviceId}`)
      return
    }

    const timingProfileObj = {
      publishIntervalMs: payload.publishIntervalMs,
      samplingIntervalMs: payload.samplingIntervalMs,
      queueSize: 10,
    }

    await services.auth.refreshAntiforgery()
    const commandId = createUuid()
    await submitAndReconcile(
      services,
      'Device.LedgerSave',
      {
        commandId,
        reason: '从订阅管理调整采集参数',
        clientTimestamp: new Date().toISOString(),
        expectedVersion: existing.revision,
        payload: {
          deviceId: existing.deviceId,
          name: existing.name,
          deviceType: existing.deviceType,
          deviceProfile: existing.deviceProfile,
          protocol: existing.protocol,
          connectionProfileJson: existing.connectionProfile,
          bindingProfileJson: existing.bindingProfile,
          timingProfileJson: JSON.stringify(timingProfileObj),
          enabled: existing.enabled,
          criticality: existing.criticality,
        },
      },
      { prerequisites: { targetStateEvidence: true } },
    )
    await resyncCoordinatorSafely(services, 'Device ledger draft saved')
    showToast(`设备 ${payload.deviceId} 的草稿配置已成功保存。`)
  } catch (err) {
    showToast(`保存草稿失败: ${formatCommandError(err)}`)
  }
}
</script>

<template>
  <div class="devices-view">
    <!-- 模块头部与主 Tab 栏 -->
    <header class="module-header">
      <div class="header-main">
        <h1 class="page-title">设备与通信管理</h1>
        <p class="page-subtitle">管理现场工业通信台账、参数草稿、激活生效与 OPC UA 原生订阅会话</p>
      </div>

      <nav class="module-nav-tabs">
        <button
          type="button"
          class="nav-tab-btn"
          :class="{ 'nav-tab-btn--active': currentTab === 'ledger' }"
          @click="switchTab('ledger')"
        >
          设备台账
        </button>
        <button
          type="button"
          class="nav-tab-btn"
          :class="{ 'nav-tab-btn--active': currentTab === 'subscriptions' }"
          @click="switchTab('subscriptions')"
        >
          订阅管理
        </button>
        <button type="button" class="nav-tab-btn" @click="router?.push('/device-logs')">设备日志</button>
      </nav>
    </header>

    <!-- 主工作区内容呈现 -->
    <main class="module-content">
      <!-- Tab 1: 设备台账 -->
      <section v-if="currentTab === 'ledger'" class="tab-content">
        <DeviceLedgerTab @view-subscription="handleViewSubscription" />
      </section>

      <!-- Tab 2: 订阅管理 -->
      <section v-else-if="currentTab === 'subscriptions'" class="tab-content">
        <!-- 详情视图 -->
        <SubscriptionDetailView
          v-if="activeSubscriptionId"
          :subscription-id="activeSubscriptionId"
          @back="handleBackToList"
          @execute-resync="handleResync"
          @execute-rebuild="handleRebuild"
          @execute-discard="handleDiscardDraft"
          @execute-save-draft="handleSaveDraft"
          @activate-device="switchTab('ledger')"
        />

        <!-- 列表看板视图 -->
        <SubscriptionManagementTab
          v-else
          :initial-device-id="filterDeviceId"
          @view-detail="handleViewDetail"
          @execute-save-draft="handleSaveDraft"
        />
      </section>
    </main>
  </div>
</template>

<style scoped>
.devices-view {
  box-sizing: border-box;
  width: 100%;
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 14px 20px;
  max-width: 1440px;
  margin: 0 auto;
}

.module-header {
  display: flex;
  justify-content: space-between;
  align-items: flex-end;
  border-bottom: 2px solid #e2e8f0;
  padding-bottom: 0.5rem;
}

.page-title {
  margin: 0 0 0.375rem;
  font-size: 1.5rem;
  font-weight: 700;
  color: #0f172a;
}

.page-subtitle {
  margin: 0;
  font-size: 0.875rem;
  color: #64748b;
}

.module-nav-tabs {
  display: flex;
  gap: 0.5rem;
}

.nav-tab-btn {
  padding: 0.625rem 1.5rem;
  border: none;
  background: transparent;
  font-size: 0.9375rem;
  font-weight: 600;
  color: #64748b;
  cursor: pointer;
  border-radius: 6px 6px 0 0;
  transition: all 0.2s;
  position: relative;
  bottom: -2px;
  border-bottom: 3px solid transparent;
}

.nav-tab-btn:hover {
  color: #0284c7;
  background: #f8fafc;
}

.nav-tab-btn--active {
  color: #0284c7;
  background: #fff;
  border-bottom-color: #0284c7;
}

.module-content {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.tab-content {
  flex: 1;
  min-height: 0;
  overflow: auto;
  display: flex;
  flex-direction: column;
}

.fade-enter-active,
.fade-leave-active {
  transition: opacity 0.3s ease;
}

.fade-enter-from,
.fade-leave-to {
  opacity: 0;
}
</style>
