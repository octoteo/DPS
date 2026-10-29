import { expect, test } from '@playwright/test'

test.describe('5180 真实生产服务环境验证', () => {
  test('访问 5180 /login 聚焦用户名输入框不自动弹出虚拟键盘', async ({ page }) => {
    await page.goto('http://localhost:5180/login')
    await page.evaluate(() => localStorage.clear())
    await page.reload()

    const usernameInput = page.locator('input[autocomplete="username"]')
    await expect(usernameInput).toBeVisible()
    await usernameInput.click()
    await page.waitForTimeout(500)

    const keyboard = page.locator('.industrial-virtual-keyboard')
    await expect(keyboard).toBeHidden()
  })

  test('登录并访问 5180 /system/system-info 验证方案 A 按钮精简与发布同态', async ({ page }) => {
    await page.goto('http://localhost:5180/login')
    const usernameInput = page.locator('input[autocomplete="username"]')
    await usernameInput.fill('admin')
    const passwordInput = page.locator('input[autocomplete="current-password"]')
    await passwordInput.fill('Current-Passw0rd!')
    await page.locator('button[type="submit"]').click()
    await page.waitForURL((url) => !url.pathname.includes('/login'), { timeout: 15000 })

    await page.goto('http://localhost:5180/system/system-info')
    await expect(page.locator('.system-info-view')).toBeVisible({ timeout: 10000 })

    const headActions = page.locator('.head-actions')
    await expect(headActions.getByRole('button', { name: '刷新诊断' })).toBeVisible()
    await expect(headActions.getByRole('button', { name: '屏幕键盘' })).toBeHidden()
    await expect(headActions.getByRole('button', { name: '退出全屏' })).toBeHidden()

    const vmBlock = page.locator('.compatibility-block-banner')
    await expect(vmBlock).toHaveCount(0)
  })
})
