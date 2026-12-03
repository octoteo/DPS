<script setup lang="ts" generic="T extends Record<string, unknown>">
import { computed, ref, shallowRef, watch } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import {
  downloadExcelTemplate,
  parseExcelFile,
  type ExcelColumnDef,
  type ExcelParseError,
} from '@/utils/excel-transfer'

export interface ImportPreviewItem<TRow> {
  row: TRow
  action: 'insert' | 'update' | 'skip' | 'error'
  note?: string
}

const props = defineProps<{
  open: boolean
  title: string
  templateFileName: string
  sheetName: string
  columns: ExcelColumnDef<T>[]
  submitting?: boolean
  errorMessage?: string | null
  hintText?: string
  previewEvaluator?: (rows: T[]) => ImportPreviewItem<T>[]
}>()

const emit = defineEmits<{
  close: []
  confirm: [rows: T[]]
}>()

const fileInputRef = ref<HTMLInputElement | null>(null)
const selectedFileName = ref('')
const parsing = ref(false)
const parseErrors = ref<ExcelParseError[]>([])
const previewItems = shallowRef<ImportPreviewItem<T>[]>([])

const validRowsToSubmit = computed(() =>
  previewItems.value
    .filter((item) => item.action === 'insert' || item.action === 'update')
    .map((item) => item.row),
)

const summaryStats = computed(() => {
  let insert = 0
  let update = 0
  let skip = 0
  let error = 0
  for (const item of previewItems.value) {
    if (item.action === 'insert') insert += 1
    else if (item.action === 'update') update += 1
    else if (item.action === 'error') error += 1
    else skip += 1
  }
  return { insert, update, skip, error }
})

const hasBlockingErrors = computed(() => summaryStats.value.error > 0 || parseErrors.value.length > 0)

function resetState() {
  selectedFileName.value = ''
  parsing.value = false
  parseErrors.value = []
  previewItems.value = []
  if (fileInputRef.value) {
    fileInputRef.value.value = ''
  }
}

// 每次关闭或重新打开弹窗时，自动清空上一次遗留的文件名与解析预览数据
watch(
  () => props.open,
  (isOpen) => {
    if (!isOpen) {
      resetState()
    }
  },
)

function handleDownloadTemplate() {
  downloadExcelTemplate(props.templateFileName, props.sheetName, props.columns)
}

function triggerFilePick() {
  fileInputRef.value?.click()
}

async function handleFileChange(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  if (!file) return
  await processFile(file)
  input.value = ''
}

async function processFile(file: File) {
  selectedFileName.value = file.name
  parsing.value = true
  parseErrors.value = []
  previewItems.value = []
  try {
    const result = await parseExcelFile<T>(file, props.columns)
    parseErrors.value = result.errors
    if (props.previewEvaluator) {
      previewItems.value = props.previewEvaluator(result.rows)
    } else {
      previewItems.value = result.rows.map((row) => ({ row, action: 'insert' }))
    }
  } finally {
    parsing.value = false
  }
}

function handleConfirm() {
  if (validRowsToSubmit.value.length === 0) return
  emit('confirm', validRowsToSubmit.value)
}

function handleClose() {
  resetState()
  emit('close')
}
</script>

