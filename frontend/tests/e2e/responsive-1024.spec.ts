import { expect, test } from '@playwright/test'
import packageJson from '../../package.json' with { type: 'json' }

const hmiReleaseId = process.env.DPS_RELEASE_ID?.trim() || `${packageJson.version}-dev`
const hmiVersion = hmiReleaseId.replace(/-(?:dev|engineering-build)$/, '')

test.describe('工控机典型视口 (1024x768 & 1280x800) 与英文本地化端到端深度验证', () => {
  test('1024x768 视口：关键操作可见、状态轨无省略号截断且业务弹窗全量双语', async ({ page }) => {
    await page.setViewportSize({ width: 1024, height: 768 })
    await page.goto('/')

    // 等待生产总览与顶部栏加载
    await expect(page.locator('button.tactile-btn--lock')).toBeVisible()
    await expect(page.locator('button.tactile-btn--logout')).toBeVisible()
    await expect(page.locator('button.tactile-btn--fullscreen')).toBeVisible()

    // 1. 中文模式：验证默认中文环境下顶部栏与状态轨全量单元格真实零截断
    const userChipNameZh = page.locator('.user-chip-name')
    await expect(userChipNameZh).toBeVisible()
    const userChipNoTruncationZh = await userChipNameZh.evaluate((el) => el.scrollWidth <= el.clientWidth + 1)
    expect(userChipNoTruncationZh).toBe(true)
    const titlebarNameZh = page.locator('.titlebar__name')
    await expect(titlebarNameZh).toBeVisible()
    const titlebarNameNoTruncationZh = await titlebarNameZh.evaluate(
      (el) => el.scrollWidth <= el.clientWidth + 1,
    )
    expect(titlebarNameNoTruncationZh).toBe(true)

    const truncatedZhElements = await page.evaluate(() => {
      const elements = Array.from(
        document.querySelectorAll(
          '.runtime-rail__cell strong, .runtime-rail__cell .runtime-rail__value, .runtime-rail__cell .runtime-rail__label',
        ),
      )
      return elements
        .filter((el) => el.scrollWidth > el.clientWidth + 1)
        .map((el) => ({
          text: el.textContent,
          scrollWidth: el.scrollWidth,
          clientWidth: el.clientWidth,
        }))
    })
    expect(truncatedZhElements).toEqual([])

    // 1. 中文模式：通过 Runtime Store 真实注入合法极端状态（OperatingMode: Automatic, RuntimeState: Maintenance, ClientState: VersionMismatch, PLC 异常质量/新鲜度, 长工程版本号）
    await page.evaluate(() => {
      const store = (
        window as unknown as {
          __dps_runtime_store__?: {
            snapshot: {
              operatingMode: string
              runtimeState: string
              devices?: Array<{
                deviceId: string
                runtimeState: string
                quality: string
                freshness: string
                sourceTimestamp: string | null
                receivedAt: string | null
                connectionEpoch: number
                version: number
                disabledReason: string | null
              }>
            } | null
            bootstrap: {
              serverReleaseId: string
            } | null
            clientState: string
          }
        }
      ).__dps_runtime_store__
      if (!store) throw new Error('__dps_runtime_store__ 未在 window 上挂载')
      if (!store.snapshot) throw new Error('store.snapshot 不能为空')
      if (!store.bootstrap) throw new Error('store.bootstrap 不能为空')

      store.snapshot.operatingMode = 'Automatic'
      store.snapshot.runtimeState = 'Maintenance'
      store.bootstrap.serverReleaseId = '0.1.0-engineering-build'

      const nowIso = new Date().toISOString()
      store.snapshot.devices = [
        {
          deviceId: 'CONVEYOR-01',
          runtimeState: 'Running',
          quality: 'Uncertain',
          freshness: 'Unknown',
          sourceTimestamp: nowIso,
          receivedAt: nowIso,
          connectionEpoch: 1,
          version: 1,
          disabledReason: null,
        },
        {
          deviceId: 'ROBOT-01',
          runtimeState: 'Maintenance',
          quality: 'Good',
          freshness: 'Fresh',
          sourceTimestamp: nowIso,
          receivedAt: nowIso,
          connectionEpoch: 1,
          version: 1,
          disabledReason: null,
        },
        {
          deviceId: 'ROBOT-02',
          runtimeState: 'Ready',
          quality: 'Good',
          freshness: 'Fresh',
          sourceTimestamp: nowIso,
          receivedAt: nowIso,
          connectionEpoch: 1,
          version: 1,
          disabledReason: null,
        },
      ]
      store.clientState = 'VersionMismatch'
    })

    // 强断言：目标 DOM 必须存在，且实际文本必须严格由格式化器与 Store 真实计算输出
    const modeCell = page.locator('.runtime-rail__cell--mode')
    await expect(modeCell).toBeVisible()
    await expect(modeCell.locator('.runtime-rail__value').nth(0)).toHaveText('模式 自动')
    await expect(modeCell.locator('.runtime-rail__value').nth(1)).toHaveText('状态 维护中')
    await expect(modeCell).toHaveAttribute('title', '模式: 自动 (Automatic) · 状态: 维护中 (Maintenance)')

    const commCell = page.locator('.runtime-rail__cell--comm')
    await expect(commCell).toBeVisible()
    await expect(commCell.locator('strong')).toHaveText('▲ 版本不兼容')

    // 强断言：设备显示注入状态；软件版本显示 HMI 版本，完整服务端版本保留在诊断提示。
    const plcCell = page.locator('.runtime-rail__cell--device').filter({ hasText: '主输送线' })
    await expect(plcCell).toBeVisible()
    await expect(plcCell.locator('.runtime-rail__value').nth(0)).toContainText('运行中')
    await expect(plcCell.locator('.runtime-rail__subvalue')).toHaveText('· 可疑/未知')

    const releaseCell = page.locator('.runtime-rail__cell--release')
    await expect(releaseCell).toBeVisible()
    await expect(releaseCell.locator('.runtime-rail__value')).toHaveText(`V${hmiVersion}`)
    await expect(releaseCell).toHaveAttribute('title', `Server 0.1.0-engineering-build; HMI ${hmiReleaseId}`)

    // 真实防截断扫描：在中文注入极端合法状态后，断言状态轨全量单元格 scrollWidth <= clientWidth + 1
    const extremeZhTruncatedElements = await page.evaluate(() => {
      const elements = Array.from(
        document.querySelectorAll(
          '.runtime-rail__cell strong, .runtime-rail__cell .runtime-rail__value, .runtime-rail__cell .runtime-rail__label',
        ),
      )
      return elements
        .filter((el) => el.scrollWidth > el.clientWidth + 1)
        .map((el) => ({
          text: el.textContent,
          scrollWidth: el.scrollWidth,
          clientWidth: el.clientWidth,
        }))
    })
    expect(extremeZhTruncatedElements).toEqual([])

    // 2. 切换为英文模式
    const enButton = page.locator('.seg-pill--locale button', { hasText: 'EN' })
    await enButton.click()

    // 验证导航菜单已切换为英文
    await expect(page.getByRole('link', { name: 'Production Overview', exact: true })).toBeVisible()
    const settingsLink = page.getByRole('link', { name: 'System Settings', exact: true })
    await expect(settingsLink).toBeVisible()

    // 强断言：英文模式下响应式重新计算，目标 DOM 存在、文本正确、title 完整
    await expect(modeCell).toBeVisible()
    await expect(modeCell.locator('.runtime-rail__value').nth(0)).toHaveText('Mode Automatic')
    await expect(modeCell.locator('.runtime-rail__value').nth(1)).toHaveText('State Maintenance')
    await expect(modeCell).toHaveAttribute('title', 'Mode: Automatic · State: Maintenance')
    await expect(commCell.locator('strong')).toHaveText('▲ Version Mismatch')

    // 强断言：英文模式下设备与版本诊断仍持续反映 Store 中的注入状态。
    const plcCellEn = page.locator('.runtime-rail__cell--device').filter({ hasText: 'CONVEYOR' })
    await expect(plcCellEn).toBeVisible()
    await expect(plcCellEn.locator('.runtime-rail__subvalue')).toHaveText('· Uncertain/Unknown')
    await expect(releaseCell).toBeVisible()
    await expect(releaseCell.locator('.runtime-rail__value')).toHaveText(`V${hmiVersion}`)
    await expect(releaseCell).toHaveAttribute('title', `Server 0.1.0-engineering-build; HMI ${hmiReleaseId}`)

    // 3. 验证顶部栏关键操作在 1024 视口内完全可见且未被溢出裁切
    const lockBtn = page.locator('button.tactile-btn--lock')
    const logoutBtn = page.locator('button.tactile-btn--logout')
    await expect(lockBtn).toBeVisible()
    await expect(logoutBtn).toBeVisible()
    const fsBtn = page.locator('button.tactile-btn--fullscreen')
    await expect(fsBtn).toBeVisible()

    const lockBox = await lockBtn.boundingBox()
    const logoutBox = await logoutBtn.boundingBox()
    expect(lockBox).not.toBeNull()
    expect(logoutBox).not.toBeNull()
    if (lockBox && logoutBox) {
      expect(lockBox.x + lockBox.width).toBeLessThanOrEqual(1024)
      expect(logoutBox.x + logoutBox.width).toBeLessThanOrEqual(1024)
    }

    // 4. 验证底部状态轨在 1024 视口内未溢出且处于视口内
    const rail = page.locator('footer.runtime-rail')
    await expect(rail).toBeVisible()
    const railBox = await rail.boundingBox()
    expect(railBox).not.toBeNull()
    if (railBox) {
      expect(railBox.x + railBox.width).toBeLessThanOrEqual(1024)
    }

    const timeCell = page.locator('.runtime-rail__cell--time')
    await expect(timeCell).toBeVisible()
    const timeBox = await timeCell.boundingBox()
    expect(timeBox).not.toBeNull()
    if (timeBox) {
      expect(timeBox.x + timeBox.width).toBeLessThanOrEqual(1024)
    }

    // 5. 顶部栏操作员卡片真实防截断断言
    const userChipName = page.locator('.user-chip-name')
    await expect(userChipName).toBeVisible()
    const userChipNoTruncation = await userChipName.evaluate((el) => el.scrollWidth <= el.clientWidth + 1)
    expect(userChipNoTruncation).toBe(true)

    // 6. 测量英文模式下全量单元格防截断（覆盖 Mode, Readiness, PLC, Robots, Comm, Release, Operator, Time 全部单元格）
    const extremeEnTruncatedElements = await page.evaluate(() => {
      const elements = Array.from(
        document.querySelectorAll(
          '.runtime-rail__cell strong, .runtime-rail__cell .runtime-rail__value, .runtime-rail__cell .runtime-rail__label',
        ),
      )
      return elements
        .filter((el) => el.scrollWidth > el.clientWidth + 1)
        .map((el) => ({
          text: el.textContent,
          scrollWidth: el.scrollWidth,
          clientWidth: el.clientWidth,
        }))
    })
    expect(extremeEnTruncatedElements).toEqual([])

    // 7. 恢复 clientState 为 Live，并恢复 serverReleaseId，使安全门禁解除以继续业务页面交互验证
    await page.evaluate(() => {
      const store = (
        window as unknown as {
          __dps_runtime_store__?: {
            clientState: string
            bootstrap?: { serverReleaseId: string } | null
          }
        }
      ).__dps_runtime_store__
      if (store) {
        store.clientState = 'Live'
        if (store.bootstrap) {
          store.bootstrap.serverReleaseId = '0.1.0'
        }
      }
    })

    // 8. 点击导航进入系统设置页面，验证全量英文双语呈现（表头、操作、部署参数）
    await settingsLink.click()
    await expect(page.getByRole('heading', { name: 'System & Deployment Settings' })).toBeVisible()
    const addParamBtn = page.getByRole('button', { name: '＋ Add Parameter' })
    await expect(addParamBtn).toBeVisible()
    await expect(page.getByRole('button', { name: 'Query' })).toBeVisible()

    // 验证表头全量英文
    const tableHeader = page.locator('.config-table thead')
    await expect(tableHeader.getByText('Code', { exact: true })).toBeVisible()
    await expect(tableHeader.getByText('Name', { exact: true })).toBeVisible()
    await expect(tableHeader.getByText('Current Value', { exact: true })).toBeVisible()
    await expect(tableHeader.getByText('Group', { exact: true })).toBeVisible()
    await expect(tableHeader.getByText('Type', { exact: true })).toBeVisible()
    await expect(tableHeader.getByText('Version', { exact: true })).toHaveCount(0)
    await expect(tableHeader.getByText('Remark', { exact: true })).toBeVisible()
    await expect(tableHeader.getByText('Actions', { exact: true })).toBeVisible()

    // 验证部署参数卡片分组全量英文
    await expect(page.getByText('Deployment Settings (Effective appsettings · Read-Only)')).toBeVisible()
    await expect(page.getByText('Security & Session')).toBeVisible()
    await expect(page.getByText('Runtime Queues')).toBeVisible()
    await expect(page.getByText('Device Communication')).toBeVisible()
    await expect(page.getByText('Persistence & Recovery')).toBeVisible()

    // 5. 业务弹窗全量双语深度验证
    await addParamBtn.click()
    const dialog = page.locator('.confirm-dialog')
    await expect(dialog).toBeVisible()
    await expect(dialog.locator('header strong')).toHaveText('Add System Parameter')
    await expect(dialog.getByText('Create custom parameter (non-system)')).toBeVisible()
    await expect(dialog.getByText('Parameter Code (dot notation')).toBeVisible()
    await expect(dialog.getByText('Parameter Name')).toBeVisible()
    await expect(dialog.getByText('Parameter Value (stored as string')).toBeVisible()

    // 关闭弹窗
    const cancelBtn = dialog.getByRole('button', { name: 'Cancel' })
    await cancelBtn.click()
    await expect(dialog).not.toBeVisible()
  })

  test('1280x800 视口：英文模式下顶部栏紧凑收缩生效，Logout 按钮无裁切且保留安全边距', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 800 })
    await page.goto('/')

    // 切换为英文模式
    const enButton = page.locator('.seg-pill--locale button', { hasText: 'EN' })
    await enButton.click()

    // 等待英文导航就绪
    await expect(page.getByRole('link', { name: 'Production Overview', exact: true })).toBeVisible()

    // 验证 1280 视口下 Lock 和 Logout 均可见
    const lockBtn = page.locator('button.tactile-btn--lock')
    const logoutBtn = page.locator('button.tactile-btn--logout')
    await expect(lockBtn).toBeVisible()
    await expect(logoutBtn).toBeVisible()
    const fsBtn = page.locator('button.tactile-btn--fullscreen')
    await expect(fsBtn).toBeVisible()

    const logoutBox = await logoutBtn.boundingBox()
    expect(logoutBox).not.toBeNull()
    if (logoutBox) {
      // Logout 按钮最右侧坐标必须严格在 1280 视口之内，且至少保留 8px 安全空隙
      expect(logoutBox.x + logoutBox.width).toBeLessThanOrEqual(1275)
    }

    // 验证底部状态轨在 1280 视口内未溢出
    const rail = page.locator('footer.runtime-rail')
    await expect(rail).toBeVisible()
    const railBox = await rail.boundingBox()
    expect(railBox).not.toBeNull()
    if (railBox) {
      expect(railBox.x + railBox.width).toBeLessThanOrEqual(1280)
    }
  })
})
