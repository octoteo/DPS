import asyncio, base64, mimetypes, json, re
from pathlib import Path
from playwright.async_api import async_playwright
ROOT=Path('/mnt/data/dps_v2.7.0_rc3_prototype')
OUT=ROOT/'validation-screenshots'/'rc3'
OUT.mkdir(parents=True,exist_ok=True)

def embedded_html():
    h=(ROOT/'index.html').read_text(encoding='utf-8')
    for a in (ROOT/'assets').iterdir():
        if a.is_file():
            mime=mimetypes.guess_type(a.name)[0] or 'application/octet-stream'
            uri='data:'+mime+';base64,'+base64.b64encode(a.read_bytes()).decode()
            h=h.replace('./assets/'+a.name,uri).replace('assets/'+a.name,uri)
    return h

async def main():
    result={'pages':[], 'errors':[], 'checks':[]}
    async with async_playwright() as p:
        b=await p.chromium.launch(headless=True,executable_path='/usr/bin/chromium',args=['--no-sandbox','--disable-dev-shm-usage'])
        page=await b.new_page(viewport={'width':1920,'height':1080});page.set_default_timeout(5000)
        page.on('pageerror',lambda e: result['errors'].append('pageerror:'+str(e)))
        page.on('console',lambda m: result['errors'].append('console:'+m.type+':'+m.text) if m.type=='error' else None)
        await page.set_content(embedded_html(),wait_until='load');await page.fill('#loginUser','admin');await page.fill('#loginPass','12345678');await page.click('#loginSubmit');await page.wait_for_timeout(500)
        ids=await page.eval_on_selector_all('[data-page]','els=>[...new Set(els.map(x=>x.dataset.page).filter(Boolean))]')
        skip={'profile'}
        for pid in ids:
            if pid in skip: continue
            try:
                await page.evaluate("id=>{const e=document.querySelector(`[data-page=\"${id}\"]`); if(e)e.click()}",pid)
                await page.wait_for_timeout(140)
                visible=await page.locator('#workspace .page').count()>0
                text=(await page.locator('#workspace').inner_text())[:12000]
                bad=[x for x in ['SIMULATION','TODO_SITE_CONFIRMATION','场景注入','单步推进','注入来箱请求','应用握手场景'] if x in text]
                result['pages'].append({'id':pid,'rendered':visible,'forbidden_visible':bad})
            except Exception as e:
                result['pages'].append({'id':pid,'rendered':False,'error':str(e)})
        # layout interactions
        await page.evaluate("document.querySelector('[data-page=\"layout\"]').click()");await page.wait_for_timeout(200)
        await page.locator('[data-plant-object="S1"]').click();await page.wait_for_timeout(100)
        s1detail='S1 · 称重扫码 / NG' in await page.locator('#objectDetail').inner_text()
        await page.locator('[data-action="v27-cad-overlay"]').click();await page.wait_for_timeout(100)
        cad=await page.locator('.v27-cad-layout.cad-on').count()==1 and await page.locator('.v27-cad-image').count()==1
        await page.locator('[data-action="rc2-layout-focus"][data-focus="core"]').click();await page.wait_for_timeout(100)
        vb=await page.locator('.v27-cad-layout').get_attribute('viewBox')
        result['checks'] += [ {'name':'S1 detail','pass':s1detail}, {'name':'CAD overlay','pass':cad}, {'name':'core focus viewbox','pass':vb=='690 72 1283 330'}]
        await b.close()
    result['pass']=not result['errors'] and all(x.get('rendered') and not x.get('forbidden_visible') for x in result['pages']) and all(x['pass'] for x in result['checks'])
    (ROOT/'validation'/'production-ui-smoke-rc3.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(result,ensure_ascii=False,indent=2))
asyncio.run(main())