<template>
  <div v-if="open" class="modal-backdrop" role="dialog" aria-modal="true" @click.self="handleClose">
    <div class="modal-card excel-import-modal">
      <header class="modal-header">
        <h2>{{ title }}</h2>
        <button class="modal-close" aria-label="关闭" @click="handleClose">×</button>
      </header>

      <div class="modal-body">
        <div class="import-toolbar">
          <div class="import-toolbar__left">
            <IndustrialButton
              variant="primary"
              size="compact"
              :disabled="parsing || submitting"
              @click="triggerFilePick"
            >
              选择 Excel / CSV 文件
            </IndustrialButton>
            <div v-if="selectedFileName" class="file-pill">
              <span class="file-name font-mono">{{ selectedFileName }}</span>
              <button
                type="button"
                class="file-clear"
                title="清除已选文件"
                aria-label="清除已选文件"
                :disabled="submitting"
                @click="resetState"
              >
                ×
              </button>
            </div>
            <span v-else class="file-placeholder">尚未选择文件</span>
          </div>
          <div class="import-toolbar__right">
            <IndustrialButton variant="default" size="compact" @click="handleDownloadTemplate">
              下载标准导入模板
            </IndustrialButton>
          </div>
          <input
            ref="fileInputRef"
            type="file"
            accept=".xlsx,.xls,.csv"
            class="hidden-file-input"
            @change="handleFileChange"
          />
        </div>

        <p class="import-hint">
          {{
            hintText ?? '支持标准全字段模板导入，也兼容仅含「条码号 + 成品物料编码」两列的快捷 Excel 导入。'
          }}
        </p>

        <div v-if="errorMessage" class="inline-alert error-alert" role="alert">
          {{ errorMessage }}
        </div>

        <div v-if="parseErrors.length > 0" class="inline-alert error-alert" role="alert">
          <div v-for="(err, idx) in parseErrors.slice(0, 5)" :key="idx">
            第 {{ err.rowNumber }} 行：{{ err.message }}
          </div>
          <div v-if="parseErrors.length > 5">另有 {{ parseErrors.length - 5 }} 条格式错误…</div>
        </div>

        <div v-if="previewItems.length > 0" class="preview-summary">
          <StatusTag tone="success" :label="`新增 ${summaryStats.insert} 条`" />
          <StatusTag tone="info" :label="`更新 ${summaryStats.update} 条`" />
          <StatusTag
            v-if="summaryStats.skip > 0"
            tone="warning"
            :label="`冲突跳过 ${summaryStats.skip} 条`"
          />
          <StatusTag
            v-if="summaryStats.error > 0"
            tone="danger"
            :label="`冲突阻断 ${summaryStats.error} 条`"
          />
        </div>

        <div v-if="previewItems.length > 0" class="preview-table-wrap">
          <table class="preview-table">
            <thead>
              <tr>
                <th class="col-idx">#</th>
                <th class="col-action">动作</th>
                <th v-for="col in columns" :key="col.key">{{ col.header }}</th>
                <th class="col-note">说明</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="(item, idx) in previewItems.slice(0, 100)" :key="idx">
                <td class="font-mono col-idx">{{ idx + 1 }}</td>
                <td class="col-action">
                  <StatusTag
                    :tone="
                      item.action === 'insert'
                        ? 'success'
                        : item.action === 'update'
                          ? 'info'
                          : item.action === 'error'
                            ? 'danger'
                            : 'warning'
                    "
                    :label="
                      item.action === 'insert'
                        ? '新增'
                        : item.action === 'update'
                          ? '覆盖'
                          : item.action === 'error'
                            ? '阻断'
                            : '跳过'
                    "
                  />
                </td>
                <td
                  v-for="col in columns"
                  :key="col.key"
                  :class="['font-mono', col.key === 'remark' ? 'col-wrap' : '']"
                >
                  {{ item.row[col.key] ?? '—' }}
                </td>
                <td class="col-note col-wrap">{{ item.note ?? '—' }}</td>
              </tr>
            </tbody>
          </table>
          <p v-if="previewItems.length > 100" class="preview-truncated">
            仅预览前 100 条，共解析 {{ previewItems.length }} 条有效记录。
          </p>
        </div>
      </div>

      <footer class="modal-footer">
        <div class="modal-footer__summary">
          <span v-if="previewItems.length > 0">
            共解析 {{ previewItems.length }} 条，有效可提交 {{ validRowsToSubmit.length }} 条
          </span>
        </div>
        <div class="modal-footer__actions">
          <IndustrialButton variant="default" size="compact" @click="handleClose">取消</IndustrialButton>
          <IndustrialButton
            variant="primary"
            size="compact"
            :loading="submitting"
            :disabled="validRowsToSubmit.length === 0 || hasBlockingErrors || submitting"
            @click="handleConfirm"
          >
            {{ hasBlockingErrors ? '存在冲突阻断行，请修正' : `确认导入 (${validRowsToSubmit.length})` }}
          </IndustrialButton>
        </div>
      </footer>
    </div>
  </div>
</template>

