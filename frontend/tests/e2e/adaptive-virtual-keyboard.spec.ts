import { expect, test } from '@playwright/test'

test.describe('触控虚拟键盘自适应环境与偏好持久化端到端验证', () => {
  test.beforeEach(async ({ page }) => {
    await page.setViewportSize({ width: 1024, height: 768 })
  })

  test('显式非触控模式 (?touch=0) 访问 /login 时点击输入框不弹出虚拟键盘', async ({ page }) => {
    await page.goto('/login?touch=0')
    await page.evaluate(() => localStorage.clear())
    await page.reload()

    const usernameInput = page.locator('input[autocomplete="username"]')
    await expect(usernameInput).toBeVisible()
    await usernameInput.click()
    await page.waitForTimeout(400)

    const keyboard = page.locator('.industrial-virtual-keyboard')
    await expect(keyboard).toBeHidden()
  })

  test('URL 携带 ?touch=1 时点击输入框自动弹出虚拟键盘且展示自动唤起开关', async ({ page }) => {
    await page.goto('/login?touch=1')
    await page.evaluate(() => localStorage.clear())
    await page.reload()

    const usernameInput = page.locator('input[autocomplete="username"]')
    await expect(usernameInput).toBeVisible()
    await usernameInput.click()

    const keyboard = page.locator('.industrial-virtual-keyboard')
    await expect(keyboard).toBeVisible()

    const autoBtn = page.locator('.auto-activation-btn')
    await expect(autoBtn).toBeVisible()
    await expect(autoBtn).toContainText('自动唤起: 开')
  })

  test('点击【自动唤起: 开】切换为关闭后键盘收起并写入 localStorage 偏好保持禁用', async ({ page }) => {
    await page.goto('/login?touch=1')
    await page.evaluate(() => localStorage.clear())
    await page.reload()

    const usernameInput = page.locator('input[autocomplete="username"]')
    await expect(usernameInput).toBeVisible()
    await usernameInput.click()

    const keyboard = page.locator('.industrial-virtual-keyboard')
    await expect(keyboard).toBeVisible()

    const autoBtn = page.locator('.auto-activation-btn')
    await expect(autoBtn).toBeVisible()
    await autoBtn.click()

    // 切换为关闭后，虚拟键盘应立即收起
    await expect(keyboard).toBeHidden()

    // 验证 localStorage 持久化为 disabled
    const stored = await page.evaluate(() => localStorage.getItem('dps.preference.virtual_keyboard'))
    expect(stored).toBe('disabled')

    // 再次点击输入框，因偏好为 disabled，不再自动唤起
    await usernameInput.click()
    await page.waitForTimeout(300)
    await expect(keyboard).toBeHidden()
  })

  test('按下 Alt+K 快捷键支持手动唤起与收起虚拟键盘', async ({ page }) => {
    await page.goto('/login?touch=0')
    await page.evaluate(() => localStorage.clear())
    await page.reload()

    const usernameInput = page.locator('input[autocomplete="username"]')
    await expect(usernameInput).toBeVisible()
    await usernameInput.focus()

    // 默认不弹出
    const keyboard = page.locator('.industrial-virtual-keyboard')
    await expect(keyboard).toBeHidden()

    // 按下 Alt+K 手动呼出
    await page.keyboard.press('Alt+KeyK')
    await expect(keyboard).toBeVisible()

    // 再次按下 Alt+K 收起
    await page.keyboard.press('Alt+KeyK')
    await expect(keyboard).toBeHidden()
  })
})
