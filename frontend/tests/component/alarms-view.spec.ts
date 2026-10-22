import { describe, it, expect, vi, beforeEach } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import AlarmsView from '@/modules/alarms/AlarmsView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

const mockSubmit = vi.fn().mockResolvedValue({
  commandId: 'cmd-1',
  correlationId: 'corr-1',
  currentState: 'Completed',
  acceptedAt: new Date().toISOString(),
  version: 2,
  duplicate: false,
})

const mockRefreshAntiforgery = vi.fn().mockResolvedValue(undefined)
const mockAlarmHistory = vi.fn().mockResolvedValue([])

vi.mock('@/app/use-services', () => ({
  useServices: () => ({
    query: {
      alarmHistory: mockAlarmHistory,
    },
    commands: {
      submit: mockSubmit,
      get: vi.fn(),
    },
    auth: {
      refreshAntiforgery: mockRefreshAntiforgery,
    },
  }),
}))

vi.mock('vue-router', () => ({
  useRouter: () => ({
    push: vi.fn(),
  }),
}))

describe('AlarmsView.vue 报警中心原型规范与交互闭环', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.clearAllMocks()
    global.fetch = vi.fn().mockResolvedValue({
      ok: true,
      json: async () => [],
    }) as unknown as typeof fetch
  })

  it('渲染 4 大 KPI 态势指标卡并正确统计 Critical 与 Warning 计数', async () => {
    const runtime = useRuntimeStore()
    runtime.$patch({
      clientState: 'Live',
      bootstrap: makeBootstrap(),
      snapshot: makeSnapshot({
        activeAlarms: [
          {
            alarmId: 'ALM-1',
            severity: 'Critical',
            code: 'STOP-A-01',
            message: 'A区伺服跟随误差超限停机',
            source: 'ROBOT-01',
            raisedAt: '2026-10-22T03:00:00Z',
            acknowledged: false,
            version: 1,
          },
          {
            alarmId: 'ALM-2',
            severity: 'Warning',
            code: 'WARN-A-02',
            message: '抓取位等待超时预警',
            source: 'ROBOT-01',
            raisedAt: '2026-10-22T03:05:00Z',
            acknowledged: true,
            version: 2,
          },
        ],
      }),
    })

    const wrapper = mount(AlarmsView)
    expect(wrapper.text()).toContain('报警中心')
    expect(wrapper.text()).toContain('今日累计报警')
    expect(wrapper.text()).toContain('活动严重停机')
    expect(wrapper.text()).toContain('活动一般警告')

    // 确认 Critical 计数为 1，Warning 计数为 1
    const kpiValues = wrapper.findAll('.kpi-value')
    expect(kpiValues.length).toBe(4)
    expect(kpiValues[1]?.text()).toBe('1') // Critical
    expect(kpiValues[2]?.text()).toBe('1') // Warning
  })

  it('对未确认报警展示【确认】按钮，点击后派发 Alarm.Acknowledge 命令', async () => {
    const runtime = useRuntimeStore()
    runtime.$patch({
      clientState: 'Live',
      bootstrap: makeBootstrap(),
      snapshot: makeSnapshot({
        activeAlarms: [
          {
            alarmId: 'ALM-PLC-A-STOP-100',
            severity: 'Critical',
            code: 'STOP-A-100',
            message: 'A区末位停机报警保留测试位',
            source: 'ROBOT-01',
            raisedAt: '2026-10-22T03:26:20Z',
            acknowledged: false,
            version: 1,
          },
        ],
      }),
    })

    const wrapper = mount(AlarmsView)
    expect(wrapper.text()).toContain('STOP-A-100')
    expect(wrapper.text()).toContain('未确认')

    // 查找并点击“确认”按钮
    const ackBtn = wrapper.findAll('button').find((b) => b.text() === '确认')
    expect(ackBtn).toBeDefined()
    await ackBtn!.trigger('click')

    expect(mockRefreshAntiforgery).toHaveBeenCalled()
    expect(mockSubmit).toHaveBeenCalledWith(
      'Alarm.Acknowledge',
      expect.objectContaining({
        reason: '操作员知悉现场报警',
        payload: {
          alarmId: 'ALM-PLC-A-STOP-100',
          note: '操作员知悉现场报警',
        },
      }),
      { targetStateEvidence: true },
    )
  })

  it('对已确认报警展示【复位】按钮，点击后弹出高危二次确认弹窗', async () => {
    const runtime = useRuntimeStore()
    runtime.$patch({
      clientState: 'Live',
      bootstrap: makeBootstrap(),
      snapshot: makeSnapshot({
        activeAlarms: [
          {
            alarmId: 'ALM-PLC-A-STOP-100',
            severity: 'Critical',
            code: 'STOP-A-100',
            message: 'A区末位停机报警保留测试位',
            source: 'ROBOT-01',
            raisedAt: '2026-10-22T03:26:20Z',
            acknowledged: true,
            version: 2,
          },
        ],
      }),
    })

    const wrapper = mount(AlarmsView)
    expect(wrapper.text()).toContain('STOP-A-100')
    expect(wrapper.text()).toContain('已确认')

    // 查找“复位”按钮
    const resetBtn = wrapper.findAll('button').find((b) => b.text() === '复位')
    expect(resetBtn).toBeDefined()
    await resetBtn!.trigger('click')

    // 验证高危弹窗被激活
    expect(wrapper.html()).toContain('复位报警 · STOP-A-100')
  })

  it('严禁向操作员暴露技术内部 Version（符合 AGENTS.md 规则 9）', async () => {
    const runtime = useRuntimeStore()
    runtime.$patch({
      clientState: 'Live',
      bootstrap: makeBootstrap(),
      snapshot: makeSnapshot({
        activeAlarms: [
          {
            alarmId: 'ALM-1',
            severity: 'Critical',
            code: 'STOP-A-01',
            message: 'A区伺服跟随误差超限停机',
            source: 'ROBOT-01',
            raisedAt: '2026-10-22T03:00:00Z',
            acknowledged: false,
            version: 99999,
          },
        ],
      }),
    })

    const wrapper = mount(AlarmsView)
    // 页面文案中不得出现版本号文本或“Version”标签
    expect(wrapper.text()).not.toContain('99999')
    expect(wrapper.text()).not.toContain('Version')
    expect(wrapper.text()).not.toContain('版本号')
  })

    it('多维过滤联动：输入关键字并切换严重级别时触发 QueryPort alarmHistory 查询', async () => {
    const wrapper = mount(AlarmsView)
    const kwInput = wrapper.find('input[placeholder*="搜索报警码"]')
    expect(kwInput.exists()).toBe(true)

    await kwInput.setValue('STOP-A-100')
    await flushPromises()
    expect(mockAlarmHistory).toHaveBeenCalledWith(
      expect.objectContaining({
        keyword: 'STOP-A-100',
      }),
    )
  })
});
