<script setup lang="ts">
import { useToast } from '@/app/use-toast'

const { toasts, dismiss, pauseTimer, resumeTimer } = useToast()
</script>

<template>
  <div
    v-if="toasts.length > 0"
    class="industrial-toast-host"
    role="region"
    aria-label="操作反馈提示"
    aria-live="polite"
  >
    <TransitionGroup name="dps-toast" tag="div" class="toast-list">
      <div
        v-for="item in toasts"
        :key="item.id"
        class="toast-card"
        :class="`toast-card--${item.tone}`"
        :role="item.tone === 'danger' ? 'alert' : 'status'"
        @mouseenter="pauseTimer(item.id)"
        @mouseleave="resumeTimer(item.id)"
        @touchstart.passive="pauseTimer(item.id)"
        @touchend.passive="resumeTimer(item.id)"
      >
        <span class="toast-icon" aria-hidden="true">
          <template v-if="item.tone === 'success'">✓</template>
          <template v-else-if="item.tone === 'warning'">⚠️</template>
          <template v-else-if="item.tone === 'danger'">⛔</template>
          <template v-else>ℹ</template>
        </span>

        <div class="toast-content">
          <div v-if="item.title" class="toast-title">{{ item.title }}</div>
          <div class="toast-message">
            <span>{{ item.message }}</span>
            <span v-if="item.count > 1" class="toast-badge mono">×{{ item.count }}</span>
          </div>
        </div>

        <button
          v-if="item.closable"
          type="button"
          class="toast-close-btn"
          title="关闭提示"
          aria-label="关闭提示"
          @click.stop="dismiss(item.id)"
        >
          ×
        </button>
      </div>
    </TransitionGroup>
  </div>
</template>

<style scoped>
.industrial-toast-host {
  position: fixed;
  top: 68px;
  left: 50%;
  transform: translateX(-50%);
  width: auto;
  min-width: 320px;
  max-width: 640px;
  z-index: 5000;
  pointer-events: none;
  box-sizing: border-box;
}

.toast-list {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 8px;
  width: 100%;
}

.toast-card {
  pointer-events: auto;
  display: flex;
  align-items: center;
  gap: 12px;
  width: 100%;
  padding: 10px 14px;
  border-radius: var(--dps-radius, 4px);
  box-shadow:
    0 4px 16px rgb(0 0 0 / 16%),
    0 1px 3px rgb(0 0 0 / 10%);
  box-sizing: border-box;
  font-family: var(--dps-font-body);
  font-size: 13px;
  font-weight: 600;
  line-height: 1.4;
  backdrop-filter: blur(8px);
  transition: all 0.25s cubic-bezier(0.2, 0, 0, 1);
}

.toast-icon {
  font-size: 16px;
  flex-shrink: 0;
  display: inline-flex;
  align-items: center;
  justify-content: center;
}

.toast-content {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.toast-title {
  font-weight: 700;
  font-size: 12px;
  letter-spacing: -0.01em;
  opacity: 0.9;
}

.toast-message {
  display: flex;
  align-items: center;
  gap: 6px;
  overflow-wrap: break-word;
}

.toast-badge {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 1px 6px;
  font-size: 11px;
  font-weight: 800;
  border-radius: 9999px;
  background: currentcolor;
  color: var(--dps-surface);
  line-height: 1;
}

.toast-close-btn {
  background: transparent;
  border: none;
  color: currentcolor;
  font-size: 18px;
  font-weight: 700;
  cursor: pointer;
  padding: 0;
  width: 24px;
  height: 24px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  border-radius: var(--dps-radius, 4px);
  opacity: 0.7;
  flex-shrink: 0;
  transition:
    opacity 0.15s ease,
    background-color 0.15s ease;
}

.toast-close-btn:hover {
  opacity: 1;
  background: color-mix(in srgb, currentcolor 12%, transparent);
}

.toast-close-btn:active {
  opacity: 1;
  background: color-mix(in srgb, currentcolor 20%, transparent);
}

/* 工业语义色标绑定 (Strict Tokens & color-mix) */
.toast-card--success {
  background: color-mix(in srgb, var(--dps-success) 14%, var(--dps-surface));
  border: 1px solid var(--dps-success);
  color: var(--dps-success);
}

.toast-card--warning {
  background: color-mix(in srgb, var(--dps-warning) 14%, var(--dps-surface));
  border: 1px solid var(--dps-warning);
  color: var(--dps-warning);
}

.toast-card--danger {
  background: color-mix(in srgb, var(--dps-danger) 14%, var(--dps-surface));
  border: 1px solid var(--dps-danger);
  color: var(--dps-danger);
}

.toast-card--info {
  background: color-mix(in srgb, var(--dps-info) 14%, var(--dps-surface));
  border: 1px solid var(--dps-info);
  color: var(--dps-info);
}

/* 过渡动画 */
.dps-toast-enter-active,
.dps-toast-leave-active {
  transition: all 0.25s cubic-bezier(0.2, 0, 0, 1);
}

.dps-toast-enter-from {
  opacity: 0;
  transform: translateY(-16px) scale(0.96);
}

.dps-toast-leave-to {
  opacity: 0;
  transform: translateY(-8px) scale(0.96);
}

.dps-toast-move {
  transition: transform 0.25s ease;
}
</style>
