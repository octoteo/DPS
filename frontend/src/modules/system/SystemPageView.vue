<script setup lang="ts">
/**
 * @file SystemPageView.vue
 * @description 系统模块回退与通用页面容器。
 * 当路由访问 /system/system-info 时直接渲染重构后的 SystemInfoView；
 * 对于 profile 或其他未单独声明的 system 路由提供标准回退处理。
 */

import { computed } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useSafeI18n } from '@/i18n'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import SystemInfoView from './SystemInfoView.vue'

const props = defineProps<{ page: string }>()
const runtime = useRuntimeStore()
const session = useSessionStore()
const { t } = useSafeI18n()

const title = computed(() => {
  if (props.page === 'system-info') return t('system.systemOverviewTitle')
  if (props.page === 'users') return t('system.usersTitle')
  if (props.page === 'permissions' || props.page === 'roles') return t('system.rolesTitle')
  if (props.page === 'settings') return t('system.settingsTitle')
  if (props.page === 'capabilities') return t('system.capabilitiesTitle')
  if (props.page === 'profile') return t('system.profileTitle')
  if (props.page === 'audit') return t('system.auditTitle')
  return props.page
})

const disabledReason = computed(() => `${title.value} Command/Query Contract 尚未冻结。`)
</script>

<template>
  <!-- 核心：系统管理概览控制台大屏 -->
  <SystemInfoView v-if="page === 'system-info'" />

  <!-- 个人中心占位处理 -->
  <div v-else-if="page === 'profile'" class="page profile-fallback-page">
    <header class="page-head">
      <div>
        <h1>{{ title }}</h1>
        <p>{{ t('system.profileSubtitle') }}</p>
      </div>
      <StatusTag
        :tone="runtime.bootstrap?.serviceReady ? 'success' : 'warning'"
        :label="runtime.bootstrap?.serviceReady ? t('system.runtimeOnline') : t('system.serviceNotReady')"
      />
    </header>
    <article class="card card__body">
      <h2>{{ session.user?.displayName ?? '未登录用户' }}</h2>
      <p class="mono">
        {{ session.user?.userName ?? 'anonymous' }} · {{ session.user?.roles.join(', ') || '无角色' }}
      </p>
    </article>
  </div>

  <!-- 其他未受控页面回退 -->
  <div v-else class="page fallback-page">
    <header class="page-head">
      <div>
        <h1>{{ title }}</h1>
      </div>
    </header>
    <article class="card empty-state">
      <div class="empty-state-content">
        <p>{{ disabledReason }}</p>
        <IndustrialButton disabled :disabled-reason="disabledReason"> 提交受控操作 </IndustrialButton>
      </div>
    </article>
  </div>
</template>

<style scoped>
.profile-fallback-page,
.fallback-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.mono {
  font-family: var(--dps-font-mono, monospace);
}

.empty-state {
  padding: 32px;
  display: flex;
  justify-content: center;
  align-items: center;
  text-align: center;
}

.empty-state-content {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 12px;
}
</style>
