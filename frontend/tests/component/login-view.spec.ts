import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { flushPromises, mount } from '@vue/test-utils'
import { createDpsRouter } from '@/router'
import { appServicesKey } from '@/app/service-key'
import { i18n } from '@/i18n'
import LoginView from '@/modules/auth/LoginView.vue'
import { REMEMBER_CREDENTIALS_STORAGE_KEY, saveCredentials } from '@/modules/auth/remember-credentials'
import { useSessionStore } from '@/stores/session.store'
import type { AppServices } from '@/app/services'

describe('LoginView 登录页面密码查看与记住密码组件测试', () => {
  let pinia: ReturnType<typeof createPinia>
  let router: ReturnType<typeof createDpsRouter>
  let mockAuthLogin: ReturnType<typeof vi.fn>
  let mockCoordinatorStart: ReturnType<typeof vi.fn>
  let mockRefreshAntiforgery: ReturnType<typeof vi.fn>
  let wrapper: ReturnType<typeof mount> | null = null

  function createMockServices(): AppServices {
    mockAuthLogin = vi.fn().mockImplementation(async () => {
      const session = useSessionStore()
      session.replaceUser({
        userId: 'USER-01',
        userName: 'admin',
        displayName: '系统管理员',
        roles: ['Administrator'],
        permissions: ['System.Manage'],
        requiresPasswordChange: false,
        sessionLocked: false,
        sessionExpiresAt: '2026-11-06T12:00:00Z',
        recentReauthenticationUntil: null,
      })
      return {
        userId: 'USER-01',
        userName: 'admin',
        displayName: '系统管理员',
        requiresPasswordChange: false,
        sessionExpiresAt: '2026-11-06T12:00:00Z',
      }
    })
    mockCoordinatorStart = vi.fn().mockResolvedValue(undefined)
    mockRefreshAntiforgery = vi.fn().mockResolvedValue({
      headerName: 'X-XSRF-TOKEN',
      requestToken: 'csrf-token',
    })

    return {
      auth: {
        login: mockAuthLogin,
        refreshAntiforgery: mockRefreshAntiforgery,
      },
      coordinator: {
        start: mockCoordinatorStart,
      },
      query: {},
      commands: {},
      realtime: {},
    } as unknown as AppServices
  }

  beforeEach(async () => {
    window.localStorage.clear()
    pinia = createPinia()
    setActivePinia(pinia)
    i18n.global.locale.value = 'zh-CN'
    router = createDpsRouter(createMemoryHistory())
    await router.push('/login')
  })

  afterEach(() => {
    if (wrapper) {
      wrapper.unmount()
      wrapper = null
    }
    window.localStorage.clear()
    vi.restoreAllMocks()
  })

  it('初始状态密码框为密文，点击切换按钮能够在明文与密文之间切换，并更新 aria-label', async () => {
    const services = createMockServices()
    wrapper = mount(LoginView, {
      global: {
        plugins: [pinia, router],
        provide: {
          [appServicesKey as symbol]: services,
        },
      },
    })
    await flushPromises()

    const passwordInput = wrapper.find<HTMLInputElement>('input[autocomplete="current-password"]')
    expect(passwordInput.exists()).toBe(true)
    expect(passwordInput.attributes('type')).toBe('password')

    const toggleBtn = wrapper.find<HTMLButtonElement>('.password-toggle-btn')
    expect(toggleBtn.exists()).toBe(true)
    expect(toggleBtn.attributes('aria-label')).toBe('显示密码')
    expect(toggleBtn.attributes('title')).toBe('显示密码')

    // 触发点击显示明文
    await toggleBtn.trigger('click')
    expect(passwordInput.attributes('type')).toBe('text')
    expect(toggleBtn.attributes('aria-label')).toBe('隐藏密码')
    expect(toggleBtn.attributes('title')).toBe('隐藏密码')

    // 再次点击恢复密文
    await toggleBtn.trigger('click')
    expect(passwordInput.attributes('type')).toBe('password')
    expect(toggleBtn.attributes('aria-label')).toBe('显示密码')
  })

  it('当本地存在已保存凭据时，挂载后自动回填账号、密码并自动勾选记住密码', async () => {
    saveCredentials('preset-operator', 'PresetSecret888')

    const services = createMockServices()
    wrapper = mount(LoginView, {
      global: {
        plugins: [pinia, router],
        provide: {
          [appServicesKey as symbol]: services,
        },
      },
    })
    await flushPromises()

    const accountInput = wrapper.find<HTMLInputElement>('input[autocomplete="username"]')
    const passwordInput = wrapper.find<HTMLInputElement>('input[autocomplete="current-password"]')
    const rememberCheckbox = wrapper.find<HTMLInputElement>('input[type="checkbox"]')

    expect(accountInput.element.value).toBe('preset-operator')
    expect(passwordInput.element.value).toBe('PresetSecret888')
    expect(rememberCheckbox.element.checked).toBe(true)
  })

  it('勾选记住密码登录成功后，凭据被安全持久化至本地存储', async () => {
    const services = createMockServices()
    wrapper = mount(LoginView, {
      global: {
        plugins: [pinia, router],
        provide: {
          [appServicesKey as symbol]: services,
        },
      },
    })
    await flushPromises()

    const accountInput = wrapper.find<HTMLInputElement>('input[autocomplete="username"]')
    const passwordInput = wrapper.find<HTMLInputElement>('input[autocomplete="current-password"]')
    const rememberCheckbox = wrapper.find<HTMLInputElement>('input[type="checkbox"]')

    await accountInput.setValue('workshop-leader')
    await passwordInput.setValue('SafePass#2026')
    await rememberCheckbox.setValue(true)

    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(mockAuthLogin).toHaveBeenCalledWith({
      userName: 'workshop-leader',
      password: 'SafePass#2026',
      rememberMe: true,
    })

    const rawStored = window.localStorage.getItem(REMEMBER_CREDENTIALS_STORAGE_KEY)
    expect(rawStored).toBeTruthy()
    expect(rawStored).toContain('workshop-leader')
    expect(rawStored).not.toContain('SafePass#2026') // 确保存储已混淆
  })

  it('取消勾选记住密码并登录成功后，本地已存凭据被彻底清除', async () => {
    saveCredentials('old-user', 'OldSecret123')
    expect(window.localStorage.getItem(REMEMBER_CREDENTIALS_STORAGE_KEY)).toBeTruthy()

    const services = createMockServices()
    wrapper = mount(LoginView, {
      global: {
        plugins: [pinia, router],
        provide: {
          [appServicesKey as symbol]: services,
        },
      },
    })
    await flushPromises()

    const rememberCheckbox = wrapper.find<HTMLInputElement>('input[type="checkbox"]')
    expect(rememberCheckbox.element.checked).toBe(true)

    // 取消勾选
    await rememberCheckbox.setValue(false)

    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(mockAuthLogin).toHaveBeenCalledWith({
      userName: 'old-user',
      password: 'OldSecret123',
      rememberMe: false,
    })

    expect(window.localStorage.getItem(REMEMBER_CREDENTIALS_STORAGE_KEY)).toBeNull()
  })

  it('登录失败时不覆盖或破坏已存凭据，且输入密码被安全清空', async () => {
    saveCredentials('existing-user', 'CorrectSecret')

    const services = createMockServices()
    mockAuthLogin.mockRejectedValueOnce(new Error('账号或密码不正确'))

    wrapper = mount(LoginView, {
      global: {
        plugins: [pinia, router],
        provide: {
          [appServicesKey as symbol]: services,
        },
      },
    })
    await flushPromises()

    const passwordInput = wrapper.find<HTMLInputElement>('input[autocomplete="current-password"]')
    await passwordInput.setValue('WrongPassword')

    await wrapper.find('form').trigger('submit')
    await flushPromises()

    // 登录失败后，临时 password.value 清空，且提示错误信息
    expect(passwordInput.element.value).toBe('')
    expect(wrapper.text()).toContain('账号或密码不正确')

    // 本地存储依然完好保留原有凭据
    expect(window.localStorage.getItem(REMEMBER_CREDENTIALS_STORAGE_KEY)).toBeTruthy()
  })
})
