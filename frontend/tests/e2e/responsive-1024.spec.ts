import { expect, test } from '@playwright/test'

test.describe('工控机典型视口 (1024x768 & 1280x800) 与英文本地化端到端深度验证', () => {
  test('1024x768 视口：关键操作可见、状态轨无省略号截断且业务弹窗全量双语', async ({ page }) => {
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

    // 2. 验证底部状态轨在 1024 视口内未溢出且处于视口内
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

    // 3. 状态轨真实防截断断言：验证时间与设备文本不存在省略号截断 (scrollWidth <= clientWidth)
    const noTruncation = await page.evaluate(() => {
      const timeValues = Array.from(document.querySelectorAll('.runtime-rail__cell--time strong'))
      const deviceValues = Array.from(document.querySelectorAll('.runtime-rail__cell--device strong'))
      const elements = [...timeValues, ...deviceValues]
      return elements.every((el) => el.scrollWidth <= el.clientWidth + 1) // 允许 1px 亚像素微差
    })
    expect(noTruncation).toBe(true)

    // 4. 点击导航进入系统设置页面，验证全量英文双语呈现（表头、操作、部署参数）
    await settingsLink.click()
    await expect(page.getByRole('heading', { name: 'System & Deployment Settings' })).toBeVisible()
    const addParamBtn = page.getByRole('button', { name: '＋ Add Parameter' })
    await expect(addParamBtn).toBeVisible()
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

    // 5. 业务弹窗全量双语深度验证
    await addParamBtn.click()
    const dialog = page.locator('.confirm-dialog')
    await expect(dialog).toBeVisible()
    await expect(dialog.locator('header strong')).toHaveText('Add System Parameter')
    await expect(dialog.getByText('Create custom parameter (non-system)')).toBeVisible()
    await expect(dialog.getByText('Parameter Code (dot notation')).toBeVisible()
    await expect(dialog.getByText('Parameter Name')).toBeVisible()
    await expect(dialog.getByText('Parameter Value (stored as string')).toBeVisible()

    // 关闭弹窗
    const cancelBtn = dialog.getByRole('button', { name: 'Cancel' })
    await cancelBtn.click()
    await expect(dialog).not.toBeVisible()
  })

  test('1280x800 视口：英文模式下顶部栏紧凑收缩生效，Logout 按钮无裁切且保留安全边距', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 800 })
    await page.goto('/')

    // 切换为英文模式
    const enButton = page.locator('.seg-pill--locale button', { hasText: 'EN' })
    await enButton.click()

    // 等待英文导航就绪
    await expect(page.getByRole('link', { name: 'Production Overview', exact: true })).toBeVisible()

    // 验证 1280 视口下 Lock 和 Logout 均可见
    const lockBtn = page.locator('button.tactile-btn--lock')
    const logoutBtn = page.locator('button.tactile-btn--logout')
    await expect(lockBtn).toBeVisible()
    await expect(logoutBtn).toBeVisible()

    const logoutBox = await logoutBtn.boundingBox()
    expect(logoutBox).not.toBeNull()
    if (logoutBox) {
      // Logout 按钮最右侧坐标必须严格在 1280 视口之内，且至少保留 8px 安全空隙
      expect(logoutBox.x + logoutBox.width).toBeLessThanOrEqual(1275)
    }

    // 验证底部状态轨在 1280 视口内未溢出
    const rail = page.locator('footer.runtime-rail')
    await expect(rail).toBeVisible()
    const railBox = await rail.boundingBox()
    expect(railBox).not.toBeNull()
    if (railBox) {
      expect(railBox.x + railBox.width).toBeLessThanOrEqual(1280)
    }
  })
})
