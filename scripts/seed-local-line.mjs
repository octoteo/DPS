// R13 seed-local-line.mjs — 经 HTTP 门禁种入本地产线仿真数据：
// 能力(机械+运营) → 物料 → 配方(3阶段+发布) → 批次(创建+启动) → P01 周期。
// 认证链：登录 → (首登改密) → antiforgery 与 claims 绑定（每次身份变化后必须重取）→
// 高风险命令前 reauthenticate（5 分钟窗口）。
const BASE = 'http://localhost:5043';
const PASSWORD = process.env.LINE_ADMIN_PASSWORD || 'Local-Line-Admin!2026';
const cookies = {};

function cookieHeader() {
  return Object.entries(cookies).map(([k, v]) => `${k}=${v}`).join('; ');
}

function captureCookies(res) {
  const setCookies = typeof res.headers.getSetCookie === 'function' ? res.headers.getSetCookie() : [];
  for (const sc of setCookies) {
    const [kv] = sc.split(';');
    const eqIdx = kv.indexOf('=');
    if (eqIdx > 0) cookies[kv.slice(0, eqIdx).trim()] = kv.slice(eqIdx + 1);
  }
}

async function api(method, path, body) {
  const headers = { 'Accept': 'application/json', 'Cookie': cookieHeader() };
  if (globalThis.afToken) headers[globalThis.afName] = globalThis.afToken;
  if (body) headers['Content-Type'] = 'application/json';
  const res = await fetch(BASE + path, { method, headers, body: body ? JSON.stringify(body) : undefined });
  captureCookies(res);
  const text = await res.text();
  let json = null;
  try { json = JSON.parse(text); } catch { }
  return { status: res.status, json, text };
}

// Node fetch 默认不携带 Cookie；antiforgery token 与当前 claims 用户绑定，
// 匿名铸造的 token 在登录后的 POST 上必然 AntiForgeryValidationFailed。
async function freshAntiforgery() {
  const r = await api('GET', '/api/v1/security/antiforgery');
  if (r.status !== 200) throw new Error(`antiforgery ${r.status}`);
  globalThis.afToken = r.json.requestToken;
  globalThis.afName = r.json.headerName;
}

async function loginOnce(password) {
  return api('POST', '/api/v1/auth/login', { userName: 'line-admin', password });
}

async function reauthenticate() {
  await freshAntiforgery();
  const r = await api('POST', '/api/v1/auth/reauthenticate', { password: PASSWORD });
  if (r.status !== 200) throw new Error(`reauthenticate ${r.status}: ${r.text?.slice(0, 200)}`);
  await freshAntiforgery();
}

