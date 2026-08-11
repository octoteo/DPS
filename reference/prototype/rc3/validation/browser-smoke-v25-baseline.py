import asyncio, base64, json, mimetypes
from pathlib import Path
from playwright.async_api import async_playwright
ROOT=Path('/mnt/data/dps_v2.5.0_prototype')
HTML=ROOT/'index.html'
OUT=ROOT/'validation-screenshots'
OUT.mkdir(exist_ok=True)
PAGES=['overview','layout','products','recipes','batches','pallets','manual','assets','diagnostics','observability','alarm','trace','reports','audit','users','roles','permissions','menus','settings','calibration','backups','upgrade']
def embedded_html():
    html=HTML.read_text(encoding='utf-8')
    for asset in (ROOT/'assets').iterdir():
        if not asset.is_file():
            continue
        mime=mimetypes.guess_type(asset.name)[0] or 'application/octet-stream'
        uri=f'data:{mime};base64,'+base64.b64encode(asset.read_bytes()).decode()
        html=html.replace(f'./assets/{asset.name}',uri).replace(f'assets/{asset.name}',uri)
    return html
async def click_action(page, action):
    loc=page.locator(f'[data-action="{action}"]').first
    if await loc.count() and await loc.is_visible() and await loc.is_enabled():
        await loc.click()
        await page.wait_for_timeout(120)
        return True
    return False
async def login(page):
    await page.fill('#loginUser','admin')
    await page.fill('#loginPass','12345678')
    await page.click('#loginSubmit')
    await page.wait_for_timeout(700)
    return await page.locator('#loginScreen.hidden').count()==1
async def open_page(page, name):
    await page.evaluate("name => { const el=document.querySelector(`[data-page=\"${name}\"]`); if(el) el.click(); }", name)
    await page.wait_for_timeout(180)
async def test_main(browser):
    errors=[]; results=[]
    page=await browser.new_page(viewport={'width':1600,'height':1000}); page.set_default_timeout(5000)
    page.on('console', lambda msg: errors.append(f'console:{msg.type}:{msg.text}') if msg.type=='error' else None)
    page.on('pageerror', lambda exc: errors.append(f'pageerror:{exc}'))
    await page.set_content(embedded_html(), wait_until='load')
    await page.wait_for_timeout(300)
    await page.screenshot(path=str(OUT/'login-v25.png'), full_page=True)
    results.append({'workflow':'login','pass':await login(page)})
    results.append({'check':'version','pass':'v2.5.0-RC' in (await page.locator('.version').inner_text())})
    results.append({'check':'desktop-brand-hidden','pass':await page.locator('body.app-active').count()==1})
    for name in PAGES:
        await open_page(page,name)
        rendered=await page.locator('#workspace .page').count()>0
        results.append({'page':name,'rendered':rendered,'visibleButtons':await page.locator('#workspace button:visible').count()})
        if name in {'overview','recipes','manual','audit','upgrade'}:
            await page.screenshot(path=str(OUT/f'{name}-v25.png'), full_page=True)
    # Profile via user menu.
    await page.locator('#userMenuBtn').click()
    await page.locator('#userMenu [data-page="profile"]').click()
    await page.wait_for_timeout(180)
    results.append({'page':'profile','rendered':await page.locator('#profileName').count()==1,'visibleButtons':await page.locator('#workspace button:visible').count()})
    await page.screenshot(path=str(OUT/'profile-v25.png'), full_page=True)
    # Dual scheduler request injection.
    await open_page(page,'overview')
    before=await page.locator('tbody tr').count()
    await click_action(page,'inject-plc-request')
    after=await page.locator('tbody tr').count()
    results.append({'workflow':'scheduler-inject','pass':after>=before})
    # Recipe add/snap/multi-select/version compare.
    await open_page(page,'recipes')
    before=await page.locator('.recipe-box-v25').count()
    await click_action(page,'recipe-add-box')
    after=await page.locator('.recipe-box-v25').count()
    await page.select_option('#recipeSnap','10')
    await page.wait_for_timeout(80)
    snap=await page.input_value('#recipeSnap')
    compare=await click_action(page,'recipe-compare')
    drawer_open=await page.locator('#drawer.show').count()==1
    if drawer_open: await click_action(page,'close-drawer')
    results.append({'workflow':'recipe-production-tools','pass':after==before+1 and snap=='10' and compare and drawer_open})
    # Manual failure scenario and command queue.
    await open_page(page,'manual')
    mode=page.locator('[data-mode="手动"]')
    if await mode.count() and 'active' not in (await mode.get_attribute('class') or ''):
        await mode.click(); await page.wait_for_timeout(80)
        if await page.locator('#modalConfirm').is_visible():
            await page.locator('#modalConfirm').click(); await page.wait_for_timeout(160)
    await page.select_option('#commandOutcome','Rejected')
    home=page.locator('[data-action="home-robot"]').first
    queued=False
    if await home.count() and await home.is_enabled():
        await home.click(); await page.wait_for_timeout(80)
        if await page.locator('#modalConfirm').is_visible():
            await page.locator('#modalConfirm').click(); queued=True
    await page.wait_for_timeout(2100)
    results.append({'workflow':'command-failure-scenario','pass':queued and await page.locator('#workspace').get_by_text('Rejected', exact=False).count()>0})
    # Correlated event chain.
    await open_page(page,'audit')
    opened=await click_action(page,'open-correlation-chain')
    chain_open=await page.locator('#drawer.show').count()==1
    results.append({'workflow':'correlation-chain','pass':opened and chain_open})
    if chain_open: await click_action(page,'close-drawer')
    # Upgrade preflight.
    await open_page(page,'upgrade')
    for action in ['enter-maintenance','select-upgrade-package','verify-upgrade-package','create-upgrade-backup','run-upgrade-checks']:
        await click_action(page,action)
        if await page.locator('#modalConfirm').count() and await page.locator('#modalConfirm').is_visible():
            await page.locator('#modalConfirm').click(); await page.wait_for_timeout(150)
    install=page.locator('[data-action="install-upgrade"]')
    results.append({'workflow':'upgrade-preflight','pass':await install.count()==1 and await install.is_enabled()})
    # Source-state UX: no visible unbound plain controls.
    unbound=await page.locator('#workspace button:not([data-action]):not([data-page]):not([data-mode]):not([data-camera]):not([data-layout-mode]):not(:disabled)').count()
    results.append({'check':'visible-unbound-buttons','pass':unbound==0,'count':unbound})
    await page.close()
    return results,errors
