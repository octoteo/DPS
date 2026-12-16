import { expect, test } from '@playwright/test'

test.describe('手动控制台现场垛状态观察', () => {
  test('托盘在位按垛状态二值显示且人工确认按钮不发生横向溢出', async ({ page }) => {
    await page.goto('/manual')
    await page.waitForLoadState('networkidle')

    const panel = page.locator('.pallet-station-panel')
    await expect(panel).toBeVisible()

    const chips = panel.locator('.sensor-chip')
    await expect(chips.nth(0)).toHaveText('托盘在位')
    await expect(chips.nth(1)).toHaveText('托盘不在位')
    await expect(chips.nth(2)).toHaveText('托盘不在位')

    const confirmButton = panel.locator('.st-action-btn--confirm').first()
    await expect(confirmButton).toBeEnabled()
    await expect(confirmButton).toHaveText('人工确认')
    await expect(confirmButton).toHaveAttribute('title', '模拟按下现场工位确认按钮')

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
