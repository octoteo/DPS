import { computed, ref, shallowRef } from 'vue'
import type { Router } from 'vue-router'
import { getActivePinia } from 'pinia'
import {
  usePreferencesStore,
  type VirtualKeyboardPreference,
  resolveAutoVirtualKeyboard,
} from '@/stores/preferences.store'

export type KeyboardMode = 'lowercase' | 'uppercase' | 'symbols' | 'numpad'

export interface VirtualKeyboardState {
  visible: boolean
  currentValue: string
  fieldTitle: string
  isPassword: boolean
  defaultMode: 'letters' | 'numpad'
  isAutoEnabled: boolean
}

export const VIRTUAL_KEYBOARD_STORAGE_KEY = 'dps.preference.virtual_keyboard'

/**
 * 校验当前环境与存储偏好下是否应自动唤起虚拟键盘：
 * 1. 优先读取 localStorage 中的显式配置 ('enabled' | 'disabled')；
 * 2. 若未配置或为 'auto'，执行自适应环境判定 (URL 参数或 PROD/DEV 环境)。
 */
export function checkVirtualKeyboardAutoEnabled(): boolean {
  if (typeof window === 'undefined') return true
  try {
    const stored = window.localStorage.getItem(VIRTUAL_KEYBOARD_STORAGE_KEY)
    if (stored === 'enabled') return true
    if (stored === 'disabled') return false
  } catch {
    // 降级保护
  }
  return resolveAutoVirtualKeyboard()
}

// 全局单例响应式状态
const visible = ref(false)
const activeElement = shallowRef<HTMLInputElement | HTMLTextAreaElement | null>(null)
const currentValue = ref('')
const fieldTitle = ref('屏幕键盘')
const isPassword = ref(false)
const defaultMode = ref<'letters' | 'numpad'>('letters')
const isAutoEnabled = ref(checkVirtualKeyboardAutoEnabled())

/**
 * 触发标准的原生 DOM 原型 Setter 并派发合成事件，确保 Vue 的 v-model 100% 捕获数据更新。
 */
function setNativeInputValue(element: HTMLInputElement | HTMLTextAreaElement, value: string): void {
  const prototype =
    element instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype
  const descriptor = Object.getOwnPropertyDescriptor(prototype, 'value')

  if (descriptor?.set) {
    descriptor.set.call(element, value)
  } else {
    element.value = value
  }

  element.dispatchEvent(new Event('input', { bubbles: true }))
  element.dispatchEvent(new Event('change', { bubbles: true }))
}

/**
 * 智能提取输入框的语义中文标题，用于在键盘顶部预览栏清晰展示。
 */
function extractTitle(element: HTMLInputElement | HTMLTextAreaElement): string {
  const aria = element.getAttribute('aria-label')
  if (aria && aria.trim()) return aria.trim()

  const parentLabel = element.closest('label')
  if (parentLabel) {
    const clone = parentLabel.cloneNode(true) as HTMLElement
    clone.querySelectorAll('input, textarea, select, button').forEach((el) => {
      el.remove()
    })
    const text = clone.textContent.replace(/[:：\s]/g, '').trim()
    if (text) return text
  }

  if (element.id) {
    const boundLabel = document.querySelector(`label[for="${element.id}"]`)
    if (boundLabel) {
      const text = boundLabel.textContent.replace(/[:：\s]/g, '').trim()
      if (text) return text
    }
  }

  if (element.placeholder && element.placeholder.trim()) {
    return element.placeholder.trim()
  }

  if (element.name && element.name.trim()) {
    return element.name.trim()
  }

  return '屏幕触控键盘'
}

/**
 * 判断是否应豁免此输入框（不呼出通用虚拟键盘）。
 * 若当前自动唤起处于关闭状态，则无条件豁免。
 */
function shouldExclude(target: EventTarget | null): boolean {
  if (!isAutoEnabled.value) return true
  if (!target || !(target instanceof HTMLElement)) return true
  if (!(target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement)) return true
  if (target.readOnly || target.disabled) return true
  if (target.getAttribute('data-no-keyboard') === 'true') return true
  if (target.closest('[data-no-keyboard="true"], .no-virtual-keyboard, .numeric-input')) return true

  if (target instanceof HTMLInputElement) {
    const excludedTypes = [
      'checkbox',
      'radio',
      'file',
      'button',
      'submit',
      'reset',
      'range',
      'color',
      'hidden',
    ]
    if (excludedTypes.includes(target.type.toLowerCase())) return true
  }

  return false
}

let collisionTimer: ReturnType<typeof setTimeout> | null = null

/**
 * 视口遮挡智能滚动避让：若输入框落入键盘覆盖区域，平滑滚动至居中安全区。
 */
