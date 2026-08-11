<script setup lang="ts">
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'

const commandDisabledReason =
  'ProductionPallet/PalletStation Query 与 Command Contract 尚未进入当前 C# Draft。'
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>运行托盘 / 托盘工位</h1>
        <p>当前 RuntimeSnapshot 不包含 Pallet Projection。</p>
      </div>
      <div class="page-actions">
        <IndustrialButton disabled :disabled-reason="commandDisabledReason">准备换板</IndustrialButton>
        <IndustrialButton variant="primary" disabled :disabled-reason="commandDisabledReason"
          >确认取托</IndustrialButton
        >
      </div>
    </header>
    <article class="card empty-state">
      <div>
        <StatusTag tone="neutral" label="Contract Pending" />
        <p>{{ commandDisabledReason }}</p>
      </div>
    </article>
  </div>
</template>
