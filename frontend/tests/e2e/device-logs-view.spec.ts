import { expect, test } from '@playwright/test'

test.describe('设备交互日志页面与真实视口布局验证', () => {
  const viewports = [
    { name: '1024x768 (经典工控一体机)', width: 1024, height: 768 },
    { name: '1280x800 (宽屏防爆触摸屏)', width: 1280, height: 800 },
    { name: '1366x768 (工控笔记本典型分辨率)', width: 1366, height: 768 },
  ]

  for (const vp of viewports) {
    test(`${vp.name}：追踪号/条码拆分展示、无横向页面溢出且弹窗布局正常`, async ({ page }) => {
      await page.setViewportSize({ width: vp.width, height: vp.height })
      await page.goto('/device-logs')

      await expect(page.locator('h1', { hasText: '设备交互日志' })).toBeVisible()

      // 1. 验证页面无非预期横向溢出
      const hasHorizontalScroll = await page.evaluate(
        () => document.documentElement.scrollWidth > window.innerWidth,
      )
      expect(hasHorizontalScroll, '设备日志页面严禁出现横向滚动条').toBe(false)

      // 2. 验证独立筛选框（追踪号、纸箱条码）与工位下拉包含 3028/3032
      await expect(page.locator('#device-log-trace')).toBeVisible()
      await expect(page.locator('#device-log-barcode')).toBeVisible()
      const stationSelect = page.locator('select.filter-select').nth(1)
      await expect(stationSelect.locator('option[value="3028"]')).toHaveCount(1)
      await expect(stationSelect.locator('option[value="3032"]')).toHaveCount(1)

      // 3. 验证表头存在独立的追踪号列与纸箱条码列
      const headers = page.locator('.dps-table thead th')
      await expect(headers.filter({ hasText: /^追踪号$/ })).toHaveCount(1)
      await expect(headers.filter({ hasText: /^纸箱条码$/ })).toHaveCount(1)

      // 4. 验证按追踪号与纸箱条码独立筛选
      await page.locator('#device-log-trace').fill('TRC-3011-20261208-0001')
      await page.getByRole('button', { name: '查询' }).click()
      await expect(page.locator('.dps-table tbody tr')).toHaveCount(4)

      // 5. 验证首条到位请求记录的报文详情展示 PLC 原始读取数据且弹窗不横向溢出
      await page.locator('.dps-table tbody tr').first().getByRole('button', { name: '报文' }).click()
      const codeModal = page.locator('.modal-code')
      await expect(codeModal).toBeVisible()
      await expect(codeModal.locator('.code-title')).toHaveText('PLC 原始读取数据')
      await expect(codeModal.locator('.code-content')).toContainText('Station3011.ScanRequest')

      const modalBody = codeModal.locator('.modal-window__body')
      const modalOverflow = await modalBody.evaluate((el) => el.scrollWidth > el.clientWidth + 1)
      expect(modalOverflow, '报文详情弹窗严禁出现横向溢出').toBe(false)
      await codeModal.getByRole('button', { name: '关闭' }).click()

      // 6. 验证按条码检索并打开单箱握手时序流弹窗
      await page.getByRole('button', { name: '重置' }).click()
      await page.locator('#device-log-barcode').fill('690123456789')
      await page.getByRole('button', { name: '查询' }).click()
      await expect(page.locator('.dps-table tbody tr').first()).toBeVisible()
      await page.locator('.dps-table tbody tr').first().getByRole('button', { name: '时序流' }).click()
      const flowModal = page.locator('.modal-flow')
      await expect(flowModal).toBeVisible()
      await expect(flowModal.locator('.timeline-step').first()).toBeVisible()
      await flowModal.getByRole('button', { name: '关闭' }).click()
    })
  }
})
