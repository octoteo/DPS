// scripts/seed-recipe-templates.mjs
// 基于系统纸箱示例范围数据，通过真实 Command API 管道创建并发布多套工业码垛配方模板：
// 1. RCP-STD-INTERLOCK: 标准砖砌交错垛模板（PKG-LINE 400x300x250, 40箱）
// 2. RCP-PINWHEEL-01:   四向风车防呆垛模板（PACK-H 500x240x210, 32箱）
// 3. RCP-HEAVY-LOAD:    重载大件对齐垛模板（XMSU7BZ 550x410x380, 12箱）
// 4. RCP-VOL-INTERLOCK: 高容积交替互锁垛模板（XMSU8BZ 420x285x330, 32箱）

const BASE = 'http://localhost:5043';
const PASSWORD = process.env.LINE_ADMIN_PASSWORD || 'Admin-Passw0rd!';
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

let afToken = '';
let afName = '';

async function freshAntiforgery() {
  const r = await fetch(BASE + '/api/v1/security/antiforgery', { headers: { Cookie: cookieHeader() } });
  captureCookies(r);
  const j = await r.json();
  afToken = j.requestToken;
  afName = j.headerName;
}

async function api(method, path, body) {
  const headers = { Accept: 'application/json', Cookie: cookieHeader() };
  if (afToken) headers[afName] = afToken;
  if (body) headers['Content-Type'] = 'application/json';
  const res = await fetch(BASE + path, { method, headers, body: body ? JSON.stringify(body) : undefined });
  captureCookies(res);
  const text = await res.text();
  let json = null;
  try { json = JSON.parse(text); } catch { }
  return { status: res.status, json, text };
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
    await new Promise((resolve) => setTimeout(resolve, 100));
  }
  throw new Error(`${type} timeout waiting terminal state`);
}

async function getJson(path) {
  const r = await api('GET', path);
  if (r.status !== 200) throw new Error(`GET ${path} ${r.status}: ${r.text?.slice(0, 200)}`);
  return r.json;
}