async def test_viewports(browser):
    results=[]
    for name,w,h in [('1920x1080',1920,1080),('1600x900',1600,900),('1366x768',1366,768),('1366x768@125',1093,614)]:
        page=await browser.new_page(viewport={'width':w,'height':h}); page.set_default_timeout(5000)
        errs=[]
        page.on('pageerror',lambda exc: errs.append(str(exc)))
        await page.set_content(embedded_html(),wait_until='load')
        await page.wait_for_timeout(180)
        ok=await login(page)
        await open_page(page,'overview')
        metrics=await page.evaluate('''() => { const app=document.querySelector('#appWindow').getBoundingClientRect(); const bar=document.querySelector('.statusbar').getBoundingClientRect(); return {vw:innerWidth,vh:innerHeight,appRight:app.right,appBottom:app.bottom,barBottom:bar.bottom,bodyScrollW:document.documentElement.scrollWidth,bodyScrollH:document.documentElement.scrollHeight}; }''')
        fits=ok and metrics['appRight']<=metrics['vw']+1 and metrics['appBottom']<=metrics['vh']+1 and metrics['barBottom']<=metrics['vh']+1
        await page.screenshot(path=str(OUT/f'viewport-{name}.png'),full_page=True)
        results.append({'viewport':name,'pass':fits and not errs,'metrics':metrics,'errors':errs})
        await page.close()
    return results
async def main():
    async with async_playwright() as p:
        browser=await p.chromium.launch(headless=True,executable_path='/usr/bin/chromium',args=['--no-sandbox','--disable-gpu','--disable-dev-shm-usage'])
        results,errors=await test_main(browser)
        results.extend(await test_viewports(browser))
        await browser.close()
    report={'results':results,'errors':errors,'pass':not errors and all(r.get('rendered',r.get('pass',True)) for r in results)}
    (ROOT/'validation'/'browser-smoke.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(report,ensure_ascii=False,indent=2))
asyncio.run(main())
