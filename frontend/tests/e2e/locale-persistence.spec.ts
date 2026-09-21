import { expect, test } from '@playwright/test'

test.describe('语言切换持久化端到端验证', () => {
  test('localStorage 属性访问被禁止时仍可启动、切换并在刷新后安全回退', async ({ page }) => {
    const pageErrors: string[] = []
    page.on('pageerror', (error) => pageErrors.push(error.message))
    await page.addInitScript(() => {
      Object.defineProperty(window, 'localStorage', {
        configurable: true,
        get() {
          throw new DOMException('Access denied', 'SecurityError')
        },
      })
    })
    await page.goto('/')
    await expect(page.getByRole('link', { name: '生产总览', exact: true })).toBeVisible()
    await expect(page.locator('html')).toHaveAttribute('lang', 'zh-CN')
    await page.locator('.seg-pill--locale button', { hasText: 'EN' }).click()
    await expect(page.getByRole('link', { name: 'Production Overview', exact: true })).toBeVisible()
    await expect(page.locator('html')).toHaveAttribute('lang', 'en-US')
    await page.reload()
    await expect(page.getByRole('link', { name: '生产总览', exact: true })).toBeVisible()
    await expect(page.locator('html')).toHaveAttribute('lang', 'zh-CN')
    expect(pageErrors).toEqual([])
  })

  test('通过 UI 切换语言在页面刷新后完整持久化并支持恢复', async ({ page }) => {
    // 1. 访问首页，验证初始默认语言为中文
    await page.goto('/')

    // 验证顶部/导航栏默认中文呈现
    const overviewLinkZh = page.getByRole('link', { name: '生产总览', exact: true })
    const settingsLinkZh = page.getByRole('link', { name: '系统设置', exact: true })
    await expect(overviewLinkZh).toBeVisible()
    await expect(settingsLinkZh).toBeVisible()

    const html = page.locator('html')
    await expect(html).toHaveAttribute('lang', 'zh-CN')

    const initialStoredLocale = await page.evaluate(() =>
      window.localStorage.getItem('dps.preference.locale'),
    )
    expect(initialStoredLocale === null || initialStoredLocale === 'zh-CN').toBe(true)

    // 2. 点击语言切换胶囊中的 EN 按钮
    const enButton = page.locator('.seg-pill--locale button', { hasText: 'EN' })
    const zhButton = page.locator('.seg-pill--locale button', { hasText: '中' })

    await expect(enButton).toBeVisible()
    await expect(zhButton).toBeVisible()

    await enButton.click()

    // 断言即时切换效果：导航菜单即时刷新为英文，html lang 和 storage 联动
    const overviewLinkEn = page.getByRole('link', { name: 'Production Overview', exact: true })
    const settingsLinkEn = page.getByRole('link', { name: 'System Settings', exact: true })
    await expect(overviewLinkEn).toBeVisible()
    await expect(settingsLinkEn).toBeVisible()
    await expect(html).toHaveAttribute('lang', 'en-US')
    await expect(enButton).toHaveClass(/active/)

    const switchedLocale = await page.evaluate(() => window.localStorage.getItem('dps.preference.locale'))
    expect(switchedLocale).toBe('en-US')

    // 3. 刷新页面，验证持久化生效且首次挂载即为英文
    await page.reload()

    await expect(page.getByRole('link', { name: 'Production Overview', exact: true })).toBeVisible()
    await expect(page.getByRole('link', { name: 'System Settings', exact: true })).toBeVisible()
    await expect(page.locator('html')).toHaveAttribute('lang', 'en-US')

    const persistedLocale = await page.evaluate(() => window.localStorage.getItem('dps.preference.locale'))
    expect(persistedLocale).toBe('en-US')

    // 4. 切回中文并刷新，验证双向恢复链路成立
    const zhButtonAfterReload = page.locator('.seg-pill--locale button', { hasText: '中' })
    await zhButtonAfterReload.click()

    await expect(page.getByRole('link', { name: '生产总览', exact: true })).toBeVisible()
    await expect(page.getByRole('link', { name: '系统设置', exact: true })).toBeVisible()
    await expect(page.locator('html')).toHaveAttribute('lang', 'zh-CN')

    await page.reload()

    await expect(page.getByRole('link', { name: '生产总览', exact: true })).toBeVisible()
    await expect(page.getByRole('link', { name: '系统设置', exact: true })).toBeVisible()
    await expect(page.locator('html')).toHaveAttribute('lang', 'zh-CN')

    const restoredLocale = await page.evaluate(() => window.localStorage.getItem('dps.preference.locale'))
    expect(restoredLocale).toBe('zh-CN')
  })

  test('启动前存储读取故障时 HMI 依然正常启动并支持内存中切换语言', async ({ page }) => {
    // 注入启动前存储故障：读取偏好时抛出 SecurityError
    await page.addInitScript(() => {
      const original = window.localStorage.getItem.bind(window.localStorage)
      window.localStorage.getItem = (key: string) => {
        if (key.startsWith('dps.preference')) {
          throw new DOMException('SecurityError: The operation is insecure.', 'SecurityError')
        }
        return original(key)
      }
    })

    await page.goto('/')

    // 断言安全降级为默认中文且应用正常渲染
    const overviewLinkZh = page.getByRole('link', { name: '生产总览', exact: true })
    await expect(overviewLinkZh).toBeVisible()
    await expect(page.locator('html')).toHaveAttribute('lang', 'zh-CN')

    // 内存中点击 EN 按钮切换
    const enButton = page.locator('.seg-pill--locale button', { hasText: 'EN' })
    await enButton.click()

    // 界面与 HTML lang 依然即时更新
    const overviewLinkEn = page.getByRole('link', { name: 'Production Overview', exact: true })
    await expect(overviewLinkEn).toBeVisible()
    await expect(page.locator('html')).toHaveAttribute('lang', 'en-US')
  })

  test('切换语言时存储写入故障不阻断当前会话语言切换与界面同步', async ({ page }) => {
    // 注入写入故障：写入偏好时抛出 QuotaExceededError
    await page.addInitScript(() => {
      const original = window.localStorage.setItem.bind(window.localStorage)
      window.localStorage.setItem = (key: string, value: string) => {
        if (key.startsWith('dps.preference')) {
          throw new DOMException('The quota has been exceeded.', 'QuotaExceededError')
        }
        original(key, value)
      }
    })

    await page.goto('/')
    await expect(page.locator('html')).toHaveAttribute('lang', 'zh-CN')

    // 点击切换为 EN
    const enButton = page.locator('.seg-pill--locale button', { hasText: 'EN' })
    await enButton.click()

    // 即使写入存储失败，本次会话依然成功切换为英文
    await expect(page.getByRole('link', { name: 'Production Overview', exact: true })).toBeVisible()
    await expect(page.locator('html')).toHaveAttribute('lang', 'en-US')

    // 刷新后按实际保存值恢复（因为未写入成功，恢复为默认中文）
    await page.reload()
    await expect(page.getByRole('link', { name: '生产总览', exact: true })).toBeVisible()
    await expect(page.locator('html')).toHaveAttribute('lang', 'zh-CN')
  })
})
