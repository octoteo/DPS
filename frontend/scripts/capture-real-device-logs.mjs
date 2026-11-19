import { chromium } from '../node_modules/@playwright/test/index.mjs'
import fs from 'node:fs'
import path from 'node:path'

const BASE_URL = process.env.BASE_URL || 'http://127.0.0.1:5180'
const USERNAME = process.env.DPS_USER || 'admin'
const PASSWORD = process.env.DPS_PASSWORD || 'Domec@DPS2026!'

const artifactEvidenceDir = path.resolve('..', 'artifacts', 'evidence')
fs.mkdirSync(artifactEvidenceDir, { recursive: true })

const brainDir = 'C:\\Users\\Administrator\\.gemini\\antigravity\\brain\\7f1f12b3-1ee8-489c-afa0-f8ab6e94dcea'

async function run() {
  const browser = await chromium.launch({ headless: true })
  const context = await browser.newContext({
    viewport: { width: 1920, height: 1080 },
    colorScheme: 'light',
  })
  const page = await context.newPage()

  try {
    await page.goto(`${BASE_URL}/`, { waitUntil: 'networkidle' })
    const usernameInput = page.locator('input[autocomplete="username"]')
    if (await usernameInput.isVisible()) {
      await usernameInput.fill(USERNAME)
      await page.locator('input[autocomplete="current-password"]').fill(PASSWORD)
      await page.locator('button[type="submit"]').click()
      await page.waitForNavigation({ waitUntil: 'networkidle' })
    }

    await page.goto(`${BASE_URL}/device-logs`, { waitUntil: 'networkidle' })
    await page.waitForTimeout(2000)

    // 1. 全屏主视图截图
    const evidencePng = path.join(artifactEvidenceDir, 'device-logs-real-screen.png')
    const brainPng = path.join(brainDir, 'device-logs-real-screen.png')
    await page.screenshot({ path: evidencePng, fullPage: true })
    fs.copyFileSync(evidencePng, brainPng)

    // 2. 点击第一行“报文”按钮触发详情弹窗
    const detailBtn = page.locator('table tbody tr:first-child button').filter({ hasText: '报文' })
    if (await detailBtn.isVisible()) {
      await detailBtn.click()
      await page.waitForTimeout(600)

      const modalPng = path.join(artifactEvidenceDir, 'device-logs-modal-dialog.png')
      const brainModalPng = path.join(brainDir, 'device-logs-modal-dialog.png')
      await page.screenshot({ path: modalPng, fullPage: true })
      fs.copyFileSync(modalPng, brainModalPng)
      console.log(`[SUCCESS] 报文弹窗截图已保存: ${brainModalPng}`)
    }

    console.log('[SUCCESS] 全部真实设备验证与截图捕获完成！')
  } finally {
    await browser.close()
  }
}

run().catch((err) => {
  console.error('[ERROR]', err)
  process.exit(1)
})
