import { mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import SearchableSelect from '@/components/SearchableSelect.vue'

/**
 * 可搜索下拉组件测试。
 *
 * 关注点（Why）：成品可选范围达 428 项，必须保证：
 * 1. 输入即可过滤（编码与名称都参与匹配）；
 * 2. 点击候选项才产生值变更 —— 自由文本绝不写回 v-model，从源头杜绝非法编码进入业务命令；
 * 3. 失焦/Esc 收起后输入框回显已选标签而不是残留关键字。
 */
const options = [
  { value: '1100010302', label: '1100010302 · 等径直通F20-S32x32（白）', hint: '包装 5100000538' },
  { value: '1100010299', label: '1100010299 · 等径直通F20-S16x16（白）', hint: '包装 5100000539' },
  { value: '1100010973', label: '1100010973 · 透气帽F30-M50', hint: '包装 5100000544' },
]

describe('SearchableSelect', () => {
  it('未聚焦时回显已选标签，不暴露内部关键字', () => {
    const wrapper = mount(SearchableSelect, {
      props: { modelValue: '1100010973', options, ariaLabel: '成品物料' },
    })

    const input = wrapper.get('input')
    expect(input.element.value).toBe('1100010973 · 透气帽F30-M50')
  })

  it('输入关键字可按编码过滤候选项', async () => {
    const wrapper = mount(SearchableSelect, { props: { modelValue: '', options } })
    const input = wrapper.get('input')

    await input.trigger('focus')
    await input.setValue('1100010973')

    const items = wrapper.findAll('.searchable-select__option')
    expect(items).toHaveLength(1)
    expect(items[0]?.text()).toContain('透气帽F30-M50')
  })

  it('输入关键字可按名称过滤候选项', async () => {
    const wrapper = mount(SearchableSelect, { props: { modelValue: '', options } })
    const input = wrapper.get('input')

    await input.trigger('focus')
    await input.setValue('透气帽')

    const items = wrapper.findAll('.searchable-select__option')
    expect(items).toHaveLength(1)
    expect(items[0]?.text()).toContain('1100010973')
  })

  it('点击候选项才更新 modelValue，自由文本不会写回', async () => {
    const wrapper = mount(SearchableSelect, { props: { modelValue: '', options } })
    const input = wrapper.get('input')

    await input.trigger('focus')
    await input.setValue('任意不存在的编码')

    // 仅输入不触发 update:modelValue
    expect(wrapper.emitted('update:modelValue')).toBeUndefined()

    // 无匹配时给出空态提示
    expect(wrapper.get('.searchable-select__empty').text()).toBe('无可选项')

    await input.setValue('1100010299')
    await wrapper.get('.searchable-select__option').trigger('pointerdown')

    expect(wrapper.emitted('update:modelValue')?.[0]).toEqual(['1100010299'])
  })

  it('键盘上下选择与回车提交', async () => {
    const wrapper = mount(SearchableSelect, { props: { modelValue: '', options } })
    const input = wrapper.get('input')

    await input.trigger('focus')
    await input.trigger('keydown', { key: 'ArrowDown' })
    await input.trigger('keydown', { key: 'ArrowDown' })
    await input.trigger('keydown', { key: 'Enter' })

    expect(wrapper.emitted('update:modelValue')?.[0]).toEqual(['1100010299'])
  })

  it('Esc 收起列表且不改变已选值', async () => {
    const wrapper = mount(SearchableSelect, {
      props: { modelValue: '1100010302', options },
    })
    const input = wrapper.get('input')

    await input.trigger('focus')
    await input.setValue('透气帽')
    await input.trigger('keydown', { key: 'Escape' })

    expect(wrapper.find('.searchable-select__list').exists()).toBe(false)
    expect(wrapper.emitted('update:modelValue')).toBeUndefined()
    // 收起后回显已选标签，不残留关键字
    expect(input.element.value).toBe('1100010302 · 等径直通F20-S32x32（白）')
  })

  it('禁用时不展开候选列表', async () => {
    const wrapper = mount(SearchableSelect, {
      props: { modelValue: '', options, disabled: true },
    })

    await wrapper.get('input').trigger('focus')

    expect(wrapper.find('.searchable-select__list').exists()).toBe(false)
    expect(wrapper.get('input').attributes('disabled')).toBeDefined()
  })
})
