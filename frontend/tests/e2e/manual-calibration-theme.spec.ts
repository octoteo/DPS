import { expect, test, type Page } from '@playwright/test'

async function enterWorkstation(page: Page) {
  await page.goto('/')
  // 等待系统 Bootstrap 启动完成并就绪
  await expect(page.locator('button.tactile-btn--lock')).toBeVisible({ timeout: 15000 })
}

test.describe('手动控制台与标定管理：双主题 (Light/Dark) 与工控视口盒模型验证', () => {
  for (const viewport of [
    { width: 1024, height: 768, label: '1024x768 (低分触控屏)' },
    { width: 1280, height: 800, label: '1280x800 (标准工控宽屏)' },
  ]) {
    test(`${viewport.label} 下 /manual 手动控制台双主题渲染与盒模型`, async ({ page }) => {
      await page.setViewportSize({ width: viewport.width, height: viewport.height })
      await enterWorkstation(page)
      await page.goto('/manual')

      // 等待手动控制台渲染完成
      await expect(page.locator('.manual-page')).toBeVisible()

      // 1. 验证浅色主题 (Light Mode)
      await page.evaluate(() => {
        document.documentElement.dataset.theme = 'light'
      })

      // 验证无任何非预期的横向滚动条
      const hasHorizontalScrollLight = await page.evaluate(() => {
        return (
          document.documentElement.scrollWidth > window.innerWidth ||
          document.body.scrollWidth > window.innerWidth
        )
      })
      expect(hasHorizontalScrollLight).toBe(false)

      // 验证 LCD 实时坐标显示框在浅色模式下的背景不是纯黑 (#151b26)
      const lcdFrameBgLight = await page
        .locator('.lcd-display-frame')
        .first()
        .evaluate((el) => {
          return window.getComputedStyle(el).backgroundColor
        })
      expect(lcdFrameBgLight).not.toBe('rgb(21, 27, 38)')

      // 验证真空压力表在浅色模式下的背景不是纯黑 (#111720)
      const gaugeBoxBgLight = await page
        .locator('.gauge-box')
        .first()
        .evaluate((el) => {
          return window.getComputedStyle(el).backgroundColor
        })
      expect(gaugeBoxBgLight).not.toBe('rgb(17, 23, 32)')

      // 验证点动大按钮高度满足触控阶梯 (46px ± 1px)
      const jogBtnHeight = await page
        .locator('.jog-btn')
        .first()
        .evaluate((el) => {
          return el.getBoundingClientRect().height
        })
      expect(jogBtnHeight).toBeGreaterThanOrEqual(44)
      expect(jogBtnHeight).toBeLessThanOrEqual(48)

      // 验证 MDI 输入框高度满足 36px 标尺
      const mdiInputHeight = await page
        .locator('.mdi-form-grid input')
        .first()
        .evaluate((el) => {
          return el.getBoundingClientRect().height
        })
      expect(mdiInputHeight).toBeGreaterThanOrEqual(34)
      expect(mdiInputHeight).toBeLessThanOrEqual(38)

      // 2. 验证深色主题 (Dark Mode)
      await page.evaluate(() => {
        document.documentElement.dataset.theme = 'dark'
      })

      const hasHorizontalScrollDark = await page.evaluate(() => {
        return (
          document.documentElement.scrollWidth > window.innerWidth ||
          document.body.scrollWidth > window.innerWidth
        )
      })
      expect(hasHorizontalScrollDark).toBe(false)

      // 验证输入框聚焦时在深色模式下背景绝不是纯白 #ffffff
      const input = page.locator('.mdi-form-grid input').first()
      await input.focus()
      const focusBgDark = await input.evaluate((el) => {
        return window.getComputedStyle(el).backgroundColor
      })
      expect(focusBgDark).not.toBe('rgb(255, 255, 255)')
    })

    test(`${viewport.label} 下 /system/calibration 标定管理双主题渲染与盒模型`, async ({ page }) => {
      await page.setViewportSize({ width: viewport.width, height: viewport.height })
      await enterWorkstation(page)
      await page.goto('/system/calibration')

      await expect(page.locator('.calibration-page')).toBeVisible()

      // 1. 验证浅色主题
      await page.evaluate(() => {
        document.documentElement.dataset.theme = 'light'
      })

      const hasHorizontalScrollLight = await page.evaluate(() => {
        return (
          document.documentElement.scrollWidth > window.innerWidth ||
          document.body.scrollWidth > window.innerWidth
        )
      })
      expect(hasHorizontalScrollLight).toBe(false)

      // 遥测坐标胶囊在浅色模式下不得为纯黑 #151b26
      const coordPillBg = await page
        .locator('.coord-pill')
        .first()
        .evaluate((el) => {
          return window.getComputedStyle(el).backgroundColor
        })
      expect(coordPillBg).not.toBe('rgb(21, 27, 38)')

      // 2. 验证深色主题
      await page.evaluate(() => {
        document.documentElement.dataset.theme = 'dark'
      })

      const hasHorizontalScrollDark = await page.evaluate(() => {
        return (
          document.documentElement.scrollWidth > window.innerWidth ||
          document.body.scrollWidth > window.innerWidth
        )
      })
      expect(hasHorizontalScrollDark).toBe(false)
    })
  }
})
