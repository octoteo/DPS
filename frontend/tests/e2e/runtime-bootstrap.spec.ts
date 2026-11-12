import { expect, test } from '@playwright/test'

test('登录后完成 Bootstrap 和 Snapshot 并进入生产总览', async ({ page }) => {
  await page.goto('/')

  await expect(page.getByRole('heading', { name: '生产总览' })).toBeVisible()
  await page.getByRole('button', { name: '注销', exact: true }).click()
  await expect(page).toHaveURL(/\/login$/)

  await page.getByLabel('账号').fill('e2e-operator')
  await page.locator('input.password-input').fill('E2e-Only-Passw0rd!')
  await page.getByRole('button', { name: '安全登录' }).click()

  await expect(page).toHaveURL(/\/overview$/)
  await expect(page.getByRole('heading', { name: '生产总览' })).toBeVisible()
  await page.locator('.runtime-rail__cell--readiness').click()
  await expect(page.getByText('SnapshotVersion', { exact: true })).toBeVisible()
  await expect(page.getByRole('alert').getByText('SIMULATOR_NOT_PRODUCTION', { exact: true })).toBeVisible()
})
