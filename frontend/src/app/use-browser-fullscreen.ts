import { getCurrentScope, onScopeDispose, ref, type Ref } from 'vue'

/**
 * 浏览器原生全屏能力与交互 Hook
 *
 * 专用于普通桌面/移动浏览器下手动触发 HTML5 Fullscreen API，
 * 实现与工控机 Kiosk 进程级全屏（退出杀进程）彻底解耦的纯前端视口全屏控制。
 */
export interface BrowserFullscreenReturn {
  /** 当前是否处于浏览器全屏模式 */
  isFullscreen: Ref<boolean>
  /** 当前环境是否支持全屏 API */
  isSupported: Ref<boolean>
  /** 切换浏览器全屏状态 */
  toggleFullscreen: (element?: HTMLElement) => Promise<boolean>
  /** 进入全屏 */
  enterFullscreen: (element?: HTMLElement) => Promise<boolean>
  /** 退出全屏 */
  exitFullscreen: () => Promise<boolean>
  /** 手动清理事件监听（主要用于测试或非作用域生命周期管理） */
  cleanup: () => void
}

/**
 * 检查当前宿主环境是否支持 Fullscreen API
 */
function checkFullscreenSupported(): boolean {
  if (typeof document === 'undefined') return false
  const doc = document as unknown as {
    fullscreenEnabled?: boolean
    webkitFullscreenEnabled?: boolean
    mozFullScreenEnabled?: boolean
    msFullscreenEnabled?: boolean
  }
  return Boolean(
    doc.fullscreenEnabled ||
    doc.webkitFullscreenEnabled ||
    doc.mozFullScreenEnabled ||
    doc.msFullscreenEnabled,
  )
}

/**
 * 获取当前处于全屏状态的 DOM 元素
 */
function getCurrentFullscreenElement(): Element | null {
  if (typeof document === 'undefined') return null
  const doc = document as unknown as {
    fullscreenElement?: Element | null
    webkitFullscreenElement?: Element | null
    mozFullScreenElement?: Element | null
    msFullscreenElement?: Element | null
  }
  return (
    doc.fullscreenElement ??
    doc.webkitFullscreenElement ??
    doc.mozFullScreenElement ??
    doc.msFullscreenElement ??
    null
  )
}

/**
 * 手动触发浏览器全屏 Composable
 */
export function useBrowserFullscreen(): BrowserFullscreenReturn {
  const isSupported = ref(checkFullscreenSupported())
  const isFullscreen = ref(getCurrentFullscreenElement() !== null)

  function handleFullscreenChange(): void {
    isFullscreen.value = getCurrentFullscreenElement() !== null
  }

  // 绑定原生全屏状态变更事件（支持用户按 F11 / Esc 或调用 API 触发的双向同步）
  if (typeof document !== 'undefined') {
    document.addEventListener('fullscreenchange', handleFullscreenChange)
    document.addEventListener('webkitfullscreenchange', handleFullscreenChange)
  }

  function cleanup(): void {
    if (typeof document !== 'undefined') {
      document.removeEventListener('fullscreenchange', handleFullscreenChange)
      document.removeEventListener('webkitfullscreenchange', handleFullscreenChange)
    }
  }

  // 如果处于活跃的 Vue effect scope 中，自动在销毁时注销事件监听
  if (getCurrentScope()) {
    onScopeDispose(cleanup)
  }

  /**
   * 进入全屏模式
   * @param element 目标元素，默认整个页面根节点 document.documentElement
   */
  async function enterFullscreen(element?: HTMLElement): Promise<boolean> {
    const target = element ?? (typeof document !== 'undefined' ? document.documentElement : null)
    if (!target) return false

    try {
      const el = target as unknown as {
        requestFullscreen?: () => Promise<void>
        webkitRequestFullscreen?: () => Promise<void>
        mozRequestFullScreen?: () => Promise<void>
        msRequestFullscreen?: () => Promise<void>
      }

      if (typeof el.requestFullscreen === 'function') {
        await el.requestFullscreen()
        return true
      } else if (typeof el.webkitRequestFullscreen === 'function') {
        await el.webkitRequestFullscreen()
        return true
      } else if (typeof el.mozRequestFullScreen === 'function') {
        await el.mozRequestFullScreen()
        return true
      } else if (typeof el.msRequestFullscreen === 'function') {
        await el.msRequestFullscreen()
        return true
      }
    } catch (cause) {
      console.warn('[DPS HMI] 触发浏览器全屏被拦截或失败:', cause)
    }
    return false
  }

  /**
   * 退出全屏模式
   */
  async function exitFullscreen(): Promise<boolean> {
    if (typeof document === 'undefined') return false

    try {
      const doc = document as unknown as {
        exitFullscreen?: () => Promise<void>
        webkitExitFullscreen?: () => Promise<void>
        mozCancelFullScreen?: () => Promise<void>
        msExitFullscreen?: () => Promise<void>
      }

      if (typeof doc.exitFullscreen === 'function') {
        await doc.exitFullscreen()
        return true
      } else if (typeof doc.webkitExitFullscreen === 'function') {
        await doc.webkitExitFullscreen()
        return true
      } else if (typeof doc.mozCancelFullScreen === 'function') {
        await doc.mozCancelFullScreen()
        return true
      } else if (typeof doc.msExitFullscreen === 'function') {
        await doc.msExitFullscreen()
        return true
      }
    } catch (cause) {
      console.warn('[DPS HMI] 退出浏览器全屏失败:', cause)
    }
    return false
  }

  /**
   * 切换全屏/窗口显示
   */
  async function toggleFullscreen(element?: HTMLElement): Promise<boolean> {
    if (isFullscreen.value) {
      return await exitFullscreen()
    } else {
      return await enterFullscreen(element)
    }
  }

  return {
    isFullscreen,
    isSupported,
    toggleFullscreen,
    enterFullscreen,
    exitFullscreen,
    cleanup,
  }
}