async function cmd(type, payload, { expectedVersion, reason } = {}) {
  const body = {
    commandId: crypto.randomUUID(),
    clientTimestamp: new Date().toISOString(),
    payload,
  };
  if (expectedVersion != null) body.expectedVersion = expectedVersion;
  if (reason != null) body.reason = reason;
  const r = await api('POST', `/api/v1/commands/${type}`, body);
  if (r.status !== 202) throw new Error(`${type} ${r.status}: ${(r.text || '').slice(0, 300)}`);
  const commandId = r.json?.commandId;
  if (!commandId) throw new Error(`${type} 202 without commandId`);
  for (let i = 0; i < 300; i++) {
    const s = await api('GET', `/api/v1/commands/${commandId}`);
    const state = s.json?.state;
    if (state === 'Completed') return s.json;
    if (['Rejected', 'Failed', 'TimedOut', 'Cancelled', 'Unknown'].includes(state)) {
      throw new Error(`${type} ${state}: ${s.json?.failureCode || ''} ${s.json?.failureDetail || ''}`);
    }
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  throw new Error(`${type} timeout waiting terminal state`);
}

async function getJson(path) {
  const r = await api('GET', path);
  if (r.status !== 200) throw new Error(`GET ${path} ${r.status}: ${r.text?.slice(0, 200)}`);
  return r.json;
}

// ---- 1. 登录与首登改密（SEC-001）----
await freshAntiforgery();
let login = await loginOnce(PASSWORD);
if (login.status === 401) {
  const legacy = await loginOnce('Local-Line-Admin!2026');
  if (legacy.status !== 200) throw new Error(`login failed: ${legacy.status}`);
  login = legacy;
}
if (login.status !== 200) throw new Error(`login failed: ${login.status} ${login.text?.slice(0, 200)}`);
if (login.json?.requiresPasswordChange) {
  await freshAntiforgery();
  const changeRes = await api('POST', '/api/v1/auth/change-password', { currentPassword: PASSWORD, newPassword: PASSWORD });
  if (changeRes.status !== 204 && changeRes.status !== 200) {
    throw new Error(`change-password ${changeRes.status}: ${changeRes.text?.slice(0, 300)}`);
  }
  for (const k of Object.keys(cookies)) delete cookies[k];
  await freshAntiforgery();
  login = await loginOnce(PASSWORD);
  if (login.status !== 200 || login.json?.requiresPasswordChange) throw new Error('relogin after password change failed');
}
console.log('login OK, requiresPasswordChange:', login.json?.requiresPasswordChange ?? false);
await freshAntiforgery();

// ---- 2. 能力：已有 Active 档位则复用，否则建立（机械+运营）----
async function ensureCapability(scope) {
  const overview = await getJson('/api/v1/system/capabilities');
  const active = scope === 'Mechanical' ? overview.activeMechanical : overview.activeOperational;
  if (active) {
    console.log(`capability ${scope} already active (revision ${active.revision})`);
    return;
  }
  await cmd('Capability.SaveDraft', {
    profileId: null,
    scope,
    dimensionPolicy: 'NormalizedHorizontalSides',
    minLengthMm: 50, maxLengthMm: 2000, minWidthMm: 50, maxWidthMm: 1500, minHeightMm: 20, maxHeightMm: 500,
  }, { reason: 'local-line-seed' });
  const fresh = await getJson('/api/v1/system/capabilities');
  const drafts = fresh.profiles.filter(p => p.scope === scope && p.lifecycle === 'Draft');
  if (drafts.length === 0) throw new Error(`no ${scope} draft profile`);
  const draft = drafts[drafts.length - 1];
  await reauthenticate();
  await cmd('Capability.Activate', { profileId: draft.id }, { expectedVersion: draft.version, reason: 'local-line-seed' });
  console.log(`capability ${scope} activated (revision ${draft.revision})`);
}
await ensureCapability('Mechanical');
await ensureCapability('Operational');

// ---- 3. 物料：按 code 幂等 upsert（码垛启用需要 Active 运营能力）----
const materialPage = await getJson('/api/v1/materials?page=1&pageSize=50');
async function upsertMaterial(material) {
  const existing = materialPage.items.find(m => m.code === material.code);
  if (existing) {
    await cmd('Material.Save', { ...material, materialId: existing.id ?? existing.materialId },
      { expectedVersion: existing.version });
    return existing.id ?? existing.materialId;
  }
  await cmd('Material.Save', { ...material, materialId: null });
  const fresh = await getJson('/api/v1/materials?page=1&pageSize=50');
  const found = fresh.items.find(m => m.code === material.code);
  if (!found) throw new Error(`material ${material.code} not found after save`);
  return found.id ?? found.materialId;
}
const fgId = await upsertMaterial({
  code: 'FG-LINE', name: 'Finished Product', kind: 'FinishedGoods', status: 'Active',
  lengthMm: null, widthMm: null, heightMm: null, unitOfMeasure: 'kg',
  barcode: null, gtin: null, tareWeightKg: null, enabledForPalletizing: false, notes: null,
});
const pkgId = await upsertMaterial({
  code: 'PKG-LINE', name: 'Packaging Carton', kind: 'Packaging', status: 'Active',
  lengthMm: 400, widthMm: 300, heightMm: 250, unitOfMeasure: 'kg',
  barcode: null, gtin: null, tareWeightKg: 2.0, enabledForPalletizing: true, notes: null,
});
console.log('materials OK:', fgId.slice(0, 8), pkgId.slice(0, 8));

// ---- 4. 配方：Draft → ReviewReady → Approved → Published（已发布则复用）----
const definition = (lifecycle) => ({
  lifecycle,
  code: 'RCP-LINE-01', name: 'Local Line Recipe',
  finishedMaterialId: fgId,
  packagingMaterialId: pkgId,
  nominalPackedUnitWeightKg: 25.0,
  patterns: [{ key: 'A', placements: [
      { placementId: crypto.randomUUID(), sequence: 1, xMm: 200, yMm: 150, layerNumber: 1, rotation: 'Deg0', labelFace: 'Front' },
      { placementId: crypto.randomUUID(), sequence: 2, xMm: 600, yMm: 150, layerNumber: 1, rotation: 'Deg0', labelFace: 'Front' },
      { placementId: crypto.randomUUID(), sequence: 3, xMm: 1000, yMm: 150, layerNumber: 1, rotation: 'Deg0', labelFace: 'Front' },
    ] }],
  layerRule: { kind: 'SinglePatternRepeat', primaryPatternKey: 'A', alternatePatternKey: null, layerCount: 2 },
});
async function currentRecipeVersion() {
  const page = await getJson('/api/v1/recipes?page=1&pageSize=50');
  const versions = (page.items ?? []).filter(r => r.code === 'RCP-LINE-01');
  if (versions.length === 0) return null;
  const published = versions.find(r => r.lifecycle === 'Published');
  if (published) return published;
  return versions.reduce((a, b) => ((b.revision ?? 0) > (a.revision ?? 0) ? b : a));
}
{
  const existing = await currentRecipeVersion();
  if (existing && existing.lifecycle === 'Published') {
    console.log('recipe already published:', existing.id.slice(0, 8), 'version', existing.version);
  } else {
    if (!existing || existing.lifecycle === 'NeedsRevalidation') {
      if (existing) {
        // 新版本能力使旧配方失效 → 从失效版本派生新修订（回到 Draft）。
        await cmd('Recipe.CreateRevision', { sourceRecipeVersionId: existing.id },
          { expectedVersion: existing.version, reason: 'local-line-seed' });
      } else {
        // 创建：不得携带 recipeId/recipeVersionId（Server 所有）
        await cmd('Recipe.SaveDraft', { recipeVersionId: null, recipeId: null, ...definition('Draft') }, { reason: 'local-line-seed' });
      }
    }
    for (const lifecycle of ['ReviewReady', 'Approved']) {
      const current = await currentRecipeVersion();
      if (current.lifecycle === 'Published') break;
      if (lifecycle === 'ReviewReady' && current.lifecycle !== 'Draft') continue;
      if (lifecycle === 'Approved' && current.lifecycle !== 'ReviewReady') continue;
      await cmd('Recipe.SaveDraft', { recipeVersionId: current.id, recipeId: current.recipeId, ...definition(lifecycle) },
        { expectedVersion: current.version, reason: 'local-line-seed' });
    }
    const approved = await currentRecipeVersion();
    if (approved.lifecycle !== 'Published') {
      if (approved.lifecycle !== 'Approved') throw new Error(`lifecycle ${approved.lifecycle}, expected Approved`);
      await reauthenticate();
      await cmd('Recipe.Publish', { recipeVersionId: approved.id }, { expectedVersion: approved.version, reason: 'local-line-seed' });
    }
    const published = await currentRecipeVersion();
    if (published.lifecycle !== 'Published') throw new Error(`lifecycle ${published.lifecycle}, expected Published`);
    console.log('recipe published:', published.id.slice(0, 8), 'version', published.version);
  }
}
const published = await currentRecipeVersion();
if (published.lifecycle !== 'Published') throw new Error(`lifecycle ${published.lifecycle}, expected Published`);
const publishedId = published.id;

// ---- 5. 批次：已活动则复用，Planned 则启动，否则创建 ----
async function ensureBatch() {
  const page = await getJson('/api/v1/batches?page=1&pageSize=20');
  const batch = page.items?.find(b => b.code === 'BATCH-LINE-01');
  if (batch) {
    if (batch.status === 'Active') {
      console.log('batch already active:', batch.batchId.slice(0, 8));
      return batch.batchId;
    }
    if (batch.status === 'Planned') {
      await cmd('Batch.Start', { batchId: batch.batchId }, { expectedVersion: batch.version });
      console.log('batch started:', batch.batchId.slice(0, 8));
      return batch.batchId;
    }
    throw new Error(`batch status ${batch.status}, expected Active or Planned`);
  }
  await cmd('Batch.Create', { code: 'BATCH-LINE-01', recipeVersionId: publishedId, plannedQuantity: 6, source: 'Manual' });
  const fresh = await getJson('/api/v1/batches?page=1&pageSize=20');
  const created = fresh.items?.find(b => b.code === 'BATCH-LINE-01');
  if (!created) throw new Error('batch not found after create');
  await cmd('Batch.Start', { batchId: created.batchId }, { expectedVersion: created.version });
  console.log('batch started:', created.batchId.slice(0, 8));
  return created.batchId;
}
const batchId = await ensureBatch();

// ---- 6. P01 周期：Empty 才启动（绑定活动批次 + 已发布配方）----
const station = await getJson('/api/v1/pallet-stations/P01');
if (station.state === 'Empty') {
  await cmd('Pallet.StartCycle', { palletStationId: 'P01', recipeVersionId: publishedId, batchId },
    { expectedVersion: station.stateVersion });
  console.log('pallet cycle started on P01');
} else {
  console.log('pallet station P01 state:', station.state, '(cycle already running)');
}

// ---- 7. 箱流验证（可选：SEED_CHECK_FLOWS=1 时等待并校验 ≥3 箱 Placed）----
if (process.env.SEED_CHECK_FLOWS === '1') {
  console.log('Waiting 45s for PLC-01 auto flow...');
  await new Promise(r => setTimeout(r, 45000));

  const flowPage = await getJson('/api/v1/box-flows?page=1&pageSize=50');
  const items = flowPage.items || [];
  for (const flow of items) {
    console.log(`  ${flow.barcode} → ${flow.stage} route=${flow.route ?? '-'}`);
  }
  const placed = items.filter(f => f.stage === 'Placed').length;
  const blocked = items.filter(f => f.stage === 'Blocked' || f.stage === 'HeldByRobot').length;
  console.log(`box-flows: ${items.length}, placed: ${placed}, blocked/held: ${blocked}`);
  if (items.length < 3 || placed < 3) {
    console.log('FAIL: fewer than 3 boxes reached Placed');
    process.exit(1);
  }
  console.log('PASS: >=3 boxes Placed');
} else {
  console.log('seed done（模拟器随后启动；SEED_CHECK_FLOWS=1 可附带箱流校验）');
}
