<script setup lang="ts">
import { computed, ref } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
const boundaryReason =
  '工艺基准/调度策略/工艺容差由部署配置文件（appsettings + 能力 Contract）持有，HMI 运行时不提供在线写入口；修改走受控变更流程。'
const saveDisabledReason = `系统设置保存 Contract 尚未冻结：${boundaryReason}`

// 展示为只读投影分区（v2.2 无系统设置 Query Contract → 值保持 Unconfigured，不猜测现场值）。
const sections = computed(() => [
  {
    title: '工艺基准',
    fields: [
      { label: '托盘长度 mm', value: 'Unconfigured' },
      { label: '托盘宽度 mm', value: 'Unconfigured' },
      { label: '最大码垛高度 mm', value: 'Unconfigured' },
      { label: '输送线速度上限 m/min', value: 'Unconfigured' },
      { label: '单箱重量上限 kg', value: 'Unconfigured' },
    ],
  },
  {
    title: '调度策略',
    fields: [
      { label: '托盘分配策略', value: 'Unconfigured' },
      { label: '跨区接管', value: 'Unconfigured' },
      { label: '区域预约提前量 ms', value: 'Unconfigured' },
      { label: '最小安全间距 mm', value: 'Unconfigured' },
    ],
  },
  {
    title: '工艺容差',
    fields: [
      { label: '越界容差默认 mm', value: 'Unconfigured' },
      { label: '箱间距默认 mm', value: 'Unconfigured' },
      { label: '重叠校验', value: 'Unconfigured' },
      { label: '标签朝外校验', value: 'Unconfigured' },
    ],
  },
])

const resetDirty = ref(false)
</script>

<template>
  <div class="page settings-page">
    <header class="page-head">
      <div>
        <h1>系统设置</h1>
        <p class="page-sub">设置事实由部署配置持有；本页为只读投影，运行时不提供在线写入。</p>
      </div>
      <div class="page-actions">
        <IndustrialButton disabled :disabled-reason="saveDisabledReason">恢复默认</IndustrialButton>
        <IndustrialButton disabled :disabled-reason="saveDisabledReason">保存设置</IndustrialButton>
        <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
      </div>
    </header>

    <div class="settings-grid">
      <section v-for="section in sections" :key="section.title" class="card settings-card">
        <div class="card__head">{{ section.title }}</div>
        <div class="card__body">
          <label v-for="field in section.fields" :key="field.label" class="setting-field">
            <span>{{ field.label }}</span>
            <input type="text" :value="field.value" readonly disabled />
          </label>
        </div>
      </section>
    </div>

    <p class="boundary-note">
      写入型设置（保存/恢复默认）在 v2.2 保持 fail-closed：系统设置属于部署事实，在线修改需要设置写 Contract
      与变更审计，二者尚未冻结。
      <span v-if="resetDirty" class="mono">（无未保存修改）</span>
    </p>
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

.settings-grid {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 10px;
  margin-top: 12px;
}

.card {
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

.card__head {
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font: 700 11px var(--dps-font-mono);
  letter-spacing: 0.05em;
}

.card__body {
  display: grid;
  gap: 10px;
  padding: 12px;
}

.setting-field {
  display: grid;
  gap: 4px;
  color: var(--dps-muted);
  font-size: 11px;
}

.setting-field input {
  min-height: 32px;
  padding: 0 8px;
  background: var(--dps-bg);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  color: var(--dps-muted);
}

.boundary-note {
  margin-top: 12px;
  padding: 10px;
  background: var(--dps-surface-2);
  border-left: 3px solid var(--dps-info);
  font-size: 11px;
  line-height: 1.6;
}

.mono {
  font-family: var(--dps-font-mono);
}

@media (width <= 1200px) {
  .settings-grid {
    grid-template-columns: 1fr;
  }
}
</style>
