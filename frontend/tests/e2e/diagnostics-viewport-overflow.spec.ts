import { test, expect } from '@playwright/test'

test.describe('设备工程诊断视口防溢出与关键操作保护端到端验证', () => {
  const viewports = [
    { width: 1366, height: 768, label: '1366x768 工控笔记本典型分辨率' },
    { width: 1280, height: 800, label: '1280x800 工控触控屏典型分辨率' },
    { width: 1024, height: 768, label: '1024x768 工控机紧凑视口' },
  ]

  for (const vp of viewports) {
    test(`${vp.label} (${String(vp.width)}x${String(vp.height)})：顶栏控制区、右侧操作列与底栏无截断零溢出`, async ({
      page,
    }) => {
      await page.setViewportSize({ width: vp.width, height: vp.height })
      await page.goto('/diagnostics?deviceId=ROBOT-01')

      // 等待诊断页面及工作站骨架加载
      const appWindow = page.locator('.app-window')
      await expect(appWindow).toBeVisible()

      // 1. 验证 app-window 严格无水平溢出
      const appWindowMetrics = await appWindow.evaluate((el) => ({
        scrollWidth: el.scrollWidth,
        clientWidth: el.clientWidth,
      }))
      expect(appWindowMetrics.scrollWidth).toBeLessThanOrEqual(vp.width + 1)

      // 2. 验证顶栏安全退出与锁屏核心出口绝对处于视口内
      const lockBtn = page.locator('button.tactile-btn--lock')
      const logoutBtn = page.locator('button.tactile-btn--logout')
      await expect(lockBtn).toBeVisible()
      await expect(logoutBtn).toBeVisible()

      const lockBox = await lockBtn.boundingBox()
      const logoutBox = await logoutBtn.boundingBox()
      expect(lockBox).not.toBeNull()
      expect(logoutBox).not.toBeNull()

      if (lockBox && logoutBox) {
        expect(lockBox.x + lockBox.width).toBeLessThanOrEqual(vp.width)
        expect(logoutBox.x + logoutBox.width).toBeLessThanOrEqual(vp.width)
      }

      // 3. 验证诊断页右上方操作按钮（返回设备管理、通信观测）在视口内
      const pageActions = page.locator('.page-actions')
      if (await pageActions.isVisible()) {
        const actionsBox = await pageActions.boundingBox()
        if (actionsBox) {
          expect(actionsBox.x + actionsBox.width).toBeLessThanOrEqual(vp.width)
        }
      }

      // 4. 验证底部状态轨在视口内
      const rail = page.locator('footer.runtime-rail')
      await expect(rail).toBeVisible()
      const railBox = await rail.boundingBox()
      if (railBox) {
        expect(railBox.x + railBox.width).toBeLessThanOrEqual(vp.width)
      }
    })
  }
})
