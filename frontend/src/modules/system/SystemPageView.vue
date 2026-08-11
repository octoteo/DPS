<script setup lang="ts">
import { computed } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { contractVersion, hmiReleaseId } from '@/build/release'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'

const props = defineProps<{ page: string }>()
const runtime = useRuntimeStore()
const session = useSessionStore()
const titles: Record<string, string> = {
  profile: '个人中心',
  users: '用户管理',
  roles: '角色管理',
  permissions: '权限管理',
  settings: '系统设置',
  capabilities: '设备能力',
  calibration: '标定',
  backups: '备份与恢复',
  upgrade: '系统升级',
  recovery: 'Recovery',
  'system-info': '系统信息',
}
const title = computed(() => titles[props.page] ?? props.page)
const disabledReason = computed(() => `${title.value} Command/Query Contract 尚未冻结。`)
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>{{ title }}</h1>
        <p>系统事实与受控操作均由 Server 持有。</p>
      </div>
      <StatusTag tone="neutral" label="Platform Skeleton" />
    </header>
    <article v-if="page === 'profile'" class="card card__body">
      <h2>{{ session.user?.displayName ?? 'Unknown User' }}</h2>
      <p class="mono">
        {{ session.user?.userName ?? 'anonymous' }} · {{ session.user?.roles.join(', ') || 'Unknown' }}
      </p>
    </article>
    <article v-else-if="page === 'system-info'" class="card card__body">
      <dl>
        <dt>HMI ReleaseId</dt>
        <dd class="mono">
          {{ hmiReleaseId }}
        </dd>
        <dt>Server ReleaseId</dt>
        <dd class="mono">
          {{ runtime.bootstrap?.serverReleaseId ?? 'Unknown' }}
        </dd>
        <dt>ContractVersion</dt>
        <dd class="mono">
          {{ runtime.bootstrap?.apiContractVersion ?? contractVersion }}
        </dd>
      </dl>
    </article>
    <article v-else class="card empty-state">
      <div>
        <p>{{ disabledReason }}</p>
        <IndustrialButton disabled :disabled-reason="disabledReason"> 提交受控操作 </IndustrialButton>
      </div>
    </article>
  </div>
</template>

<style scoped>
dl {
  display: grid;
  grid-template-columns: 170px 1fr;
  gap: 8px;
}

dd {
  margin: 0;
}
</style>
