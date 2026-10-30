import { createPinia, setActivePinia } from 'pinia'
import { mount } from '@vue/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { routerKey } from 'vue-router'
import { i18n } from '@/i18n'
import WorkstationLayout from '@/layouts/WorkstationLayout.vue'
import { appServicesKey } from '@/app/service-key'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

const routerMock = {
  push: vi.fn(),
  replace: vi.fn(),
  currentRoute: { value: { path: '/overview' } },
}

const mockServices = {
  auth: {
    logout: vi.fn(),
    lock: vi.fn(),
  },
  coordinator: {
    reset: vi.fn(),
  },
}

describe('WorkstationLayout 顶栏手动浏览器全屏按钮交互组件测试', () => {
  let requestFsMock: ReturnType<typeof vi.fn>
  let exitFsMock: ReturnType<typeof vi.fn>

  beforeEach(() => {
    setActivePinia(createPinia())
    i18n.global.locale.value = 'zh-CN'

    const session = useSessionStore()
    session.replaceUser({
      userId: 'test-eng',
      userName: 'engineer',
      displayName: '测试工程师',
      roles: ['Engineer'],
      permissions: ['Production.Read', 'Production.Operate'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })

    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap({
      currentUser: session.user,
      serviceReady: true,
      operationalReady: true,
    })
    runtime.snapshot = makeSnapshot()

    Object.defineProperty(document, 'fullscreenEnabled', {
      configurable: true,
      value: true,
    })
    Object.defineProperty(document, 'fullscreenElement', {
      configurable: true,
      value: null,
    })
    requestFsMock = vi.fn().mockResolvedValue(undefined)
    exitFsMock = vi.fn().mockResolvedValue(undefined)
    document.documentElement.requestFullscreen = requestFsMock
    document.exitFullscreen = exitFsMock
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('在支持 Fullscreen API 的环境下渲染全屏切换按钮，并展示“全屏”文案与提示', () => {
    const wrapper = mount(WorkstationLayout, {
      global: {
        plugins: [i18n],
        provide: {
          [routerKey as symbol]: routerMock,
          [appServicesKey as symbol]: mockServices,
        },
        stubs: {
          RouterLink: { template: '<a><slot /></a>' },
          RouterView: { template: '<div class="stubbed-view" />' },
          AlarmBanner: { template: '<div class="alarm-banner" />' },
          RecoveryBanner: { template: '<div class="recovery-banner" />' },
          RuntimeStatusRail: { template: '<div class="status-rail" />' },
          WorkstationLockOverlay: { template: '<div />' },
          PlcAlarmModal: { template: '<div />' },
          DevSimulationDock: { template: '<div />' },
        },
      },
    })

    const fsBtn = wrapper.find('.tactile-btn--fullscreen')
    expect(fsBtn.exists()).toBe(true)
    expect(fsBtn.text()).toContain('全屏')
    expect(fsBtn.attributes('title')).toBe('进入浏览器全屏显示 (F11)')
    expect(fsBtn.classes()).not.toContain('active')
  })

  it('点击全屏按钮触发 documentElement.requestFullscreen，并在全屏就绪时响应式更新为“退出全屏”', async () => {
    let currentFs: Element | null = null
    Object.defineProperty(document, 'fullscreenElement', {
      configurable: true,
      get: () => currentFs,
    })

    const wrapper = mount(WorkstationLayout, {
      global: {
        plugins: [i18n],
        provide: {
          [routerKey as symbol]: routerMock,
          [appServicesKey as symbol]: mockServices,
        },
        stubs: {
          RouterLink: { template: '<a><slot /></a>' },
          RouterView: { template: '<div />' },
          AlarmBanner: { template: '<div />' },
          RecoveryBanner: { template: '<div />' },
          RuntimeStatusRail: { template: '<div />' },
          WorkstationLockOverlay: { template: '<div />' },
          PlcAlarmModal: { template: '<div />' },
          DevSimulationDock: { template: '<div />' },
        },
      },
    })

    const fsBtn = wrapper.find('.tactile-btn--fullscreen')
    await fsBtn.trigger('click')

    expect(requestFsMock).toHaveBeenCalled()

    // 模拟原生浏览器触发 fullscreenchange 成为全屏
    currentFs = document.documentElement
    document.dispatchEvent(new Event('fullscreenchange'))
    await wrapper.vm.$nextTick()

    expect(fsBtn.classes()).toContain('active')
    expect(fsBtn.text()).toContain('退出全屏')
    expect(fsBtn.attributes('title')).toBe('退出浏览器全屏显示 (Esc)')

    // 再次点击应触发 exitFullscreen
    await fsBtn.trigger('click')
    expect(exitFsMock).toHaveBeenCalled()
  })


  it('顶栏渲染屏幕键盘控制按钮，点击可触发虚拟键盘切换', async () => {
    const wrapper = mount(WorkstationLayout, {
      global: {
        plugins: [i18n],
        provide: {
          [routerKey as symbol]: routerMock,
          [appServicesKey as symbol]: mockServices,
        },
        stubs: {
          RouterLink: { template: '<a><slot /></a>' },
          RouterView: { template: '<div class="stubbed-view" />' },
          AlarmBanner: { template: '<div class="alarm-banner" />' },
          RecoveryBanner: { template: '<div class="recovery-banner" />' },
          RuntimeStatusRail: { template: '<div class="status-rail" />' },
          WorkstationLockOverlay: { template: '<div />' },
          PlcAlarmModal: { template: '<div />' },
          DevSimulationDock: { template: '<div />' },
        },
      },
    })

    const kbBtn = wrapper.find('.tactile-btn--keyboard')
    expect(kbBtn.exists()).toBe(true)
    expect(kbBtn.text()).toContain('键盘')
    expect(kbBtn.attributes('title')).toBe('点击呼出或切换触控虚拟键盘 (Alt+K)')

    await kbBtn.trigger('click')
    expect(kbBtn.classes()).toContain('active')
  })

  it('当浏览器环境不支持全屏时（fullscreenEnabled 为 false），全屏按钮优雅隐藏', () => {
    Object.defineProperty(document, 'fullscreenEnabled', {
      configurable: true,
      value: false,
    })

    const wrapper = mount(WorkstationLayout, {
      global: {
        plugins: [i18n],
        provide: {
          [routerKey as symbol]: routerMock,
          [appServicesKey as symbol]: mockServices,
        },
        stubs: {
          RouterLink: { template: '<a><slot /></a>' },
          RouterView: { template: '<div />' },
          AlarmBanner: { template: '<div />' },
          RecoveryBanner: { template: '<div />' },
          RuntimeStatusRail: { template: '<div />' },
          WorkstationLockOverlay: { template: '<div />' },
          PlcAlarmModal: { template: '<div />' },
          DevSimulationDock: { template: '<div />' },
        },
      },
    })

    const fsBtn = wrapper.find('.tactile-btn--fullscreen')
    expect(fsBtn.exists()).toBe(false)
  })
})
