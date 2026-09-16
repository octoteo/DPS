<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useServices } from '@/app/use-services'
import { useSafeI18n } from '@/i18n'
import DataTable from '@/components/DataTable.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandAuditItem } from '@/contracts/audit'
import { formatCommandState, toSupportedLocale, type SupportedLocale } from '@/utils/formatters'

const services = useServices()
const { t, locale } = useSafeI18n()
const currentLocale = computed<SupportedLocale>(() => toSupportedLocale(locale.value))

const rows = ref<CommandAuditItem[]>([])
const page = ref(1)
const pageSize = 50
const total = ref(0)
const loading = ref(false)
const error = ref<string | null>(null)
let requestGeneration = 0

const totalPages = computed(() => Math.max(1, Math.ceil(total.value / pageSize)))
const firstItem = computed(() => (total.value === 0 ? 0 : (page.value - 1) * pageSize + 1))
const lastItem = computed(() => Math.min(page.value * pageSize, total.value))
const columns = computed<{ key: Extract<keyof CommandAuditItem, string>; label: string }[]>(() => [
  { key: 'updatedAt', label: t('audit.updatedAt') },
  { key: 'commandType', label: t('audit.command') },
  { key: 'state', label: t('audit.state') },
  { key: 'commandId', label: t('audit.commandId') },
  { key: 'actorUserId', label: t('audit.actor') },
  { key: 'reason', label: t('audit.reason') },
  { key: 'version', label: t('audit.version') },
  { key: 'correlationId', label: t('audit.correlationId') },
  { key: 'failureCode', label: t('audit.failureCode') },
])

onMounted(() => void loadPage(1))

async function loadPage(targetPage: number): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  error.value = null
  try {
    const result = await services.query.commandAudit({ page: targetPage, pageSize })
    if (generation !== requestGeneration) return
    rows.value = result.items
    page.value = result.page
    total.value = result.total
  } catch (cause) {
    if (generation !== requestGeneration) return
    error.value = cause instanceof Error ? cause.message : t('audit.queryFailed')
  } finally {
    if (generation === requestGeneration) loading.value = false
  }
}

function formatTime(value: string): string {
  const parsed = new Date(value)
  return Number.isNaN(parsed.getTime()) ? value : parsed.toLocaleString()
}

function stateTone(state: CommandAuditItem['state']): 'success' | 'warning' | 'danger' | 'info' | 'neutral' {
  if (state === 'Completed') return 'success'
  if (state === 'Failed' || state === 'Rejected' || state === 'TimedOut') return 'danger'
  if (state === 'Unknown' || state === 'Cancelled') return 'warning'
  if (state === 'Executing' || state === 'Accepted' || state === 'Validating') return 'info'
  return 'neutral'
}
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>{{ t('system.auditTitle') }}</h1>
        <p>{{ t('system.auditSubtitle') }}</p>
      </div>
      <div class="page-actions">
        <StatusTag tone="info" label="Audit.Read" />
        <IndustrialButton :busy="loading" @click="loadPage(page)">{{ t('common.refresh') }}</IndustrialButton>
      </div>
    </header>

    <article class="card">
      <header class="card__head audit-summary">
        <span>Command History</span>
        <span class="grow" />
        <span class="muted">{{ firstItem }}–{{ lastItem }} / {{ total }}</span>
      </header>

      <div v-if="loading && rows.length === 0" class="empty-state">{{ t('audit.loadingReason') }}</div>
      <div v-else-if="error" class="empty-state audit-error" role="alert">
        <div>
          <StatusTag tone="danger" label="Query Failed" />
          <p>{{ error }}</p>
          <IndustrialButton @click="loadPage(page)">{{ t('common.retry') }}</IndustrialButton>
        </div>
      </div>
      <div v-else-if="rows.length === 0" class="empty-state">{{ t('audit.empty') }}</div>
      <DataTable v-else :columns="columns" :rows="rows" row-key="commandId">
        <template #cell-updatedAt="{ row }">{{ formatTime(row.updatedAt) }}</template>
        <template #cell-state="{ row }">
          <StatusTag :tone="stateTone(row.state)" :label="formatCommandState(row.state, currentLocale)" />
        </template>
        <template #cell-commandId="{ row }">
          <code class="audit-id" :title="row.commandId">{{ row.commandId }}</code>
        </template>
        <template #cell-correlationId="{ row }">
          <code class="audit-id" :title="row.correlationId">{{ row.correlationId }}</code>
        </template>
        <template #cell-reason="{ row }">{{ row.reason || '—' }}</template>
        <template #cell-failureCode="{ row }">{{ row.failureCode || '—' }}</template>
      </DataTable>

      <footer class="audit-pagination">
        <IndustrialButton
          :disabled="loading || page <= 1"
          :disabled-reason="page <= 1 ? t('audit.firstPageReason') : t('audit.loadingReason')"
          @click="loadPage(page - 1)"
        >
          {{ t('audit.prevPage') }}
        </IndustrialButton>
        <span>{{ t('audit.pageInfo', { page, total: totalPages }) }}</span>
        <IndustrialButton
          :disabled="loading || page >= totalPages"
          :disabled-reason="page >= totalPages ? t('audit.lastPageReason') : t('audit.loadingReason')"
          @click="loadPage(page + 1)"
        >
          {{ t('audit.nextPage') }}
        </IndustrialButton>
      </footer>
    </article>
  </div>
</template>

<style scoped>
.grow {
  flex: 1;
}

.audit-summary,
.audit-pagination {
  display: flex;
  align-items: center;
  gap: 12px;
}

.audit-pagination {
  justify-content: flex-end;
  min-height: 60px;
  padding: 8px 12px;
  border-top: 1px solid var(--dps-border);
}

.audit-id {
  display: block;
  max-width: 180px;
  overflow: hidden;
  color: inherit;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.audit-error p {
  max-width: 720px;
}
</style>
