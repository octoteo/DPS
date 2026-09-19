import { expect, test } from '@playwright/test'

test.describe('语言切换持久化端到端验证', () => {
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
})