// 模板配置定义
const templates = [
  {
    code: 'RCP-STD-INTERLOCK',
    name: '标准砖砌交错垛模板',
    finishedMaterialId: 'bc1d471a-6ecb-4f39-8a3b-ca0134aaa2c9', // FG-LINE
    packagingMaterialId: '61613833-2709-4fe8-973b-3322a2526b1b', // PKG-LINE 400x300x250
    nominalPackedUnitWeightKg: 20.0,
    layerRule: {
      kind: 'Alternating',
      primaryPatternKey: 'A',
      alternatePatternKey: 'B',
      layerCount: 4,
    },
    patterns: [
      {
        key: 'A',
        placements: [
          { sequence: 1, xMm: 200, yMm: 150, rotation: 'Deg0', labelFace: 'Front' },
          { sequence: 2, xMm: 600, yMm: 150, rotation: 'Deg0', labelFace: 'Front' },
          { sequence: 3, xMm: 1000, yMm: 150, rotation: 'Deg0', labelFace: 'Front' },
          { sequence: 4, xMm: 200, yMm: 450, rotation: 'Deg0', labelFace: 'Left' },
          { sequence: 5, xMm: 600, yMm: 450, rotation: 'Deg0', labelFace: 'Front' },
          { sequence: 6, xMm: 1000, yMm: 450, rotation: 'Deg0', labelFace: 'Right' },
          { sequence: 7, xMm: 150, yMm: 800, rotation: 'Deg90', labelFace: 'Left' },
          { sequence: 8, xMm: 450, yMm: 800, rotation: 'Deg90', labelFace: 'Back' },
          { sequence: 9, xMm: 750, yMm: 800, rotation: 'Deg90', labelFace: 'Back' },
          { sequence: 10, xMm: 1050, yMm: 800, rotation: 'Deg90', labelFace: 'Right' },
        ].map((p) => ({ ...p, placementId: crypto.randomUUID() })),
      },
      {
        key: 'B',
        placements: [
          { sequence: 1, xMm: 150, yMm: 200, rotation: 'Deg90', labelFace: 'Left' },
          { sequence: 2, xMm: 450, yMm: 200, rotation: 'Deg90', labelFace: 'Front' },
          { sequence: 3, xMm: 750, yMm: 200, rotation: 'Deg90', labelFace: 'Front' },
          { sequence: 4, xMm: 1050, yMm: 200, rotation: 'Deg90', labelFace: 'Right' },
          { sequence: 5, xMm: 200, yMm: 550, rotation: 'Deg0', labelFace: 'Left' },
          { sequence: 6, xMm: 600, yMm: 550, rotation: 'Deg0', labelFace: 'Front' },
          { sequence: 7, xMm: 1000, yMm: 550, rotation: 'Deg0', labelFace: 'Right' },
          { sequence: 8, xMm: 200, yMm: 850, rotation: 'Deg0', labelFace: 'Back' },
          { sequence: 9, xMm: 600, yMm: 850, rotation: 'Deg0', labelFace: 'Back' },
          { sequence: 10, xMm: 1000, yMm: 850, rotation: 'Deg0', labelFace: 'Back' },
        ].map((p) => ({ ...p, placementId: crypto.randomUUID() })),
      },
    ],
  },
  {
    code: 'RCP-PINWHEEL-01',
    name: '长箱正交矩阵垛模板',
    finishedMaterialId: '33a23cef-97a8-4603-b039-147c9252b3cc', // DM-750B
    packagingMaterialId: '35b81f7c-21b2-42ce-8bbc-e4476abab480', // PACK-H 500x240x210
    nominalPackedUnitWeightKg: 12.0,
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 4,
    },
    patterns: [
      {
        key: 'A',
        placements: [
          { sequence: 1, xMm: 120, yMm: 250, rotation: 'Deg90', labelFace: 'Left' },
          { sequence: 2, xMm: 360, yMm: 250, rotation: 'Deg90', labelFace: 'Front' },
          { sequence: 3, xMm: 600, yMm: 250, rotation: 'Deg90', labelFace: 'Front' },
          { sequence: 4, xMm: 840, yMm: 250, rotation: 'Deg90', labelFace: 'Front' },
          { sequence: 5, xMm: 1080, yMm: 250, rotation: 'Deg90', labelFace: 'Right' },
          { sequence: 6, xMm: 120, yMm: 750, rotation: 'Deg90', labelFace: 'Left' },
          { sequence: 7, xMm: 360, yMm: 750, rotation: 'Deg90', labelFace: 'Back' },
          { sequence: 8, xMm: 600, yMm: 750, rotation: 'Deg90', labelFace: 'Back' },
          { sequence: 9, xMm: 840, yMm: 750, rotation: 'Deg90', labelFace: 'Back' },
          { sequence: 10, xMm: 1080, yMm: 750, rotation: 'Deg90', labelFace: 'Right' },
        ].map((p) => ({ ...p, placementId: crypto.randomUUID() })),
      },
    ],
  },
  {
    code: 'RCP-HEAVY-LOAD',
    name: '重载大件对齐垛模板',
    finishedMaterialId: '7f348f9f-b839-418a-861d-bc8ecf197c6e', // XMSU7
    packagingMaterialId: '644927c3-ce1a-4195-bad2-7007e7c821c9', // XMSU7BZ 550x410x380
    nominalPackedUnitWeightKg: 25.0,
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 3,
    },
    patterns: [
      {
        key: 'A',
        placements: [
          { sequence: 1, xMm: 325, yMm: 295, rotation: 'Deg0', labelFace: 'Front' },
          { sequence: 2, xMm: 875, yMm: 295, rotation: 'Deg0', labelFace: 'Front' },
          { sequence: 3, xMm: 325, yMm: 705, rotation: 'Deg0', labelFace: 'Back' },
          { sequence: 4, xMm: 875, yMm: 705, rotation: 'Deg0', labelFace: 'Back' },
        ].map((p) => ({ ...p, placementId: crypto.randomUUID() })),
      },
    ],
  },
  {
    code: 'RCP-VOL-INTERLOCK',
    name: '高容积交替互锁垛模板',
    finishedMaterialId: 'd096f8d7-4697-4329-a519-da9052968918', // XMSU8
    packagingMaterialId: 'cf54c23f-8c9e-4997-bde1-51db3fff0b7b', // XMSU8BZ 420x285x330
    nominalPackedUnitWeightKg: 15.0,
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 4,
    },
    patterns: [
      {
        key: 'A',
        placements: [
          { sequence: 1, xMm: 250, yMm: 180, rotation: 'Deg0', labelFace: 'Front' },
          { sequence: 2, xMm: 670, yMm: 180, rotation: 'Deg0', labelFace: 'Front' },
          { sequence: 3, xMm: 1030, yMm: 250, rotation: 'Deg90', labelFace: 'Right' },
          { sequence: 4, xMm: 250, yMm: 465, rotation: 'Deg0', labelFace: 'Left' },
          { sequence: 5, xMm: 670, yMm: 465, rotation: 'Deg0', labelFace: 'Front' },
          { sequence: 6, xMm: 1030, yMm: 670, rotation: 'Deg90', labelFace: 'Right' },
          { sequence: 7, xMm: 250, yMm: 750, rotation: 'Deg0', labelFace: 'Back' },
          { sequence: 8, xMm: 670, yMm: 750, rotation: 'Deg0', labelFace: 'Back' },
        ].map((p) => ({ ...p, placementId: crypto.randomUUID() })),
      },
    ],
  },
];

