// R13 seed-local-line.mjs：种入物料/能力/配方/批次/周期，验证 PLC-01 自动跑箱
const BASE = 'http://localhost:5043';
const USER = 'line-admin';
const PASS = process.env.LINE_ADMIN_PASSWORD || 'Local-Line-Admin!2026';

let cookieJar = {};
let afHeader = null, afToken = null;

function getCookieHeader() {
  return Object.entries(cookieJar).map(([k,v]) => k+'='+v).join('; ');
}

async function api(method, path, body) {
  const headers = { 'Accept': 'application/json' };
  if (afHeader) headers[afHeader] = afToken;
  if (body) headers['Content-Type'] = 'application/json';
  if (Object.keys(cookieJar).length > 0) headers['Cookie'] = getCookieHeader();
  const res = await fetch(BASE + path, { method, headers, body: body ? JSON.stringify(body) : undefined });
  const setCookies = typeof res.headers.getSetCookie === 'function' ? res.headers.getSetCookie() : [];
  for (const sc of setCookies) { const [kv] = sc.split(';'); const [k, ...v] = kv.split('='); cookieJar[k.trim()] = v.join('='); }
  const setCookie = res.headers.get('set-cookie');
  if (setCookie) cookieJar = setCookie.split(';')[0];
  const text = await res.text();
  let json = null;
  try { json = JSON.parse(text); } catch { }
  return { status: res.status, json, text };
}

// 1. Antiforgery + Login
const afRes = await fetch(BASE + '/api/v1/security/antiforgery');
const afJson = await afRes.json();
const scHeaders = typeof afRes.headers.getSetCookie === 'function' ? afRes.headers.getSetCookie() : [];
for (const sc of scHeaders) { const [kv] = sc.split(';'); const [k, ...v] = kv.split('='); cookieJar[k.trim()] = v.join('='); }
afHeader = afJson.headerName; afToken = afJson.requestToken;
console.log('antiforgery: cookie=' + (afJson.headerName) + ' token-prefix=' + afJson.requestToken?.slice(0,10));
const loginRes = await api('POST', '/api/v1/auth/login', { userName: USER, password: PASS });
console.log('login:', loginRes.status);
if (loginRes.status !== 200) { console.log(loginRes.text?.slice(0, 300)); process.exit(1); }

// 2. helper: submit command
async function cmd(type, payload, expectedVersion) {
  const r = await api('POST', `/api/v1/commands/${type}`, {
    commandId: crypto.randomUUID(),
    ...(expectedVersion != null ? { expectedVersion } : {}),
    clientTimestamp: new Date().toISOString(), payload,
  });
  return r;
}
async function waitCmd(commandId) {
  for (let i = 0; i < 200; i++) {
    const r = await api('GET', `/api/v1/commands/${commandId}`);
    if (r.json && !['Accepted', 'Executing'].includes(r.json.state)) return r.json;
    await new Promise(r => setTimeout(r, 100));
  }
  throw new Error('timeout');
}

// 3. Save materials
const matFg = await cmd('Material.Save', { code: 'FG-LINE', name: 'Finished Product', kind: 'Finished', lengthMm: 400, widthMm: 300, heightMm: 250, tareWeightKg: null, enabledForPalletizing: true });
console.log('material-fg:', matFg.status);
const matPkg = await cmd('Material.Save', { code: 'PKG-LINE', name: 'Packaging Carton', kind: 'Packaging', lengthMm: 400, widthMm: 300, heightMm: 250, tareWeightKg: 2.0, enabledForPalletizing: true });
console.log('material-pkg:', matPkg.status);

// 4. Read materials to get IDs
const matPage = await api('GET', '/api/v1/materials?page=1&pageSize=50');
const materials = matPage.json?.items || [];
const fg = materials.find(m => m.code === 'FG-LINE');
const pkg = materials.find(m => m.code === 'PKG-LINE');
if (!fg || !pkg) { console.log('materials not found'); process.exit(1); }
console.log('materials found:', fg.id, pkg.id);

