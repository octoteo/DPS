import { expect, test } from '@playwright/test'

test.describe('手动控制台现场垛状态观察', () => {
  test('三态来自现场观察且维护按钮不发生横向溢出', async ({ page }) => {
    await page.goto('/manual')
    await page.waitForLoadState('networkidle')

    const panel = page.locator('.pallet-station-panel')
    await expect(panel).toBeVisible()

    const chips = panel.locator('.sensor-chip')
    await expect(chips.nth(0)).toHaveText('托盘在位')
    await expect(chips.nth(1)).toHaveText('托盘缺位')
    await expect(chips.nth(2)).toHaveText('状态未知')

    const confirmButton = panel.locator('.st-action-btn--confirm').first()
    await expect(confirmButton).toBeDisabled()
    await expect(confirmButton).toHaveText('确认旧托盘已移走')

    const layout = await page.evaluate(() => {
      const root = document.documentElement
      const buttons = [...document.querySelectorAll<HTMLElement>('.st-action-btn--confirm')]
      return {
        horizontalOverflow: root.scrollWidth > window.innerWidth,
        clippedButtons: buttons.filter((button) => button.scrollWidth > button.clientWidth).length,
      }
    })
    expect(layout.horizontalOverflow).toBe(false)
    expect(layout.clippedButtons).toBe(0)

    await panel.screenshot({
      path: `../artifacts/evidence/manual-pallet-observation-${test.info().project.name}.png`,
    })
  })
})
