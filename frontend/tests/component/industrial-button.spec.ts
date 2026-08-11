import { describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import IndustrialButton from '@/components/IndustrialButton.vue'

describe('IndustrialButton', () => {
  it('exposes the blocking reason when disabled', () => {
    const wrapper = mount(IndustrialButton, {
      props: { disabled: true, disabledReason: 'Quality is STALE' },
      slots: { default: 'Start' },
    })
    expect(wrapper.get('button').attributes('disabled')).toBeDefined()
    expect(wrapper.get('button').attributes('title')).toBe('Quality is STALE')
    expect(wrapper.get('button').attributes('data-disabled-reason')).toBe('Quality is STALE')
  })
})
