import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import {
  initGlobalVirtualKeyboard,
  resetGlobalVirtualKeyboardState,
  useGlobalVirtualKeyboard,
  VIRTUAL_KEYBOARD_STORAGE_KEY,
} from '@/app/use-global-virtual-keyboard'

describe('useGlobalVirtualKeyboard 全局内置工业触控虚拟全键盘控制器', () => {
  beforeEach(() => {
    document.body.innerHTML = ''
    window.localStorage.clear()
    resetGlobalVirtualKeyboardState()
    // 默认测试用例显式开启自动唤起，以便检验核心按键输入与生命周期逻辑
    useGlobalVirtualKeyboard().setAutoActivation('enabled')
  })

  afterEach(() => {
    resetGlobalVirtualKeyboardState()
    window.localStorage.clear()
  })

  it('初始状态未唤起且无激活输入框', () => {
    const kb = useGlobalVirtualKeyboard()
    expect(kb.visible.value).toBe(false)
    expect(kb.activeElement.value).toBeNull()
    expect(kb.isAttached.value).toBe(false)
  })

  it('聚焦普通文本输入框时自动唤起，提取语义标题与初值', () => {
    const kb = useGlobalVirtualKeyboard()
    initGlobalVirtualKeyboard()

    const label = document.createElement('label')
    label.textContent = '操作员账号：'
    const input = document.createElement('input')
    input.value = 'admin'
    label.appendChild(input)
    document.body.appendChild(label)

    input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))

    expect(kb.visible.value).toBe(true)
    expect(kb.activeElement.value).toBe(input)
    expect(kb.currentValue.value).toBe('admin')
    expect(kb.fieldTitle.value).toBe('操作员账号')
    expect(kb.isPassword.value).toBe(false)
    expect(kb.defaultMode.value).toBe('letters')
  })

  it('聚焦密码输入框时正确识别 isPassword 状态', () => {
    const kb = useGlobalVirtualKeyboard()
    initGlobalVirtualKeyboard()

    const input = document.createElement('input')
    input.type = 'password'
    input.setAttribute('aria-label', '用户密码')
    input.value = 'secret123'
    document.body.appendChild(input)

    input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))

    expect(kb.visible.value).toBe(true)
    expect(kb.isPassword.value).toBe(true)
    expect(kb.fieldTitle.value).toBe('用户密码')
  })

  it('聚焦数字类型输入框时默认模式设为 numpad', () => {
    const kb = useGlobalVirtualKeyboard()
    initGlobalVirtualKeyboard()

    const input = document.createElement('input')
    input.type = 'text'
    input.setAttribute('inputmode', 'numeric')
    input.placeholder = '请输入端口号'
    document.body.appendChild(input)

    input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))

    expect(kb.visible.value).toBe(true)
    expect(kb.defaultMode.value).toBe('numpad')
    expect(kb.fieldTitle.value).toBe('请输入端口号')
  })

  it('正确应用豁免逻辑：disabled、readonly、data-no-keyboard 与复选框不唤起', () => {
    const kb = useGlobalVirtualKeyboard()
    initGlobalVirtualKeyboard()

    // 1. disabled
    const disabledInput = document.createElement('input')
    disabledInput.disabled = true
    document.body.appendChild(disabledInput)
    disabledInput.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
    expect(kb.visible.value).toBe(false)

    // 2. readonly
    const readonlyInput = document.createElement('input')
    readonlyInput.readOnly = true
    document.body.appendChild(readonlyInput)
    readonlyInput.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
    expect(kb.visible.value).toBe(false)

    // 3. data-no-keyboard="true"
    const exemptInput = document.createElement('input')
    exemptInput.setAttribute('data-no-keyboard', 'true')
    document.body.appendChild(exemptInput)
    exemptInput.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
    expect(kb.visible.value).toBe(false)

    // 4. .numeric-input 容器内的输入框
    const wrapper = document.createElement('div')
    wrapper.className = 'numeric-input'
    const nestedInput = document.createElement('input')
    wrapper.appendChild(nestedInput)
    document.body.appendChild(wrapper)
    nestedInput.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
    expect(kb.visible.value).toBe(false)

    // 5. checkbox
    const checkbox = document.createElement('input')
    checkbox.type = 'checkbox'
    document.body.appendChild(checkbox)
    checkbox.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
    expect(kb.visible.value).toBe(false)
  })

  it('typeChar 能够在光标位置插入字符并触发 input 与 change 事件', () => {
    const kb = useGlobalVirtualKeyboard()
    initGlobalVirtualKeyboard()

    const input = document.createElement('input')
    input.value = 'hello'
    document.body.appendChild(input)

    let inputFired = 0
    let changeFired = 0
    input.addEventListener('input', () => inputFired++)
    input.addEventListener('change', () => changeFired++)

    input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))

    // 模拟光标位于第 5 个字符末尾
    input.setSelectionRange(5, 5)
    kb.typeChar('!')

    expect(input.value).toBe('hello!')
    expect(kb.currentValue.value).toBe('hello!')
    expect(inputFired).toBe(1)
    expect(changeFired).toBe(1)

    // 模拟光标移至中间位置插入字符
    input.setSelectionRange(1, 1)
    kb.typeChar('X')
    expect(input.value).toBe('hXello!')
    expect(kb.currentValue.value).toBe('hXello!')
  })

  it('backspace 退格支持单字符删除与选区范围删除', () => {
    const kb = useGlobalVirtualKeyboard()
    initGlobalVirtualKeyboard()

    const input = document.createElement('input')
    input.value = 'ABCDEF'
    document.body.appendChild(input)

    input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))

    // 1. 光标在末尾退格
    input.setSelectionRange(6, 6)
    kb.backspace()
    expect(input.value).toBe('ABCDE')

    // 2. 选中 'CD'（索引 2 到 4）执行退格
    input.setSelectionRange(2, 4)
    kb.backspace()
    expect(input.value).toBe('ABE')
  })

  it('clear 清空当前输入框内容并同步状态', () => {
    const kb = useGlobalVirtualKeyboard()
    initGlobalVirtualKeyboard()

    const input = document.createElement('input')
    input.value = 'SOME_TEXT'
    document.body.appendChild(input)

    input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
    expect(kb.currentValue.value).toBe('SOME_TEXT')

    kb.clear()
    expect(input.value).toBe('')
    expect(kb.currentValue.value).toBe('')
  })

  it('submit 派发回车按键事件并收起虚拟键盘', () => {
    const kb = useGlobalVirtualKeyboard()
    initGlobalVirtualKeyboard()

    const input = document.createElement('input')
    input.value = 'TEST_ENTER'
    document.body.appendChild(input)

    let enterPressed = false
    input.addEventListener('keydown', (e: Event) => {
      const ke = e as KeyboardEvent
      if (ke.key === 'Enter') {
        enterPressed = true
      }
    })

    input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
    expect(kb.visible.value).toBe(true)

    kb.submit()
    expect(enterPressed).toBe(true)
    expect(kb.visible.value).toBe(false)
    expect(kb.activeElement.value).toBeNull()
  })

  it('点击外部非输入框区域时自动收起键盘，点击键盘自身元素保持打开', () => {
    const kb = useGlobalVirtualKeyboard()
    initGlobalVirtualKeyboard()

    const input = document.createElement('input')
    document.body.appendChild(input)
    input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
    expect(kb.visible.value).toBe(true)

    // 创建虚拟键盘自身 DOM 模拟点击
    const keyboardEl = document.createElement('div')
    keyboardEl.className = 'industrial-virtual-keyboard'
    const keyBtn = document.createElement('button')
    keyboardEl.appendChild(keyBtn)
    document.body.appendChild(keyboardEl)

    keyBtn.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }))
    // 点击键盘本身不应关闭
    expect(kb.visible.value).toBe(true)

    // 点击页面空白处应当关闭
    const blankDiv = document.createElement('div')
    document.body.appendChild(blankDiv)
    blankDiv.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }))
    expect(kb.visible.value).toBe(false)
  })

  it('路由跳转后自动收起键盘', () => {
    const kb = useGlobalVirtualKeyboard()
    let afterEachCallback: (() => void) | null = null
    const fakeRouter = {
      afterEach: vi.fn().mockImplementation((cb) => {
        afterEachCallback = cb
      }),
    } as any

    initGlobalVirtualKeyboard(fakeRouter)

    const input = document.createElement('input')
    document.body.appendChild(input)
    input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
    expect(kb.visible.value).toBe(true)

    // 触发路由跳转钩子
    ;(afterEachCallback as unknown as (() => void) | undefined)?.()
    expect(kb.visible.value).toBe(false)
  })

  describe('自适应环境判定与偏好持久化控制', () => {
    it('当偏好设置为 disabled 时，聚焦输入框不自动唤起键盘', () => {
      const kb = useGlobalVirtualKeyboard()
      initGlobalVirtualKeyboard()

      kb.setAutoActivation('disabled')
      expect(kb.isAutoEnabled.value).toBe(false)
      expect(window.localStorage.getItem(VIRTUAL_KEYBOARD_STORAGE_KEY)).toBe('disabled')

      const input = document.createElement('input')
      document.body.appendChild(input)
      input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))

      expect(kb.visible.value).toBe(false)
      expect(kb.activeElement.value).toBeNull()
    })

    it('toggleAutoActivation 可以在启用与禁用之间切换并同步持久化', () => {
      const kb = useGlobalVirtualKeyboard()
      kb.setAutoActivation('enabled')
      expect(kb.isAutoEnabled.value).toBe(true)

      kb.toggleAutoActivation()
      expect(kb.isAutoEnabled.value).toBe(false)
      expect(window.localStorage.getItem(VIRTUAL_KEYBOARD_STORAGE_KEY)).toBe('disabled')

      kb.toggleAutoActivation()
      expect(kb.isAutoEnabled.value).toBe(true)
      expect(window.localStorage.getItem(VIRTUAL_KEYBOARD_STORAGE_KEY)).toBe('enabled')
    })

    it('当偏好为 auto 且 URL 含有 ?touch=1 时能够自动激活', () => {
      const kb = useGlobalVirtualKeyboard()
      initGlobalVirtualKeyboard()

      // 模拟 URL 查询参数
      delete (window as any).location
      window.location = { search: '?touch=1' } as any

      kb.setAutoActivation('auto')
      expect(kb.isAutoEnabled.value).toBe(true)

      const input = document.createElement('input')
      document.body.appendChild(input)
      input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
      expect(kb.visible.value).toBe(true)
    })

    it('当偏好为 auto 且在普通桌面环境（无触控点或为精细鼠标）时保持静默关闭', () => {
      const kb = useGlobalVirtualKeyboard()
      initGlobalVirtualKeyboard()

      // 模拟普通 PC：无 touch 参数、无触控点、非 coarse 指针
      delete (window as any).location
      window.location = { search: '' } as any
      Object.defineProperty(navigator, 'maxTouchPoints', { value: 0, configurable: true })
      window.matchMedia = vi.fn().mockImplementation((query: string) => ({
        matches: query === '(pointer: fine)',
        media: query,
        onchange: null,
        addListener: vi.fn(),
        removeListener: vi.fn(),
      }))

      kb.setAutoActivation('auto')
      expect(kb.isAutoEnabled.value).toBe(false)

      const input = document.createElement('input')
      document.body.appendChild(input)
      input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
      expect(kb.visible.value).toBe(false)
    })

    it('按下 Alt+K 快捷键支持手动唤起当前聚焦输入框与收起键盘', () => {
      const kb = useGlobalVirtualKeyboard()
      initGlobalVirtualKeyboard()

      // 禁用自动唤起
      kb.setAutoActivation('disabled')

      const input = document.createElement('input')
      input.value = 'operator'
      document.body.appendChild(input)
      input.focus()

      // 此时聚焦不会自动唤起
      input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
      expect(kb.visible.value).toBe(false)

      // 按下 Alt+K
      document.dispatchEvent(
        new KeyboardEvent('keydown', {
          key: 'k',
          altKey: true,
          bubbles: true,
        }),
      )

      // 应手动唤起当前聚焦的输入框
      expect(kb.visible.value).toBe(true)
      expect(kb.activeElement.value).toBe(input)

      // 再次按下 Alt+K，应收起键盘
      document.dispatchEvent(
        new KeyboardEvent('keydown', {
          key: 'k',
          altKey: true,
          bubbles: true,
        }),
      )
      expect(kb.visible.value).toBe(false)
    })

    it('当输入框此前已聚焦时，再次点击该输入框依然能够可靠唤起虚拟键盘', () => {
      const kb = useGlobalVirtualKeyboard()
      initGlobalVirtualKeyboard()

      const input = document.createElement('input')
      input.value = 'admin'
      document.body.appendChild(input)

      // 1. 模拟初次聚焦唤起
      input.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
      expect(kb.visible.value).toBe(true)

      // 2. 用户点击收起或外部关闭，输入框依然保持聚焦状态（浏览器不会再次派发 focusin）
      kb.close()
      expect(kb.visible.value).toBe(false)

      // 3. 用户再次通过 pointerdown 点击已聚焦输入框，应立即重新唤起
      input.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }))
      expect(kb.visible.value).toBe(true)
      expect(kb.activeElement.value).toBe(input)
    })
  })
})
