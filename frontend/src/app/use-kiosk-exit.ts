import { ref } from 'vue'

const LOGO_EXIT_TARGET_CLICKS = 5
const LOGO_EXIT_TIMEOUT_MS = 1500

/**
 * 工业触控一体机 Kiosk 退出全屏隐蔽手势 Hook：
 * 连续快速点击 5 次品牌 Logo 时触发退出全屏，恢复 Windows 桌面操作。
 */
export function useKioskExit() {
  const clickCount = ref(0)
  const isExiting = ref(false)
  const exitError = ref<string | null>(null)
  let timer: ReturnType<typeof setTimeout> | null = null

  /**
   * 执行退出全屏：先行退出 HTML5 全屏，随后调用后端服务精准终止 KioskLauncher 与 Edge 进程。
   */
  async function performExit(): Promise<void> {
    if (isExiting.value) return
    isExiting.value = true
    exitError.value = null

    // 1. 如果处于 HTML5 标准全屏模式，先行调用退出全屏 API
    if (typeof document !== 'undefined' && document.fullscreenElement) {
      try {
        await document.exitFullscreen()
      } catch {
        // 忽略非用户手势上下文引发的浏览器退出全屏异常
      }
    }

    // 2. 调用后端系统接口终止一体机 KioskLauncher 守护进程与全屏 Edge 进程
    try {
      const response = await window.fetch('/api/v1/system/exit-kiosk', {
        method: 'POST',
        credentials: 'same-origin',
        headers: {
          Accept: 'application/json',
        },
      })

      if (!response.ok) {
        exitError.value = `退出全屏失败（HTTP ${response.status}）`
        isExiting.value = false
      }
    } catch (cause) {
      exitError.value = cause instanceof Error ? cause.message : '请求退出全屏网络失败'
      isExiting.value = false
    }
  }

  /**
   * 点击 Logo 处理函数：1.5 秒内连续点击达到 5 次时触发退出全屏。
   */
  function handleLogoClick(_event?: Event): void {
    if (isExiting.value) return

    clickCount.value++

    if (timer !== null) {
      clearTimeout(timer)
    }

    if (clickCount.value >= LOGO_EXIT_TARGET_CLICKS) {
      clickCount.value = 0
      void performExit()
      return
    }

    timer = setTimeout(() => {
      clickCount.value = 0
    }, LOGO_EXIT_TIMEOUT_MS)
  }

  return {
    clickCount,
    isExiting,
    exitError,
    handleLogoClick,
    performExit,
  }
}
