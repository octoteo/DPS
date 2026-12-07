<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useServices } from '@/app/use-services'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import type { CompletedMaterialTotal, PalletCycle } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'
import { formatCommandError } from '@/utils/command-reconcile'

const services = useServices()
const runtime = useRuntimeStore()
const cycles = ref<PalletCycle[]>([])
const totals = ref<CompletedMaterialTotal[]>([])
const total = ref(0)
const page = ref(1)
const pageSize = ref(20)
const loading = ref(false)
const error = ref('')
const totalBoxes = computed(() => totals.value.reduce((sum, entry) => sum + entry.boxes, 0))
const timeFormat = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'short', timeStyle: 'short' })
let request = 0

watch(() => [page.value, pageSize.value, runtime.palletProjectionRevision, runtime.live], refresh, {
  immediate: true,
})

function changePageSize(size: number) {
  pageSize.value = size
  page.value = 1
}

async function refresh() {
  const generation = ++request
  loading.value = true
  error.value = ''
  try {
    const response = await services.query.completedPalletCycles({
      page: page.value,
      pageSize: pageSize.value,
    })
    if (generation !== request) return
    cycles.value = response.items
    totals.value = response.materialTotals
    total.value = response.total
  } catch (cause) {
    if (generation === request) error.value = formatCommandError(cause, '托盘完工记录加载失败。')
  } finally {
    if (generation === request) loading.value = false
  }
}
</script>

<template>
  <div class="production-reports">
    <h1>生产报表</h1>
    <p v-if="error" role="alert">{{ error }} <button type="button" @click="refresh">重试</button></p>
    <section class="card" aria-label="成品产量">
      <header class="card__head">成品产量 · {{ total }} 托 · {{ totalBoxes }} 箱</header>
      <table class="data-table">
        <thead>
          <tr>
            <th>成品编码</th>
            <th>成品名称</th>
            <th>完工托盘</th>
            <th>实际箱数</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="entry in totals" :key="entry.finishedMaterialCode">
            <td class="mono">{{ entry.finishedMaterialCode }}</td>
            <td>{{ entry.finishedMaterialName || '—' }}</td>
            <td class="mono">{{ entry.pallets }}</td>
            <td class="mono">{{ entry.boxes }}</td>
          </tr>
          <tr v-if="!totals.length">
            <td colspan="4">{{ loading ? '正在加载…' : '暂无成品产量' }}</td>
          </tr>
        </tbody>
      </table>
    </section>
    <section class="card" aria-label="托盘完工记录">
      <header class="card__head">托盘完工记录</header>
      <table class="data-table">
        <thead>
          <tr>
            <th>单据编号</th>
            <th>工位</th>
            <th>托盘</th>
            <th>成品</th>
            <th>配方</th>
            <th>箱数</th>
            <th>结果</th>
            <th>结束时间</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="cycle in cycles" :key="cycle.palletCycleId">
            <td class="mono">{{ cycle.documentNo || '—' }}</td>
            <td class="mono">{{ cycle.palletStationId }}</td>
            <td>
              <span v-if="cycle.palletCode" class="mono">{{ cycle.palletCode }}</span>
              <span v-if="cycle.palletName"> · {{ cycle.palletName }}</span>
              <span v-if="!cycle.palletCode && !cycle.palletName">—</span>
            </td>
            <td>
              {{ cycle.finishedMaterialName }} <span class="mono">{{ cycle.finishedMaterialCode }}</span>
            </td>
            <td class="mono">{{ cycle.recipe.recipeCode }}</td>
            <td class="mono">{{ cycle.totalPlacedCount }} / {{ cycle.recipe.totalBoxes }}</td>
            <td>
              {{
                cycle.status === 'Completed'
                  ? '满垛完成'
                  : cycle.status === 'ForceEnded'
                    ? '提前结垛'
                    : '已终止'
              }}
            </td>
            <td class="mono">{{ cycle.endedAt ? timeFormat.format(new Date(cycle.endedAt)) : '—' }}</td>
          </tr>
          <tr v-if="!cycles.length">
            <td colspan="8">{{ loading ? '正在加载…' : '暂无托盘完工记录' }}</td>
          </tr>
        </tbody>
      </table>
      <IndustrialPagination
        :page="page"
        :page-size="pageSize"
        :total="total"
        :loading="loading"
        layout="full"
        @update:page="page = $event"
        @update:page-size="changePageSize"
      />
    </section>
  </div>
</template>

<style scoped>
.production-reports {
  display: grid;
  gap: 12px;
  min-width: 0;
}

h1 {
  margin: 0;
}

.data-table {
  table-layout: fixed;
  width: 100%;
}

td {
  white-space: normal;
  overflow-wrap: anywhere;
}

.mono {
  font-family: var(--dps-font-mono);
}
</style>
