<script setup lang="ts">
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useCommandGate } from '@/security/use-command-gate'

const changeGate = useCommandGate('Pallet.Change')
const releaseGate = useCommandGate('Pallet.ForceRelease')
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>运行托盘 / 托盘工位</h1>
        <p>当前 RuntimeSnapshot 不包含 Pallet Projection。</p>
      </div>
      <div class="page-actions">
        <IndustrialButton disabled :disabled-reason="changeGate.disabledReason">准备换板</IndustrialButton>
        <IndustrialButton variant="primary" disabled :disabled-reason="releaseGate.disabledReason"
          >确认取托</IndustrialButton
        >
      </div>
    </header>
    <article class="card empty-state">
      <div>
        <StatusTag tone="neutral" label="Contract Pending" />
        <p>{{ changeGate.disabledReason }}</p>
      </div>
    </article>
  </div>
</template>
