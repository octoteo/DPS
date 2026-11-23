import { readonly, ref, type DeepReadonly, type Ref } from 'vue'

export type ToastTone = 'success' | 'warning' | 'danger' | 'info'

export interface ToastOptions {
  tone?: ToastTone | undefined
  durationMs?: number | undefined
  title?: string | undefined
  closable?: boolean | undefined
  dedupKey?: string | undefined
}

export interface ToastItem {
  id: string
  message: string
  tone: ToastTone
  durationMs: number
  createdAt: number
  count: number
  closable: boolean
  title?: string | undefined
  dedupKey: string
}

const MAX_TOASTS = 3
const DEFAULT_DURATION_MS = 4000

// 全局单例状态与计时器映射
const toasts = ref<ToastItem[]>([])
const timerMap = new Map<string, ReturnType<typeof setTimeout>>()
const remainingMap = new Map<string, { start: number; remaining: number }>()

function clearToastTimer(id: string): void {
  const timer = timerMap.get(id)
  if (timer !== undefined) {
    clearTimeout(timer)
    timerMap.delete(id)
  }
  remainingMap.delete(id)
}

function scheduleDismiss(id: string, durationMs: number): void {
  clearToastTimer(id)
  if (durationMs <= 0) return

  remainingMap.set(id, { start: Date.now(), remaining: durationMs })
  const timer = setTimeout(() => {
    dismiss(id)
  }, durationMs)
  timerMap.set(id, timer)
}

function dismiss(id: string): void {
  clearToastTimer(id)
  const idx = toasts.value.findIndex((t) => t.id === id)
  if (idx !== -1) {
    toasts.value.splice(idx, 1)
  }
}

function clear(): void {
  for (const id of timerMap.keys()) {
    clearToastTimer(id)
  }
  timerMap.clear()
  remainingMap.clear()
  toasts.value = []
}

function pauseTimer(id: string): void {
  const meta = remainingMap.get(id)
  const timer = timerMap.get(id)
  if (meta && timer !== undefined) {
    clearTimeout(timer)
    timerMap.delete(id)
    const elapsed = Date.now() - meta.start
    meta.remaining = Math.max(0, meta.remaining - elapsed)
  }
}

function resumeTimer(id: string): void {
  const meta = remainingMap.get(id)
  if (meta && meta.remaining > 0) {
    scheduleDismiss(id, meta.remaining)
  }
}

function show(message: string, options?: ToastOptions | ToastTone): string {
  const normalizedOptions: ToastOptions =
    typeof options === 'string' ? { tone: options } : (options ?? {})

  const tone: ToastTone = normalizedOptions.tone ?? 'info'
  const durationMs: number = normalizedOptions.durationMs ?? DEFAULT_DURATION_MS
  const closable: boolean = normalizedOptions.closable ?? true
  const title: string | undefined = normalizedOptions.title
  const dedupKey: string = normalizedOptions.dedupKey ?? `${tone}:${title ?? ''}:${message}`

  // 1. 同质消息突发洪峰防爆合并 (Coalescing / Flood Protection)
  const existing = toasts.value.find((t) => t.dedupKey === dedupKey)
  if (existing) {
    existing.count += 1
    existing.createdAt = Date.now()
    if (durationMs > 0) {
      scheduleDismiss(existing.id, durationMs)
    }
    return existing.id
  }

  // 2. 容量熔断 (Capacity Hard Cap)：超出 MAX_TOASTS 时 FIFO 挤出最旧一条
  while (toasts.value.length >= MAX_TOASTS) {
    const oldest = toasts.value[0]
    if (oldest) {
      dismiss(oldest.id)
    } else {
      break
    }
  }

  // 3. 创建新 Toast
  const id = `toast-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 7)}`
  const item: ToastItem = {
    id,
    message,
    tone,
    durationMs,
    createdAt: Date.now(),
    count: 1,
    closable,
    title,
    dedupKey,
  }

  toasts.value.push(item)

  if (durationMs > 0) {
    scheduleDismiss(id, durationMs)
  }

  // 控制台审计回溯：关键错误同步输出
  if (tone === 'danger') {
    console.error(`[DPS Toast Alert] ${title ? `${title}: ` : ''}${message}`)
  }

  return id
}

function success(message: string, durationMs?: number): string {
  return show(message, durationMs !== undefined ? { tone: 'success', durationMs } : { tone: 'success' })
}

function warning(message: string, durationMs?: number): string {
  return show(message, durationMs !== undefined ? { tone: 'warning', durationMs } : { tone: 'warning' })
}

function danger(message: string, durationMs?: number): string {
  return show(message, durationMs !== undefined ? { tone: 'danger', durationMs } : { tone: 'danger' })
}

function info(message: string, durationMs?: number): string {
  return show(message, durationMs !== undefined ? { tone: 'info', durationMs } : { tone: 'info' })
}

export function useToast(): {
  toasts: DeepReadonly<Ref<ToastItem[]>>
  show: (message: string, options?: ToastOptions | ToastTone) => string
  success: (message: string, durationMs?: number) => string
  warning: (message: string, durationMs?: number) => string
  danger: (message: string, durationMs?: number) => string
  info: (message: string, durationMs?: number) => string
  dismiss: (id: string) => void
  clear: () => void
  pauseTimer: (id: string) => void
  resumeTimer: (id: string) => void
} {
  return {
    toasts: readonly(toasts) as DeepReadonly<Ref<ToastItem[]>>,
    show,
    success,
    warning,
    danger,
    info,
    dismiss,
    clear,
    pauseTimer,
    resumeTimer,
  }
}
