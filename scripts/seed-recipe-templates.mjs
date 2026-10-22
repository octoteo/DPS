// scripts/seed-recipe-templates.mjs
// 基于客户已确认生产包装规格基线 (A～L) 与经典工业结构，通过真实 Command API 管道创建并发布码垛配方模板
// 遵循 DPS-PRD-CARTON-SPEC 规范：
// 1. 覆盖客户已确认生产包装规格 A～L 表 (12组)
// 2. 居中对称码垛，重心对齐托盘几何中心
// 3. 外周纸箱标签朝向托盘外部

const BASE = "http://localhost:5043";
const PASSWORD = process.env.LINE_ADMIN_PASSWORD || "Admin-Passw0rd!";
const cookies = {};

function cookieHeader() {
  return Object.entries(cookies)
    .map(([k, v]) => `${k}=${v}`)
    .join("; ");
}

function captureCookies(res) {
  const setCookies =
    typeof res.headers.getSetCookie === "function"
      ? res.headers.getSetCookie()
      : [];
  for (const sc of setCookies) {
    const [kv] = sc.split(";");
    const eqIdx = kv.indexOf("=");
    if (eqIdx > 0) cookies[kv.slice(0, eqIdx).trim()] = kv.slice(eqIdx + 1);
  }
}

let afToken = "";
let afName = "";

async function freshAntiforgery() {
  const r = await fetch(BASE + "/api/v1/security/antiforgery", {
    headers: { Cookie: cookieHeader() },
  });
  captureCookies(r);
  const j = await r.json();
  afToken = j.requestToken;
  afName = j.headerName;
}

async function api(method, path, body) {
  const headers = { Accept: "application/json", Cookie: cookieHeader() };
  if (afToken) headers[afName] = afToken;
  if (body) headers["Content-Type"] = "application/json";
  const res = await fetch(BASE + path, {
    method,
    headers,
    body: body ? JSON.stringify(body) : undefined,
  });
  captureCookies(res);
  const text = await res.text();
  let json = null;
  try {
    json = JSON.parse(text);
  } catch {}
  return { status: res.status, json, text };
}

async function reauthenticate() {
  await freshAntiforgery();
  const r = await api("POST", "/api/v1/auth/reauthenticate", {
    password: PASSWORD,
  });
  if (r.status !== 200)
    throw new Error(`reauthenticate ${r.status}: ${r.text?.slice(0, 200)}`);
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
  const r = await api("POST", `/api/v1/commands/${type}`, body);
  if (r.status !== 202)
    throw new Error(`${type} ${r.status}: ${(r.text || "").slice(0, 300)}`);
  const commandId = r.json?.commandId;
  if (!commandId) throw new Error(`${type} 202 without commandId`);
  for (let i = 0; i < 300; i++) {
    const s = await api("GET", `/api/v1/commands/${commandId}`);
    const state = s.json?.state;
    if (state === "Completed") return s.json;
    if (
      ["Rejected", "Failed", "TimedOut", "Cancelled", "Unknown"].includes(state)
    ) {
      throw new Error(
        `${type} ${state}: ${s.json?.failureCode || ""} ${s.json?.failureDetail || ""}`,
      );
    }
    await new Promise((resolve) => setTimeout(resolve, 100));
  }
  throw new Error(`${type} timeout waiting terminal state`);
}

async function getJson(path) {
  const r = await api("GET", path);
  if (r.status !== 200)
    throw new Error(`GET ${path} ${r.status}: ${r.text?.slice(0, 200)}`);
  return r.json;
}

// 引入生成的模板数据定义
import { RECIPE_TEMPLATES } from "../frontend/src/modules/recipes/recipe-templates.ts";

