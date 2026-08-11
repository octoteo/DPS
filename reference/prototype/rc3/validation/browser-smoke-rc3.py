from playwright.sync_api import sync_playwright
from pathlib import Path
import json, sys, base64, mimetypes
ROOT=Path('/mnt/data/dps_v2.7.0_rc3_prototype')
def embedded_html():
    html=(ROOT/'index.html').read_text(encoding='utf-8')
    for asset in (ROOT/'assets').iterdir():
        if not asset.is_file(): continue
        mime=mimetypes.guess_type(asset.name)[0] or 'application/octet-stream'
        uri='data:'+mime+';base64,'+base64.b64encode(asset.read_bytes()).decode()
        html=html.replace('./assets/'+asset.name, uri).replace('assets/'+asset.name, uri)
    return html
out = Path('/mnt/data/dps_v2.7.0_rc3_prototype/validation-screenshots/rc3')
out.mkdir(parents=True, exist_ok=True)
results=[]
with sync_playwright() as p:
    browser=p.chromium.launch(headless=True, executable_path='/usr/bin/chromium', args=['--no-sandbox','--disable-dev-shm-usage','--use-gl=swiftshader','--enable-unsafe-swiftshader','--ignore-gpu-blocklist'])
    for name,w,h in [('1920',1920,1080),('1366',1366,768)]:
        page=browser.new_page(viewport={'width':w,'height':h})
        errors=[]; console=[]
        page.on('pageerror', lambda e, errs=errors: errs.append(str(e)))
        page.on('console', lambda m, logs=console: logs.append(f'{m.type}: {m.text}') if m.type in ('error','warning') else None)
        page.set_content(embedded_html(), wait_until='load')
        page.fill('#loginUser','admin'); page.fill('#loginPass','12345678'); page.click('#loginSubmit'); page.wait_for_timeout(700)
        page.evaluate("() => { const el=document.querySelector('[data-page=\"layout\"]'); if(el) el.click(); }")
        page.wait_for_timeout(600)
        b=page.locator('[data-layout-mode="2d"]')
        if b.count(): b.first.click(); page.wait_for_timeout(250)
        page.screenshot(path=str(out/f'layout_2d_{name}.png'), full_page=True)
        if name=='1920':
            cad=page.locator('[data-action="v27-cad-overlay"]')
            if cad.count():
                cad.click(); page.wait_for_timeout(250); page.screenshot(path=str(out/f'layout_cad_overlay_{name}.png'), full_page=True); cad.click(); page.wait_for_timeout(150)
            for focus in ['s1','s2','core']:
                x=page.locator(f'[data-action="rc2-layout-focus"][data-focus="{focus}"]')
                if x.count(): x.click(); page.wait_for_timeout(200); page.screenshot(path=str(out/f'layout_focus_{focus}_{name}.png'), full_page=True)
            x=page.locator('[data-action="rc2-layout-focus"][data-focus="all"]')
            if x.count(): x.click(); page.wait_for_timeout(150)
            three=page.locator('[data-layout-mode="3d"]')
            if three.count(): three.click(); page.wait_for_timeout(3600); page.screenshot(path=str(out/f'layout_3d_{name}.png'), full_page=True)
        results.append({'viewport':[w,h], 'errors':errors, 'console':console, 'url':page.url, 'title':page.title()})
        page.close()
    browser.close()
Path('/mnt/data/dps_v2.7.0_rc3_prototype/validation/browser-smoke-rc3.json').write_text(json.dumps(results,ensure_ascii=False,indent=2),encoding='utf-8')
print(json.dumps(results,ensure_ascii=False,indent=2))
