import { mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import IndustrialVirtualKeyboard from '@/components/IndustrialVirtualKeyboard.vue'

describe('IndustrialVirtualKeyboard 工业触控虚拟全键盘组件', () => {
  it('当 open 为 false 时不渲染键盘', () => {
    const wrapper = mount(IndustrialVirtualKeyboard, {
      props: {
        modelValue: 'admin',
        open: false,
      },
    })
    expect(wrapper.find('.industrial-virtual-keyboard').exists()).toBe(false)
  })

  it('当 open 为 true 时渲染键盘并展示输入预览', () => {
    const wrapper = mount(IndustrialVirtualKeyboard, {
      props: {
        modelValue: 'admin',
        open: true,
        title: '用户名',
      },
    })
    expect(wrapper.find('.industrial-virtual-keyboard').exists()).toBe(true)
    expect(wrapper.find('.preview-text').text()).toBe('admin')
  })

  it('密码模式下输入预览正确掩码显示', () => {
    const wrapper = mount(IndustrialVirtualKeyboard, {
      props: {
        modelValue: 'secret123',
        open: true,
        isPassword: true,
      },
    })
    expect(wrapper.find('.preview-text').text()).toBe('●●●●●●●●●')
  })

  it('点击普通小写字母按键时发射累加后的 update:modelValue', async () => {
    const wrapper = mount(IndustrialVirtualKeyboard, {
      props: {
        modelValue: 'adm',
        open: true,
      },
    })

    const keyI = wrapper.findAll('.kb-key').find((b) => b.text() === 'i')
    expect(keyI).toBeDefined()
    await keyI!.trigger('pointerdown')

    expect(wrapper.emitted('update:modelValue')).toBeTruthy()
    expect(wrapper.emitted('update:modelValue')![0]).toEqual(['admi'])
  })

  it('点击 Shift 键切换为大写字母', async () => {
    const wrapper = mount(IndustrialVirtualKeyboard, {
      props: {
        modelValue: '',
        open: true,
      },
    })

    const shiftBtn = wrapper.find('.shift-key')
    expect(shiftBtn.text()).toContain('小写')
    await shiftBtn.trigger('pointerdown')

    expect(shiftBtn.text()).toContain('大写')
    const keyA = wrapper.findAll('.kb-key').find((b) => b.text() === 'A')
    expect(keyA).toBeDefined()
    await keyA!.trigger('pointerdown')

    expect(wrapper.emitted('update:modelValue')![0]).toEqual(['A'])
  })

  it('退格键 Backspace 正确删除末尾字符', async () => {
    const wrapper = mount(IndustrialVirtualKeyboard, {
      props: {
        modelValue: 'admin1',
        open: true,
      },
    })

    const backspaceBtn = wrapper.find('.backspace-key')
    await backspaceBtn.trigger('pointerdown')

    expect(wrapper.emitted('update:modelValue')![0]).toEqual(['admin'])
  })

  it('清空按钮正确发射空字符串', async () => {
    const wrapper = mount(IndustrialVirtualKeyboard, {
      props: {
        modelValue: 'some_long_text',
        open: true,
      },
    })

    const clearBtn = wrapper.find('.kb-ctrl-btn.danger')
    await clearBtn.trigger('pointerdown')

    expect(wrapper.emitted('update:modelValue')![0]).toEqual([''])
  })

  it('点击完成按钮发射 submit 与 update:open: false', async () => {
    const wrapper = mount(IndustrialVirtualKeyboard, {
      props: {
        modelValue: 'admin',
        open: true,
      },
    })

    const enterBtn = wrapper.find('.enter-key')
    await enterBtn.trigger('pointerdown')

    expect(wrapper.emitted('submit')).toBeTruthy()
    expect(wrapper.emitted('update:open')![0]).toEqual([false])
  })

  it('点击九宫格切换按钮进入纯数字模式', async () => {
    const wrapper = mount(IndustrialVirtualKeyboard, {
      props: {
        modelValue: '',
        open: true,
      },
    })

    const numToggleBtn = wrapper.findAll('.kb-ctrl-btn').find((b) => b.text() === '数字键')
    expect(numToggleBtn).toBeDefined()
    await numToggleBtn!.trigger('pointerdown')

    expect(wrapper.find('.numpad-container').exists()).toBe(true)
    const num7 = wrapper.findAll('.numpad-key').find((b) => b.text() === '7')
    expect(num7).toBeDefined()
    await num7!.trigger('pointerdown')

    expect(wrapper.emitted('update:modelValue')![0]).toEqual(['7'])
  })
})