// 5. Capability draft + activate
const capDraft = await cmd('Capability.SaveDraft', {
  scope: 'Operational', dimensionPolicy: { minLengthMm: 50, maxLengthMm: 2000, minWidthMm: 50, maxWidthMm: 1500, minHeightMm: 20, maxHeightMm: 500 },
  minLengthMm: 50, maxLengthMm: 2000, minWidthMm: 50, maxWidthMm: 1500, minHeightMm: 20, maxHeightMm: 500,
});
console.log('capability-draft:', capDraft.status);
const capOverview = await api('GET', '/api/v1/system/capabilities');
const opProfile = capOverview.json?.profiles?.find(p => p.scope === 'Operational' && p.lifecycle === 'Draft');
if (opProfile) {
  const capAct = await cmd('Capability.Activate', { profileId: opProfile.id });
  console.log('capability-activate:', capAct.status);
}

// 6. Recipe: SaveDraft ×3 → Publish
const now = new Date().toISOString();
const definition = {
  code: 'RCP-LINE-01', name: 'Local Line Recipe', finishedMaterialId: fg.materialId || fg.id, packagingMaterialId: pkg.materialId || pkg.id,
  nominalPackedUnitWeightKg: 25.0,
  patterns: [{ key: 'A', placements: [{ placementId: crypto.randomUUID(), sequence: 1, xMm: 200, yMm: 150, layerNumber: 1, rotation: 'Deg0', labelFace: 'Front' }] }],
  layerRule: { kind: 'SinglePatternRepeat', primaryPatternKey: 'A', layerCount: 2 },
};
let recipeVersionId = crypto.randomUUID();
const recipeId = crypto.randomUUID();
for (let rev = 1; rev <= 3; rev++) {
  const lifecycle = rev === 1 ? 'Draft' : rev === 2 ? 'ReviewReady' : 'Approved';
  const r = await cmd('Recipe.SaveDraft', { recipeVersionId, recipeId, revision: rev, definition, lifecycle, reason: 'seed' });
  console.log(`recipe-draft-r${rev}:`, r.status);
}
const pub = await cmd('Recipe.Publish', { recipeVersionId, publisher: 'line-admin', verificationEvidence: 'seed', reason: 'seed' });
console.log('recipe-publish:', pub.status);

// Read published recipe to get recipeVersionId
const recipes = await api('GET', '/api/v1/recipes?page=1&pageSize=50&lifecycle=Published');
const published = recipes.json?.items?.find(r => r.recipeCode === 'RCP-LINE-01');
if (!published) { console.log('published recipe not found'); process.exit(1); }
const publishedRecipeVersionId = published.recipeVersionId || published.id;
console.log('recipe published:', publishedRecipeVersionId);

// 7. Batch: Create + Start
const batchCreate = await cmd('Batch.Create', { code: 'BATCH-LINE-01', recipeVersionId: publishedRecipeVersionId, plannedQuantity: 6, source: 'Manual' });
console.log('batch-create:', batchCreate.status);
const batchId = batchCreate.json?.commandId;
if (batchId) { const bc = await waitCmd(batchId); console.log('batch-create state:', bc.state, bc.failureCode); }

// Start batch
const batchStart = await cmd('Batch.Start', { batchId: batchCreate.json ? undefined : undefined }, null);
// Actually Batch.Start payload needs batchId — check contract
const batchStart2 = await cmd('Batch.Start', { batchId: batchId || batchCreate.json?.commandId }, null);
console.log('batch-start:', batchStart2.status);

// 8. Pallet.StartCycle on P01
const palletStart = await cmd('Pallet.StartCycle', { palletStationId: 'P01' });
console.log('pallet-start:', palletStart.status);

// 9. Wait and check box flows
console.log('Waiting 30s for PLC-01 to drive boxes...');
await new Promise(r => setTimeout(r, 30000));
const flows = await api('GET', '/api/v1/box-flows?page=1&pageSize=50');
console.log('box-flows:', JSON.stringify(flows.json?.items?.map(f => ({ barcode: f.barcode, stage: f.stage, route: f.route })) || []).slice(0, 500));
console.log('DONE');
