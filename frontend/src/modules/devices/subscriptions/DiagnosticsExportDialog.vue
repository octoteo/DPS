<script setup lang="ts">
import { ref, watch } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useSubscriptionStore } from '@/stores/subscription.store'
import type { SubscriptionDetailResponse } from '@/contracts/subscriptions'

const props = defineProps<{
  open: boolean
  subscription: SubscriptionDetailResponse | null
  exporting?: boolean
}>()

const emit = defineEmits<{
  close: []
}>()

const store = useSubscriptionStore()
const abnormalOnly = ref(false)
const previewContent = ref('')
const currentFileName = ref('')
const copied = ref(false)
const generating = ref(false)

watch(
  () => props.open,
  async (isOpen) => {
    if (isOpen && props.subscription) {
      // 若总点位数多于 1000 或状态为异常，自适应默认勾选仅异常
      abnormalOnly.value =
        props.subscription.totalPointsCount > 1000 || props.subscription.status === 'PartialAbnormal'
      copied.value = false
      await handleGenerate()
    }
  },
  { immediate: true },
)

async function handleGenerate() {
  if (!props.subscription) return
  generating.value = true
  try {
    const res = await store.exportDiagnostics(props.subscription.subscriptionId, abnormalOnly.value)
    if (res) {
      previewContent.value = res.content
      currentFileName.value = res.fileName
    }
  } finally {
    generating.value = false
  }
}

async function copyToClipboard() {
  if (!previewContent.value) return
  try {
    await navigator.clipboard.writeText(previewContent.value)
    copied.value = true
    setTimeout(() => {
      copied.value = false
    }, 2000)
  } catch {
    // 复制异常时直接引导用户使用下载按钮
  }
}

function downloadFile() {
  if (!previewContent.value) return
  const blob = new Blob([previewContent.value], { type: 'text/markdown;charset=utf-8' })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = currentFileName.value || 'OPCUA-Subscription-Diagnostics.md'
  document.body.appendChild(a)
  a.click()
  document.body.removeChild(a)
  URL.revokeObjectURL(url)
}
</script>

<template>
  <div v-if="open" class="dialog-backdrop" role="dialog" aria-modal="true" @click.self="emit('close')">
    <div class="dialog-card card">
      <header class="dialog-header">
        <div class="dialog-title-group">
          <h3>导出 OPC UA 订阅诊断快照报告</h3>
          <p class="dialog-subtitle">
            生成包含连接会话、协商参数与脱敏监控点位状态的标准 Markdown 格式报告。
          </p>
        </div>
        <button type="button" class="close-btn" aria-label="关闭" @click="emit('close')">×</button>
      </header>

      <div class="dialog-body">
        <!-- 范围筛选配置 -->
        <div class="scope-bar">
          <label class="scope-checkbox-label">
            <input v-model="abnormalOnly" type="checkbox" class="dps-checkbox" @change="handleGenerate" />
            <span class="font-bold">仅导出异常点位</span>
            <span class="text-muted">（过滤创建失败、数据质量异常或数据失鲜点位）</span>
          </label>

          <span
            v-if="subscription && subscription.totalPointsCount > 1000 && !abnormalOnly"
            class="scope-tip"
          >
            <StatusTag tone="warning" label="超量自适应建议" />
            点位数超过 1000 点，建议勾选“仅导出异常点位”以防报告文件过大。
          </span>
        </div>

        <!-- 报告预览区域 -->
        <div class="preview-container">
          <div class="preview-header">
            <span class="file-tag">📄 {{ currentFileName || '正在生成报告预览…' }}</span>
            <span v-if="generating" class="generating-text">正在生成…</span>
          </div>
          <pre class="preview-content"><code>{{ previewContent || '加载诊断快照中…' }}</code></pre>
        </div>
      </div>

      <footer class="dialog-footer">
        <div class="footer-left">
          <span v-if="copied" class="copy-success-text">✓ 诊断报告已成功复制到剪贴板！</span>
        </div>
        <div class="footer-buttons">
          <IndustrialButton @click="emit('close')">关闭</IndustrialButton>
          <IndustrialButton :disabled="!previewContent || generating" @click="copyToClipboard">
            {{ copied ? '已复制' : '复制内容' }}
          </IndustrialButton>
          <IndustrialButton tone="primary" :disabled="!previewContent || generating" @click="downloadFile">
            下载 .md 报告
          </IndustrialButton>
        </div>
      </footer>
    </div>
  </div>
</template>

<style scoped>
.dialog-backdrop {
  position: fixed;
  inset: 0;
  background: rgb(15 23 42 / 65%);
  backdrop-filter: blur(2px);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
  padding: 1.5rem;
}

.dialog-card {
  width: 100%;
  max-width: 820px;
  max-height: 85vh;
  display: flex;
  flex-direction: column;
  background: #fff;
  border-radius: 8px;
  box-shadow: 0 20px 25px -5px rgb(0 0 0 / 20%);
  overflow: hidden;
}

.dialog-header {
  padding: 1.25rem 1.5rem;
  border-bottom: 1px solid #e2e8f0;
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  background: #f8fafc;
}

.dialog-title-group h3 {
  margin: 0 0 0.25rem;
  font-size: 1.125rem;
  font-weight: 600;
  color: #0f172a;
}

.dialog-subtitle {
  margin: 0;
  font-size: 0.8125rem;
  color: #64748b;
}

.close-btn {
  background: none;
  border: none;
  font-size: 1.5rem;
  color: #94a3b8;
  cursor: pointer;
  line-height: 1;
}

.close-btn:hover {
  color: #0f172a;
}

.dialog-body {
  padding: 1.5rem;
  overflow-y: auto;
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 1.25rem;
}

.scope-bar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 0.75rem 1rem;
  background: #f8fafc;
  border: 1px solid #e2e8f0;
  border-radius: 6px;
  font-size: 0.8125rem;
}

.scope-checkbox-label {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  cursor: pointer;
  user-select: none;
}

.scope-tip {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  font-size: 0.75rem;
  color: #b45309;
}

.preview-container {
  border: 1px solid #e2e8f0;
  border-radius: 6px;
  overflow: hidden;
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 280px;
}

.preview-header {
  padding: 0.5rem 0.75rem;
  background: #f1f5f9;
  border-bottom: 1px solid #e2e8f0;
  display: flex;
  justify-content: space-between;
  align-items: center;
  font-size: 0.8125rem;
}

.file-tag {
  font-weight: 600;
  color: #334155;
}

.generating-text {
  font-size: 0.75rem;
  color: #0284c7;
}

.preview-content {
  margin: 0;
  padding: 1rem;
  background: #0f172a;
  color: #e2e8f0;
  font-family: Consolas, Monaco, 'Courier New', monospace;
  font-size: 0.75rem;
  line-height: 1.5;
  overflow: auto;
  max-height: 360px;
  white-space: pre-wrap;
}

.dialog-footer {
  padding: 1rem 1.5rem;
  border-top: 1px solid #e2e8f0;
  background: #f8fafc;
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.copy-success-text {
  font-size: 0.8125rem;
  color: #16a34a;
  font-weight: 600;
}

.footer-buttons {
  display: flex;
  gap: 0.75rem;
}
</style>
