import { expect, test } from '@playwright/test'

test.describe('报警中心工控屏真实视口与盒模型规范验证 (1024x768 & 1280x800)', () => {
  const viewports = [
    { name: '1024x768 (经典工控一体机)', width: 1024, height: 768 },
    { name: '1280x800 (宽屏防爆触摸屏)', width: 1280, height: 800 },
  ]

  for (const vp of viewports) {
    test(`在 ${vp.name} 视口下无横向滚动条且盒模型高度阶梯规范`, async ({ page }) => {
      await page.setViewportSize({ width: vp.width, height: vp.height })
      await page.goto('/alarms')

      // 等待报警中心页面渲染
      const heading = page.locator('h1', { hasText: '报警中心' })
      await expect(heading).toBeVisible()

      // 1. 验证整个页面视口无横向溢出滚动条（DESIGN.md 铁律）
      const hasHorizontalScroll = await page.evaluate(() => {
        return document.documentElement.scrollWidth > window.innerWidth
      })
      expect(hasHorizontalScroll, '页面严禁出现水平滚动条').toBe(false)

      // 2. 验证 4 大 KPI 态势指标卡完整呈现
      const kpiCards = page.locator('.kpi-card')
      await expect(kpiCards).toHaveCount(4)
      for (let i = 0; i < 4; i++) {
        await expect(kpiCards.nth(i)).toBeVisible()
      }

      // 3. 验证多维过滤表单控件遵守统一高度阶梯（36px）
      const filterControls = page.locator('.filter-toolbar .form-control')
      const count = await filterControls.count()
      expect(count).toBeGreaterThan(0)
      for (let i = 0; i < count; i++) {
        const box = await filterControls.nth(i).boundingBox()
        expect(box).not.toBeNull()
        // 允许 1px 亚像素误差
        expect(box!.height).toBeGreaterThanOrEqual(35)
        expect(box!.height).toBeLessThanOrEqual(38)
      }

      // 4. 验证严格中文文案且不向操作员暴露技术内部 Version（AGENTS.md 规则 9）
      const pageText = await page.innerText('body')
      expect(pageText).not.toMatch(/\bVersion\s*:\s*\d+/i)
      expect(pageText).not.toContain('版本号')
    })
  }
})