function avoidCollision(element: HTMLInputElement | HTMLTextAreaElement): void {
  if (collisionTimer) {
    clearTimeout(collisionTimer)
  }
  collisionTimer = setTimeout(() => {
    if (typeof window === 'undefined' || typeof document === 'undefined') return
    if (!document.body.contains(element)) return
    const rect = element.getBoundingClientRect()
    // 虚拟键盘底部占用约 300px
    if (rect.bottom > window.innerHeight - 300) {
      element.scrollIntoView({ behavior: 'smooth', block: 'center' })
    }
  }, 160)
}

/**
 * 挂载并激活目标输入框。
 */
function attach(element: HTMLInputElement | HTMLTextAreaElement): void {
  activeElement.value = element
  currentValue.value = element.value
  fieldTitle.value = extractTitle(element)

  if (element instanceof HTMLInputElement) {
    isPassword.value = element.type === 'password'
    defaultMode.value =
      element.type === 'number' || element.inputMode === 'numeric' || element.inputMode === 'decimal'
        ? 'numpad'
        : 'letters'
  } else {
    isPassword.value = false
    defaultMode.value = 'letters'
  }

  visible.value = true
  avoidCollision(element)
}

/**
 * 显式展开呼出虚拟键盘（可选关联指定目标输入框）。
 */
function open(element?: HTMLInputElement | HTMLTextAreaElement | null): void {
  if (element) {
    attach(element)
  } else {
    activeElement.value = null
    currentValue.value = ''
    fieldTitle.value = '屏幕触控键盘'
    isPassword.value = false
    defaultMode.value = 'letters'
    visible.value = true
  }
}

/**
 * 收起并关闭虚拟键盘。
 */
function close(): void {
  visible.value = false
  activeElement.value = null
}

/**
 * 在当前光标位置精准插入字符。
 */
function typeChar(char: string): void {
  const el = activeElement.value
  if (!el) {
    currentValue.value += char
    return
  }

  const start = el.selectionStart ?? el.value.length
  const end = el.selectionEnd ?? el.value.length
  const raw = el.value
  const nextValue = raw.slice(0, start) + char + raw.slice(end)

  setNativeInputValue(el, nextValue)
  currentValue.value = nextValue

  const nextPos = start + char.length
  try {
    el.setSelectionRange(nextPos, nextPos)
  } catch {
    // 部分特殊 input 类型（如 number）可能不支持 setSelectionRange，安全静默
  }
}

/**
 * 在光标位置执行退格（删除前一个字符或删除选中区域）。
 */
function backspace(): void {
  const el = activeElement.value
  if (!el) {
    if (currentValue.value.length > 0) {
      currentValue.value = currentValue.value.slice(0, -1)
    }
    return
  }

  const start = el.selectionStart ?? el.value.length
  const end = el.selectionEnd ?? el.value.length
  const raw = el.value

  if (start !== end) {
    // 删掉选区
    const nextValue = raw.slice(0, start) + raw.slice(end)
    setNativeInputValue(el, nextValue)
    currentValue.value = nextValue
    try {
      el.setSelectionRange(start, start)
    } catch {
      /* ignore */
    }
    return
  }

  if (start > 0) {
    const nextValue = raw.slice(0, start - 1) + raw.slice(start)
    setNativeInputValue(el, nextValue)
    currentValue.value = nextValue
    const nextPos = start - 1
    try {
      el.setSelectionRange(nextPos, nextPos)
    } catch {
      /* ignore */
    }
  }
}

/**
 * 清空当前输入框内容。
 */
function clear(): void {
  const el = activeElement.value
  if (el) {
    setNativeInputValue(el, '')
  }
  currentValue.value = ''
}

/**
 * 确认提交并收起键盘。
 */
function submit(): void {
  const el = activeElement.value
  if (el) {
    // 派发原生 Enter 键事件，支持表单回车提交或搜索触发
    el.dispatchEvent(
      new KeyboardEvent('keydown', {
        key: 'Enter',
        code: 'Enter',
        keyCode: 13,
        which: 13,
        bubbles: true,
      }),
    )
  }
  close()
}

/**
 * 设置虚拟键盘自动唤起偏好并持久化。
 */
function setAutoActivation(preference: VirtualKeyboardPreference): void {
  if (typeof window !== 'undefined') {
    try {
      window.localStorage.setItem(VIRTUAL_KEYBOARD_STORAGE_KEY, preference)
    } catch {
      /* ignore */
    }
  }

  if (preference === 'enabled') {
    isAutoEnabled.value = true
  } else if (preference === 'disabled') {
    isAutoEnabled.value = false
    if (visible.value) close()
  } else {
    isAutoEnabled.value = resolveAutoVirtualKeyboard()
  }

  if (getActivePinia()) {
    try {
      const store = usePreferencesStore()
      if (store.virtualKeyboard !== preference) {
        store.setVirtualKeyboard(preference)
      }
    } catch {
      /* ignore */
    }
  }
}

