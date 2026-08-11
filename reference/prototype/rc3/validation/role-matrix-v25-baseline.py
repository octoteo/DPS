import asyncio,base64,json,mimetypes
from pathlib import Path
from playwright.async_api import async_playwright
ROOT=Path('/mnt/data/dps_v2.5.0_prototype')

def embedded_html():
 h=(ROOT/'index.html').read_text()
 for a in (ROOT/'assets').iterdir():
  if a.is_file():
   m=mimetypes.guess_type(a.name)[0] or 'application/octet-stream';u='data:'+m+';base64,'+base64.b64encode(a.read_bytes()).decode();h=h.replace('./assets/'+a.name,u).replace('assets/'+a.name,u)
 return h

async def run_role(browser,account):
 p=await browser.new_page(viewport={'width':1600,'height':900});p.set_default_timeout(5000);errors=[]
 p.on('pageerror',lambda e:errors.append(str(e)))
 await p.set_content(embedded_html(),wait_until='load');await p.fill('#loginUser',account);await p.fill('#loginPass','12345678');await p.click('#loginSubmit');await p.wait_for_timeout(900)
 nav=await p.locator('#sidebar [data-page]').evaluate_all('(els)=>els.map(e=>e.dataset.page)')
 result={'account':account,'nav':nav,'errors':errors}
 if account=='operator':
  result['manualVisible']='manual' in nav
  await p.locator('#sidebar [data-page="recipes"]').click();await p.wait_for_timeout(120)
  result['recipeCreateHidden']=await p.locator('[data-action="recipe-create-revision"]').count()==0
  result['recipeEditDisabled']=await p.locator('[data-action="recipe-add-box"]').is_disabled()
  await p.locator('#sidebar [data-page="manual"]').click();await p.wait_for_timeout(120)
  result['manualControlsDisabled']=await p.locator('#workspace button:enabled').count()==0 and await p.locator('#workspace select:enabled').count()==0
  result['adminPagesHidden']=all(x not in nav for x in ['users','roles','permissions','menus','settings','backups','upgrade'])
 elif account=='engineer':
  await p.locator('#sidebar [data-page="recipes"]').click();await p.wait_for_timeout(120)
  result['recipeEditable']=await p.locator('[data-action="recipe-add-box"]').is_enabled()
  result['manualVisible']='manual' in nav
  result['adminPagesHidden']=all(x not in nav for x in ['users','roles','permissions','menus','settings','backups','upgrade'])
 else:
  result['adminPagesVisible']=all(x in nav for x in ['users','roles','permissions','menus','settings','backups','upgrade'])
 result['pass']=not errors and all(v for k,v in result.items() if isinstance(v,bool))
 await p.close();return result

async def main():
 async with async_playwright() as pw:
  b=await pw.chromium.launch(headless=True,executable_path='/usr/bin/chromium',args=['--no-sandbox','--disable-gpu'])
  results=[await run_role(b,x) for x in ['operator','engineer','admin']]
  await b.close()
 report={'results':results,'pass':all(x['pass'] for x in results)}
 (ROOT/'validation'/'role-matrix.json').write_text(json.dumps(report,ensure_ascii=False,indent=2))
 print(json.dumps(report,ensure_ascii=False,indent=2))
asyncio.run(main())
