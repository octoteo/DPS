import { expect, test } from '@playwright/test'

test.describe('1024x768 工控机视口与英文本地化端到端验证', () => {
  test('英文模式下 1024 视口不截断 Lock/Logout 与状态轨，且系统管理全量双语呈现', async ({ page }) => {
    await page.setViewportSize({ width: 1024, height: 768 })
    await page.goto('/')

    // 等待生产总览与顶部栏加载
    await expect(page.locator('button.tactile-btn--lock')).toBeVisible()
    await expect(page.locator('button.tactile-btn--logout')).toBeVisible()

    // 切换为英文模式
    const enButton = page.locator('.seg-pill--locale button', { hasText: 'EN' })
    await enButton.click()

    // 验证导航菜单已切换为英文
    await expect(page.getByRole('link', { name: 'Production Overview', exact: true })).toBeVisible()
    const settingsLink = page.getByRole('link', { name: 'System Settings', exact: true })
    await expect(settingsLink).toBeVisible()

    // 1. 验证顶部栏关键操作在 1024 视口内完全可见且未被溢出裁切
    const lockBtn = page.locator('button.tactile-btn--lock')
    const logoutBtn = page.locator('button.tactile-btn--logout')
    await expect(lockBtn).toBeVisible()
    await expect(logoutBtn).toBeVisible()

    const lockBox = await lockBtn.boundingBox()
    const logoutBox = await logoutBtn.boundingBox()
    expect(lockBox).not.toBeNull()
    expect(logoutBox).not.toBeNull()
    if (lockBox && logoutBox) {
      expect(lockBox.x + lockBox.width).toBeLessThanOrEqual(1024)
      expect(logoutBox.x + logoutBox.width).toBeLessThanOrEqual(1024)
    }

    // 2. 验证底部状态轨在 1024 视口内未溢出且时间列处于视口内
    const rail = page.locator('footer.runtime-rail')
    await expect(rail).toBeVisible()
    const railBox = await rail.boundingBox()
    expect(railBox).not.toBeNull()
    if (railBox) {
      expect(railBox.x + railBox.width).toBeLessThanOrEqual(1024)
    }

    const timeCell = page.locator('.runtime-rail__cell--time')
    await expect(timeCell).toBeVisible()
    const timeBox = await timeCell.boundingBox()
    expect(timeBox).not.toBeNull()
    if (timeBox) {
      expect(timeBox.x + timeBox.width).toBeLessThanOrEqual(1024)
    }

    // 3. 点击导航进入系统设置页面，验证全量英文双语呈现（表头、操作、部署参数）
    await settingsLink.click()
    await expect(page.getByRole('heading', { name: 'System & Deployment Settings' })).toBeVisible()
    await expect(page.getByRole('button', { name: '＋ Add Parameter' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Query' })).toBeVisible()

    // 验证表头全量英文
    const tableHeader = page.locator('.config-table thead')
    await expect(tableHeader.getByText('Code', { exact: true })).toBeVisible()
    await expect(tableHeader.getByText('Name', { exact: true })).toBeVisible()
    await expect(tableHeader.getByText('Current Value', { exact: true })).toBeVisible()
    await expect(tableHeader.getByText('Group', { exact: true })).toBeVisible()
    await expect(tableHeader.getByText('Type', { exact: true })).toBeVisible()
    await expect(tableHeader.getByText('Version', { exact: true })).toBeVisible()
    await expect(tableHeader.getByText('Remark', { exact: true })).toBeVisible()
    await expect(tableHeader.getByText('Actions', { exact: true })).toBeVisible()

    // 验证部署参数卡片分组全量英文
    await expect(page.getByText('Deployment Settings (Effective appsettings · Read-Only)')).toBeVisible()
    await expect(page.getByText('Security & Session')).toBeVisible()
    await expect(page.getByText('Runtime Queues')).toBeVisible()
    await expect(page.getByText('Device Communication')).toBeVisible()
    await expect(page.getByText('Persistence & Recovery')).toBeVisible()
  })
})