<style scoped>
.modal-backdrop {
  position: fixed;
  inset: 0;
  z-index: 1000;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgb(20 17 13 / 48%);
  backdrop-filter: blur(2px);
  padding: 16px;
  box-sizing: border-box;
}

.modal-card {
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border-strong, #cfc4b0);
  border-radius: var(--dps-radius, 8px);
  box-shadow: var(--dps-shadow, 0 10px 25px -5px rgb(0 0 0 / 25%));
  display: flex;
  flex-direction: column;
  overflow: hidden;
  box-sizing: border-box;
  min-width: 0;
}

.modal-header {
  padding: 12px 18px;
  background: var(--dps-surface-2, #f3efe6);
  border-bottom: 1px solid var(--dps-border, #dfd7c8);
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.modal-header h2 {
  margin: 0;
  font-size: 15px;
  font-weight: 700;
  color: var(--dps-text, #26221c);
}

.modal-close {
  background: transparent;
  border: none;
  font-size: 20px;
  line-height: 1;
  color: var(--text-muted, #7c7467);
  cursor: pointer;
  padding: 4px 8px;
  border-radius: 4px;
}

.modal-close:hover {
  background: var(--dps-surface-3, #e9e3d5);
  color: var(--dps-text, #26221c);
}

.modal-footer {
  padding: 12px 18px;
  background: var(--dps-surface-2, #f3efe6);
  border-top: 1px solid var(--dps-border, #dfd7c8);
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.modal-footer__summary {
  font-size: 12.5px;
  color: var(--text-muted, #7c7467);
}

.modal-footer__actions {
  display: flex;
  align-items: center;
  gap: 10px;
}

.excel-import-modal {
  width: min(1160px, 95vw);
  max-height: 88vh;
  display: flex;
  flex-direction: column;
}

.modal-body {
  padding: 16px 18px;
  display: flex;
  flex-direction: column;
  gap: 12px;
  overflow-y: auto;
  min-width: 0;
}

.import-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.import-toolbar__left {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  min-width: 0;
}

.import-toolbar__right {
  display: flex;
  align-items: center;
  gap: 8px;
}

.hidden-file-input {
  display: none;
}

.file-pill {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  height: 36px;
  padding: 0 10px;
  border-radius: 4px;
  background: var(--dps-surface-2, #f3efe6);
  border: 1px solid var(--dps-border, #dfd7c8);
  box-sizing: border-box;
}

.file-name {
  font-size: 12.5px;
  color: var(--dps-text, #26221c);
  font-weight: 600;
}

.file-clear {
  background: transparent;
  border: none;
  color: var(--text-muted, #7c7467);
  cursor: pointer;
  font-size: 15px;
  line-height: 1;
  padding: 2px 4px;
  border-radius: 3px;
}

.file-clear:hover:not(:disabled) {
  background: var(--dps-surface-3, #e9e3d5);
  color: var(--dps-danger, #dc2626);
}

.file-placeholder {
  font-size: 12.5px;
  color: var(--text-muted, #7c7467);
}

.import-hint {
  margin: 0;
  font-size: 12.5px;
  color: var(--text-muted, #7c7467);
}

.preview-summary {
  display: flex;
  gap: 8px;
  align-items: center;
  flex-wrap: wrap;
}

.preview-table-wrap {
  max-height: 360px;
  overflow-y: auto;
  overflow-x: auto;
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: 6px;
  background: var(--dps-surface, #fcfbf9);
}

.preview-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
}

.preview-table th,
.preview-table td {
  padding: 7px 8px;
  border-bottom: 1px solid var(--dps-border, #dfd7c8);
  text-align: left;
  white-space: nowrap;
}

.preview-table td.col-wrap {
  white-space: normal;
  overflow-wrap: anywhere;
  min-width: 96px;
}

.preview-table th {
  position: sticky;
  top: 0;
  background: var(--dps-surface-2, #f3efe6);
  font-weight: 600;
  color: var(--dps-text, #26221c);
  z-index: 1;
}

.preview-truncated {
  margin: 8px 10px;
  font-size: 12px;
  color: var(--text-muted, #7c7467);
}
</style>