async function ensureRecipe(tpl) {
  const page = await getJson('/api/v1/recipes?page=1&pageSize=100');
  const existing = (page.items ?? []).find((r) => r.code === tpl.code);
  if (existing && existing.lifecycle === 'Published') {
    console.log(`[PASS] 配方已发布: ${tpl.code} (id: ${existing.id.slice(0, 8)})`);
    return existing.id;
  }

  let current = existing;
  if (!current) {
    console.log(`[CREATE] 创建配方草稿: ${tpl.code} - ${tpl.name}`);
    await cmd(
      'Recipe.SaveDraft',
      {
        recipeVersionId: null,
        recipeId: null,
        lifecycle: 'Draft',
        code: tpl.code,
        name: tpl.name,
        finishedMaterialId: tpl.finishedMaterialId,
        packagingMaterialId: tpl.packagingMaterialId,
        nominalPackedUnitWeightKg: tpl.nominalPackedUnitWeightKg,
        patterns: tpl.patterns,
        layerRule: tpl.layerRule,
      },
      { reason: 'seed-recipe-template' }
    );
    const fresh = await getJson('/api/v1/recipes?page=1&pageSize=100');
    current = fresh.items?.find((r) => r.code === tpl.code);
    if (!current) throw new Error(`创建草稿后未找到配方: ${tpl.code}`);
  }

  // 状态推进 Draft -> ReviewReady -> Approved
  for (const targetState of ['ReviewReady', 'Approved']) {
    if (current.lifecycle === targetState || current.lifecycle === 'Published') continue;
    if (targetState === 'ReviewReady' && current.lifecycle !== 'Draft') continue;
    if (targetState === 'Approved' && current.lifecycle !== 'ReviewReady') continue;

    console.log(`[PROMOTE] 推进生命周期 ${tpl.code} -> ${targetState}`);
    await cmd(
      'Recipe.SaveDraft',
      {
        recipeVersionId: current.id,
        recipeId: current.recipeId,
        lifecycle: targetState,
        code: tpl.code,
        name: tpl.name,
        finishedMaterialId: tpl.finishedMaterialId,
        packagingMaterialId: tpl.packagingMaterialId,
        nominalPackedUnitWeightKg: tpl.nominalPackedUnitWeightKg,
        patterns: tpl.patterns,
        layerRule: tpl.layerRule,
      },
      { expectedVersion: current.version, reason: 'seed-recipe-template' }
    );

    const fresh = await getJson('/api/v1/recipes?page=1&pageSize=100');
    current = fresh.items?.find((r) => r.code === tpl.code);
  }

  if (current.lifecycle === 'Approved') {
    console.log(`[PUBLISH] 正式发布配方: ${tpl.code}`);
    await reauthenticate();
    await cmd(
      'Recipe.Publish',
      { recipeVersionId: current.id },
      { expectedVersion: current.version, reason: 'seed-recipe-template' }
    );
    const publishedList = await getJson('/api/v1/recipes?page=1&pageSize=100');
    current = publishedList.items?.find((r) => r.code === tpl.code);
  }

  if (current?.lifecycle !== 'Published') {
    throw new Error(`配方发布未就绪: ${tpl.code}, 状态: ${current?.lifecycle}`);
  }
  console.log(`[SUCCESS] 成功发布配方模板: ${tpl.code} - ${tpl.name} (id: ${current.id.slice(0, 8)})`);
  return current.id;
}

async function main() {
  await freshAntiforgery();
  const login = await api('POST', '/api/v1/auth/login', { userName: 'admin', password: PASSWORD });
  if (login.status !== 200) throw new Error(`admin 登录失败: ${login.status} ${login.text}`);
  console.log('管理员认证成功:', login.json?.userName);
  await freshAntiforgery();

  for (const tpl of templates) {
    try {
      await ensureRecipe(tpl);
    } catch (err) {
      console.error(`处理模板 ${tpl.code} 异常:`, err.message);
    }
  }

  const finalPage = await getJson('/api/v1/recipes?page=1&pageSize=100');
  console.log(`\n==== 码垛配方库当前有效配方数: ${finalPage.total} ====`);
  for (const item of finalPage.items || []) {
    console.log(`- [${item.code}] ${item.name} | ${item.lifecycle} | ${item.packagingMaterialCode || item.packagingMaterialId?.slice(0, 8)} | ${item.layerCount}层 · ${item.totalBoxes}箱`);
  }
}

main().catch((err) => {
  console.error('执行失败:', err);
  process.exit(1);
});
