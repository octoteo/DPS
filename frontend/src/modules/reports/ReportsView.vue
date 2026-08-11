<script setup lang="ts">
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'

const disabledReason = 'Report Query/Export Contract 尚未冻结。'
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>生产报表</h1>
        <p>报表由 Server 分页聚合并生成受审计导出。</p>
      </div>
      <div class="page-actions">
        <IndustrialButton disabled :disabled-reason="disabledReason"> 导出报表 </IndustrialButton>
      </div>
    </header>
    <article class="card empty-state">
      <div>
        <StatusTag tone="neutral" label="Contract Pending" />
        <p>{{ disabledReason }}</p>
      </div>
    </article>
  </div>
</template>
