import { expect, test } from '@playwright/test'

test.describe('物料清单 BOM 页面工控屏真实视口与盒模型规范验证 (1024x768 & 1280x800)', () => {
  const viewports = [
    { name: '1024x768 (经典工控一体机)', width: 1024, height: 768 },
    { name: '1280x800 (宽屏防爆触摸屏)', width: 1280, height: 800 },
  ]

  for (const vp of viewports) {
    test(`在 ${vp.name} 视口下无横向溢出且表单与表格正常渲染`, async ({ page }) => {
      await page.setViewportSize({ width: vp.width, height: vp.height })
      await page.goto('/boms')

      const heading = page.locator('h1', { hasText: '物料清单' })
      await expect(heading).toBeVisible()
      await expect(page.getByText('BOM-PKG-540').first()).toBeVisible()
      await expect(page.getByText('FG-101').first()).toBeVisible()

      // 1. 验证视口级禁止产生横向溢出滚动条
      const hasHorizontalScroll = await page.evaluate(() => {
        return document.documentElement.scrollWidth > window.innerWidth
      })
      expect(hasHorizontalScroll, 'BOM 页面不得产生水平滚动条').toBe(false)

      // 2. 验证 3 个 KPI 指标卡完整渲染
      const kpiCards = page.locator('.bom-kpi-grid .kpi-card')
      await expect(kpiCards).toHaveCount(3)
      for (let i = 0; i < 3; i++) {
        await expect(kpiCards.nth(i)).toBeVisible()
      }

      // 3. 验证左侧筛选栏表单元素遵守 36px 高度阶梯（搜索框与状态筛选）
      const controls = page.locator('.bom-list-pane .form-input, .bom-list-pane .form-select')
      const count = await controls.count()
      expect(count).toBeGreaterThanOrEqual(2)
      for (let i = 0; i < count; i++) {
        const box = await controls.nth(i).boundingBox()
        expect(box).not.toBeNull()
        expect(box!.height).toBeGreaterThanOrEqual(35)
        expect(box!.height).toBeLessThanOrEqual(38)
      }

      // 4. 验证不暴露内部技术版本号
      const bodyText = await page.innerText('body')
      expect(bodyText).not.toMatch(/\bVersion\s*:\s*\d+/i)
      expect(bodyText).not.toContain('版本号')
    })
  }
})
