<script setup lang="ts">
import { onMounted, ref } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import DataTable from '@/components/DataTable.vue'
import type { Material } from '@/contracts/domain'
import { useServices } from '@/app/use-services'
import { useCommandGate } from '@/security/use-command-gate'

const services = useServices()
const rows = ref<Material[]>([])
const loading = ref(true)
const error = ref<string | null>(null)
const saveGate = useCommandGate('Material.Save')
const importGate = useCommandGate('Material.Import')
const columns: { key: Extract<keyof Material, string>; label: string }[] = [
  { key: 'code', label: '物料编码' },
  { key: 'name', label: '物料名称' },
  { key: 'kind', label: '类型' },
  { key: 'dimensionsMm', label: '包装尺寸 L×W×H' },
  { key: 'status', label: '状态' },
  { key: 'version', label: 'Version' },
]
onMounted(async () => {
  try {
    rows.value = (await services.query.materials()).items
  } catch (cause) {
    error.value = cause instanceof Error ? cause.message : '物料查询失败'
  } finally {
    loading.value = false
  }
})
function dimensions(material: Material): string {
  const d = material.dimensionsMm
  return d ? `${String(d.length)} × ${String(d.width)} × ${String(d.height)} mm` : '—'
}
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>物料管理</h1>
        <p>FinishedGoods 与 Packaging 统一主数据 · 不猜测历史语义</p>
      </div>
      <div class="page-actions">
        <IndustrialButton disabled :disabled-reason="saveGate.disabledReason"> 新建物料 </IndustrialButton
        ><IndustrialButton variant="primary" disabled :disabled-reason="importGate.disabledReason">
          导入 Dry Run
        </IndustrialButton>
      </div>
    </header>
    <article class="card">
      <header class="card__head">
        物料主数据 <span class="grow" /><StatusTag tone="info" label="Versioned" />
      </header>
      <div v-if="loading" class="empty-state">正在读取 Server Material Projection…</div>
      <div v-else-if="error" class="empty-state">
        {{ error }}
      </div>
      <DataTable v-else :columns="columns" :rows="rows" row-key="id">
        <template #cell-dimensionsMm="{ row }"> {{ dimensions(row) }} </template
        ><template #cell-kind="{ row }">
          <StatusTag :tone="row.kind === 'Packaging' ? 'warning' : 'info'" :label="row.kind" /> </template
        ><template #cell-status="{ row }">
          <StatusTag
            :tone="row.status === 'Active' ? 'success' : row.status === 'NeedsMapping' ? 'danger' : 'neutral'"
            :label="row.status"
          />
        </template>
      </DataTable>
    </article>
  </div>
</template>

<style scoped>
.grow {
  flex: 1;
}
</style>