async function ensureRecipe(tpl, materials) {
  const existingList = await getJson("/api/v1/recipes?page=1&pageSize=100");
  let current = existingList.items?.find((r) => r.code === tpl.code);
  const payload = tpl.buildPayload(materials);

  if (!payload.packagingMaterialId) {
    const matchByDim = materials.find(
      (m) =>
        m.lengthMm === tpl.cartonDimensions.length &&
        m.widthMm === tpl.cartonDimensions.width,
    );
    if (matchByDim) payload.packagingMaterialId = matchByDim.id;
    else if (current?.packagingMaterialId)
      payload.packagingMaterialId = current.packagingMaterialId;
  }
  if (!payload.finishedMaterialId && current?.finishedMaterialId) {
    payload.finishedMaterialId = current.finishedMaterialId;
  }

  if (
    current?.lifecycle === "Published" ||
    current?.lifecycle === "NeedsRevalidation"
  ) {
    const detail = await getJson(`/api/v1/recipes/${current.id}`);
    const curPatterns = detail.patterns || [];
    const tgtPatterns = payload.patterns || [];
    const isLayerRuleSame = detail.layerRule?.kind === payload.layerRule.kind;
    const isPatternsSame =
      curPatterns.length === tgtPatterns.length &&
      curPatterns.every((curPat, patIdx) => {
        const tgtPat = tgtPatterns[patIdx];
        if (!tgtPat || curPat.key !== tgtPat.key) return false;
        const curPlacements = curPat.placements || [];
        const tgtPlacements = tgtPat.placements || [];
        if (curPlacements.length !== tgtPlacements.length) return false;
        return curPlacements.every((p, idx) => {
          const tp = tgtPlacements[idx];
          return (
            tp &&
            p.xMm === tp.xMm &&
            p.yMm === tp.yMm &&
            p.rotation === tp.rotation &&
            p.labelFace === tp.labelFace
          );
        });
      });
    const isIdentical = isLayerRuleSame && isPatternsSame;

    if (isIdentical) {
      console.log(
        `[UP_TO_DATE] ${tpl.code} 已发布版本与最新模板完全一致，复用现有版本。`,
      );
      return current.id;
    }

    console.log(
      `[UPGRADING] ${tpl.code} 检测到历史布局差异，创建新修订进行物理修正...`,
    );
    await cmd(
      "Recipe.CreateRevision",
      { sourceRecipeVersionId: current.id },
      {
        expectedVersion: current.version,
        reason: "seed-upgrade-outward-correction",
      },
    );
    const freshList = await getJson("/api/v1/recipes?page=1&pageSize=100");
    current = freshList.items?.find(
      (r) => r.code === tpl.code && r.lifecycle === "Draft",
    );
    if (!current) throw new Error(`创建修订后未找到 Draft 版本: ${tpl.code}`);
  }

  if (!current) {
    console.log(`[CREATE] 创建配方草稿: ${tpl.code} - ${tpl.name}`);
    await cmd("Recipe.SaveDraft", payload, { reason: "seed-recipe-template" });
    const fresh = await getJson("/api/v1/recipes?page=1&pageSize=100");
    current = fresh.items?.find((r) => r.code === tpl.code);
    if (!current) throw new Error(`创建草稿后未找到配方: ${tpl.code}`);
  }

  if (current.lifecycle === "Draft") {
    await cmd(
      "Recipe.SaveDraft",
      {
        ...payload,
        recipeVersionId: current.id,
        recipeId: current.recipeId,
        lifecycle: "Draft",
      },
      { expectedVersion: current.version, reason: "sync-draft-payload" },
    );
    const fresh = await getJson("/api/v1/recipes?page=1&pageSize=100");
    current = fresh.items?.find((r) => r.code === tpl.code);
  }

  const detail = await getJson(`/api/v1/recipes/${current.id}`);
  const blocking =
    detail.currentEvaluation?.issues?.filter(
      (issue) => issue.severity === "Blocking",
    ) || [];
  if (blocking.length) {
    console.log(
      `[DRAFT_PRESERVED] ${tpl.code} 保留名义草稿待现场工艺确认，不自动推进发布：${blocking.map((issue) => issue.message).join("；")}`,
    );
    return current.id;
  }

  for (const targetState of ["ReviewReady", "Approved"]) {
    if (current.lifecycle === targetState || current.lifecycle === "Published")
      continue;
    if (targetState === "ReviewReady" && current.lifecycle !== "Draft")
      continue;
    if (targetState === "Approved" && current.lifecycle !== "ReviewReady")
      continue;

    console.log(`[PROMOTE] 推进生命周期 ${tpl.code} -> ${targetState}`);
    await cmd(
      "Recipe.SaveDraft",
      {
        ...payload,
        recipeVersionId: current.id,
        recipeId: current.recipeId,
        lifecycle: targetState,
      },
      { expectedVersion: current.version, reason: "seed-recipe-template" },
    );

    const fresh = await getJson("/api/v1/recipes?page=1&pageSize=100");
    current = fresh.items?.find((r) => r.code === tpl.code);
  }

  if (current.lifecycle === "Approved") {
    console.log(`[PUBLISH] 正式发布配方: ${tpl.code}`);
    await reauthenticate();
    await cmd(
      "Recipe.Publish",
      { recipeVersionId: current.id },
      { expectedVersion: current.version, reason: "seed-recipe-template" },
    );
    const publishedList = await getJson("/api/v1/recipes?page=1&pageSize=100");
    current = publishedList.items?.find((r) => r.code === tpl.code);
  }

  if (current?.lifecycle !== "Published") {
    throw new Error(`配方发布未就绪: ${tpl.code}, 状态: ${current?.lifecycle}`);
  }
  console.log(
    `[SUCCESS] 成功发布配方模板: ${tpl.code} - ${tpl.name} (id: ${current.id.slice(0, 8)})`,
  );
  return current.id;
}

async function main() {
  await freshAntiforgery();
  const login = await api("POST", "/api/v1/auth/login", {
    userName: "admin",
    password: PASSWORD,
  });
  if (login.status !== 200)
    throw new Error(`admin 登录失败: ${login.status} ${login.text}`);
  console.log("管理员认证成功:", login.json?.userName);
  await freshAntiforgery();

  const materialsData = await getJson("/api/v1/materials?pageSize=100");
  const materials = materialsData.items || [];

  for (const tpl of RECIPE_TEMPLATES) {
    try {
      await ensureRecipe(tpl, materials);
    } catch (err) {
      console.error(`处理模板 ${tpl.code} 异常:`, err.message);
    }
  }

  const finalPage = await getJson("/api/v1/recipes?page=1&pageSize=100");
  console.log(`\n==== 码垛配方库当前有效配方数: ${finalPage.total} ====`);
  for (const item of finalPage.items || []) {
    console.log(
      `- [${item.code}] ${item.name} | ${item.lifecycle} | ${item.packagingMaterialCode || item.packagingMaterialId?.slice(0, 8)} | ${item.layerCount}层 · ${item.totalBoxes}箱`,
    );
  }
}

main().catch((err) => {
  console.error("执行失败:", err);
  process.exit(1);
});
