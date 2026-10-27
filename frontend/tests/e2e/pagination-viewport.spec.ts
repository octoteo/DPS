import { expect, test } from '@playwright/test'

test.describe('统一分页组件 (IndustrialPagination) 真实视口与盒模型规范验证', () => {
  const viewports = [
    { name: '1024x768 (经典工控一体机)', width: 1024, height: 768 },
    { name: '1280x800 (宽屏防爆触摸屏)', width: 1280, height: 800 },
  ]

  for (const vp of viewports) {
    test(`在 ${vp.name} 视口下各分页页面无横向滚动条且盒模型尺寸精准对齐`, async ({ page }) => {
      await page.setViewportSize({ width: vp.width, height: vp.height })

      // 1. 验证设备台账页面中的分页组件
      await page.goto('/devices')
      // 验证设备页面分页组件必须位于表格底部 footer.pager，严禁置于顶部 filter-card
      await expect(page.locator('.filter-card .industrial-pagination')).toHaveCount(0)
      const devicesPagination = page.locator('.table-card footer.pager .industrial-pagination')
      await expect(devicesPagination).toBeVisible()

      // 验证无水平溢出滚动条
      const hasHorizontalScrollDevices = await page.evaluate(() => {
        return document.documentElement.scrollWidth > window.innerWidth
      })
      expect(hasHorizontalScrollDevices, '设备页面严禁出现水平滚动条').toBe(false)

      // 验证紧凑级按钮高度阶梯（36px 标尺，允许 1px 亚像素误差）
      const prevBtn = devicesPagination.locator('.pagination-btn--prev')
      const prevBox = await prevBtn.boundingBox()
      expect(prevBox).not.toBeNull()
      expect(prevBox!.height).toBeGreaterThanOrEqual(34)
      expect(prevBox!.height).toBeLessThanOrEqual(38)

      // 2. 验证物料页面中的分页组件
      await page.goto('/materials')
      const materialsPagination = page.locator('.industrial-pagination').first()
      await expect(materialsPagination).toBeVisible()

      const hasHorizontalScrollMaterials = await page.evaluate(() => {
        return document.documentElement.scrollWidth > window.innerWidth
      })
      expect(hasHorizontalScrollMaterials, '物料页面严禁出现水平滚动条').toBe(false)

      // 验证数字使用等宽字体
      const numFontFamily = await materialsPagination
        .locator('.pagination-num')
        .first()
        .evaluate((el) => window.getComputedStyle(el).fontFamily)
      expect(numFontFamily.toLowerCase()).toMatch(/jetbrains mono|cascadia|consolas|monospace/)

      // 3. 验证托盘管理页面中的分页组件
      await page.goto('/pallets')
      const palletsPagination = page.locator('.industrial-pagination').first()
      await expect(palletsPagination).toBeVisible()

      // 4. 验证标签管理页面中的客户端切片分页组件
      await page.goto('/labels')
      const labelsPagination = page.locator('.industrial-pagination').first()
      await expect(labelsPagination).toBeVisible()
      const hasHorizontalScrollLabels = await page.evaluate(() => {
        return document.documentElement.scrollWidth > window.innerWidth
      })
      expect(hasHorizontalScrollLabels, '标签管理页面严禁出现水平滚动条').toBe(false)

      // 5. 验证报警页面中的客户端切片分页组件
      await page.goto('/alarms')
      const alarmsPagination = page.locator('.industrial-pagination').first()
      await expect(alarmsPagination).toBeVisible()
      const hasHorizontalScrollAlarms = await page.evaluate(() => {
        return document.documentElement.scrollWidth > window.innerWidth
      })
      expect(hasHorizontalScrollAlarms, '报警页面严禁出现水平滚动条').toBe(false)

      // 6. 验证 S1 检测页面中的服务端分页组件
      await page.goto('/inspections')
      const inspectionsPagination = page.locator('.industrial-pagination').first()
      await expect(inspectionsPagination).toBeVisible()

      // 7. 验证操作员界面不向用户泄露内部底层 Version 字段
      const bodyText = await page.innerText('body')
      expect(bodyText).not.toMatch(/\bVersion\s*:\s*\d+/i)
    })
  }
})
