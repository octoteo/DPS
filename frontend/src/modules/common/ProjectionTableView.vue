<script setup lang="ts">
import StatusTag from '@/components/StatusTag.vue'

const props = defineProps<{ module: 'batches' | 'traceability' | 'audit' }>()

const labels = {
  batches: { title: '批次', contract: 'Batch Query Contract' },
  traceability: { title: '追溯', contract: 'Traceability Query Contract' },
  audit: { title: '审计日志', contract: 'Audit Query Contract' },
} as const
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>{{ labels[props.module].title }}</h1>
        <p>历史数据必须由 Server 分页查询；不会写入 Runtime Snapshot。</p>
      </div>
      <StatusTag tone="neutral" label="Contract Pending" />
    </header>
    <article class="card empty-state">
      <div>
        <h2>{{ labels[props.module].contract }} 尚未冻结</h2>
        <p>当前 Platform Skeleton 不生成演示历史记录，也不把空壳页面伪装为已交付能力。</p>
      </div>
    </article>
  </div>
</template>