/**
 * 切换自动唤起开关。
 */
function toggleAutoActivation(): void {
  if (isAutoEnabled.value) {
    setAutoActivation('disabled')
  } else {
    setAutoActivation('enabled')
  }
}

let isInitialized = false
let registeredRouter: Router | null = null

/**
 * 供单测或隔离环境安全重置单例状态。
 */
export function resetGlobalVirtualKeyboardState(): void {
  close()
  if (collisionTimer) {
    clearTimeout(collisionTimer)
    collisionTimer = null
  }
  isAutoEnabled.value = checkVirtualKeyboardAutoEnabled()
}

/**
 * 初始化全局虚拟键盘监听委托。
 */
export function initGlobalVirtualKeyboard(router?: Router): void {
  if (typeof window === 'undefined') return

  if (router && router !== registeredRouter) {
    registeredRouter = router
    router.afterEach(() => {
      if (visible.value) {
        close()
      }
    })
  }

  if (isInitialized) return
  isInitialized = true

  // 1. 监听全局 focusin 事件（捕获阶段），感知任意输入框获取焦点
  document.addEventListener(
    'focusin',
    (event: FocusEvent) => {
      const target = event.target
      if (shouldExclude(target)) return
      attach(target as HTMLInputElement | HTMLTextAreaElement)
    },
    true,
  )

  // 2. 监听全局 pointerdown 事件，感知点击输入框或点击外部收起
  document.addEventListener(
    'pointerdown',
    (event: PointerEvent) => {
      const target = event.target as HTMLElement | null
      if (!target) return

      // 若点击的是键盘组件本身或其子元素，保持展开
      if (target.closest('.industrial-virtual-keyboard')) return

      // 若点击的是受支持的可编辑输入框且自动唤起生效
      if (!shouldExclude(target)) {
        // 关键防御：若当前虚拟键盘未处于展开状态，或当前关联激活元素不是该输入框，立即唤起！
        // 防御场景：输入框此前已经聚焦（例如默认 focus 或用户关闭过键盘后再次点击输入框），
        // 此时浏览器不会重复触发 focusin，必须由 pointerdown 直接触发 attach 唤起。
        const inputEl = target as HTMLInputElement | HTMLTextAreaElement
        if (!visible.value || activeElement.value !== inputEl) {
          attach(inputEl)
        }
        return
      }

      // 随键盘调整布局的面板在 click 时收起，避免按下按钮时按钮移位。
      if (visible.value && !target.closest('[data-keyboard-dismiss-on-click]')) {
        close()
      }
    },
    true,
  )

  // 3. 补充监听全局 click 事件，为部分工控触摸屏或合成事件提供双重保障
  document.addEventListener(
    'click',
    (event: MouseEvent) => {
      const target = event.target as HTMLElement | null
      if (!target) return

      if (target.closest('.industrial-virtual-keyboard')) return

      if (!shouldExclude(target)) {
        const inputEl = target as HTMLInputElement | HTMLTextAreaElement
        if (!visible.value || activeElement.value !== inputEl) {
          attach(inputEl)
        }
      } else if (visible.value && target.closest('[data-keyboard-dismiss-on-click]')) {
        close()
      }
    },
    true,
  )

  // 3. 监听全局快捷键 Alt+K（切换虚拟键盘显示或自动唤起）
  document.addEventListener('keydown', (event: KeyboardEvent) => {
    if (event.altKey && (event.key === 'k' || event.key === 'K')) {
      event.preventDefault()
      if (visible.value) {
        close()
      } else {
        const active = document.activeElement
        if (
          active &&
          (active instanceof HTMLInputElement || active instanceof HTMLTextAreaElement) &&
          !active.readOnly &&
          !active.disabled
        ) {
          attach(active)
        } else {
          toggleAutoActivation()
        }
      }
    }
  })
}

/**
 * 导出响应式全局虚拟键盘管理器 Composable。
 */
export function useGlobalVirtualKeyboard() {
  return {
    visible,
    activeElement,
    currentValue,
    fieldTitle,
    isPassword,
    defaultMode,
    isAutoEnabled: computed(() => isAutoEnabled.value),
    isAttached: computed(() => activeElement.value !== null),
    attach,
    open,
    close,
    typeChar,
    backspace,
    clear,
    submit,
    shouldExclude,
    extractTitle,
    setAutoActivation,
    toggleAutoActivation,
  }
}
