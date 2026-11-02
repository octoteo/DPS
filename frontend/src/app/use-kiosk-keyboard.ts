import { ref } from 'vue'

/**
 * 工业触控一体机 Kiosk 唤起屏幕触摸键盘 Hook：
 * 调用后端平台接口，在当前活跃的操作员控制台会话唤起 Windows 原生系统触摸键盘（TabTip.exe / osk.exe）。
 */
export function useKioskKeyboard() {
  const isOpening = ref(false)
  const keyboardError = ref<string | null>(null)

  /**
   * 执行唤起系统屏幕触摸键盘。
   */
  async function openTouchKeyboard(): Promise<void> {
    if (isOpening.value) return
    isOpening.value = true
    keyboardError.value = null

    try {
      const response = await window.fetch('/api/v1/system/open-keyboard', {
        method: 'POST',
        credentials: 'same-origin',
        headers: {
          Accept: 'application/json',
        },
      })

      if (!response.ok) {
        keyboardError.value = `唤起键盘失败（HTTP ${String(response.status)}）`
      }
    } catch (cause) {
      keyboardError.value = cause instanceof Error ? cause.message : '请求唤起键盘网络失败'
    } finally {
      isOpening.value = false
    }
  }

  return {
    isOpening,
    keyboardError,
    openTouchKeyboard,
  }
}
