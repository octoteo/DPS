<script setup lang="ts">
import { computed, nextTick, ref } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { BarcodeLabel } from '@/contracts/production'

const props = defineProps<{ label: BarcodeLabel }>()
const open = ref(false)
const dialog = ref<HTMLDialogElement | null>(null)
const title = computed(() => '称重详情 · ' + props.label.barcode)
const weightBlockReasons = {
  WeightEvidenceInvalid: '称重读数无效、失鲜或未稳定，请检查称重设备。',
  WeightPolicyUnconfigured: '尚未配置称重判定规则，请检查称重参数。',
  WeightBaselineMissing: '未找到有效的称重基准，请核对标签及物料资料。',
  ScaleResultUnknown: '未取得可确认的称重结果，请检查设备通信。',
} as const

const blockReason = computed(() => {
  const code = props.label.blockedReason
  return code ? weightBlockReasons[code as keyof typeof weightBlockReasons] : undefined
})

const bypass = computed(
  () =>
    props.label.verdict === 'Continue' &&
    props.label.judgmentReason?.startsWith('Material is in Pending binding status without nominal baseline;'),
)

const result = computed<{ text: string; tone: 'danger' | 'warning' | 'success' } | null>(() => {
  if (props.label.status === 'Voided') return null
  if (props.label.verdict === 'Ng') return { text: '称重不合格', tone: 'danger' }
  if (bypass.value) return { text: '称重已记录', tone: 'warning' }
  if (props.label.verdict === 'Continue') return { text: '称重合格', tone: 'success' }
  if (blockReason.value) return { text: '称重无法判定', tone: 'warning' }
  return null
})

const numbers = new Intl.NumberFormat('zh-CN', { useGrouping: false, maximumFractionDigits: 4 })

function kilograms(value: number | null): string {
  return value === null ? '—' : numbers.format(value) + ' kg'
}

const baselineKg = computed(() => {
  const { verdict, weightKg, deviationKg } = props.label
  if (!verdict || bypass.value || weightKg === null || deviationKg === null) return null
  const baseline = weightKg - deviationKg
  return baseline > 0 ? baseline : null
})

const deviation = computed(() => {
  const { deviationKg, deviationPercent } = props.label
  if (bypass.value || deviationKg === null) return '—'
  const mass = (deviationKg > 0 ? '+' : '') + kilograms(deviationKg)
  if (deviationPercent === null) return mass
  const percent = (deviationPercent > 0 ? '+' : '') + numbers.format(deviationPercent) + '%'
  return mass + '（' + percent + '）'
})

const reason = computed(() => {
  if (bypass.value) return '缺少称重基准，已记录实测重量并按人工旁路放行。'
  const tolerance = props.label.judgmentReason?.match(/±([0-9]+(?:\.[0-9]+)?)%/)?.[1]
  const range = tolerance ? '允许偏差 ±' + tolerance + '%' : '允许的偏差范围'
  if (props.label.verdict === 'Ng') {
    const direction = (props.label.deviationKg ?? 0) < 0 ? '偏轻' : '偏重'
    return '实测重量' + direction + '，超出' + range + '。'
  }
  if (props.label.verdict === 'Continue') return '实测重量在' + range + '内。'
  return blockReason.value ?? '—'
})

async function showDetails() {
  open.value = true
  await nextTick()
  dialog.value?.showModal()
}
</script>

<template>
  <button
    v-if="result"
    type="button"
    class="weight-result-trigger"
    aria-haspopup="dialog"
    :aria-label="result.text + '，查看称重详情'"
    @click="showDetails"
  >
    <StatusTag :tone="result.tone" :label="result.text" />
  </button>
  <span v-else>—</span>

  <Teleport to="body">
    <dialog v-if="open" ref="dialog" class="weight-detail-dialog" :aria-label="title" @close="open = false">
      <header>
        <h2>称重详情</h2>
        <p class="weight-value">{{ label.barcode }}</p>
      </header>
      <dl>
        <dt>实测重量</dt>
        <dd class="weight-value">{{ kilograms(label.weightKg) }}</dd>
        <dt>判定基准</dt>
        <dd class="weight-value">{{ kilograms(baselineKg) }}</dd>
        <dt>重量偏差</dt>
        <dd class="weight-value">{{ deviation }}</dd>
        <dt>判定原因</dt>
        <dd>{{ reason }}</dd>
      </dl>
      <footer>
        <IndustrialButton variant="default" @click="dialog?.close()">关闭</IndustrialButton>
      </footer>
    </dialog>
  </Teleport>
</template>

<style scoped>
.weight-result-trigger {
  display: inline-flex;
  align-items: center;
  min-height: var(--dps-control-height-dense, 28px);
  padding: 0;
  border: 0;
  border-radius: 999px;
  background: none;
  cursor: pointer;
}

.weight-result-trigger:focus-visible {
  outline: 2px solid var(--dps-info);
  outline-offset: 2px;
}

.weight-detail-dialog {
  box-sizing: border-box;
  width: min(30rem, calc(100vw - 2rem));
  max-height: calc(100dvh - 2rem);
  padding: 1rem;
  border: 1px solid var(--dps-border);
  border-radius: 0.5rem;
  background: var(--dps-surface);
  color: var(--dps-text);
  font-family: var(--dps-font-body);
}

.weight-detail-dialog::backdrop {
  background: color-mix(in srgb, var(--dps-text) 35%, transparent);
}

.weight-detail-dialog h2 {
  margin: 0;
  font-size: 1.125rem;
}

.weight-detail-dialog p {
  margin: 0.25rem 0 0;
}

.weight-detail-dialog dl {
  display: grid;
  grid-template-columns: max-content minmax(0, 1fr);
  gap: 0.75rem;
  margin: 1rem 0;
}

.weight-detail-dialog dd {
  min-width: 0;
  margin: 0;
  overflow-wrap: anywhere;
}

.weight-detail-dialog footer {
  display: flex;
  justify-content: flex-end;
}

.weight-value {
  font-family: var(--dps-font-mono);
  overflow-wrap: anywhere;
}
</style>
