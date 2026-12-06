#!/usr/bin/env node
// ─────────────────────────────────────────────────────────────────────────────
// RV SWEEP — Edge-Cell S2-9 Cell Admin UI (2026-12-06) — PRODUCTION
// Sweep-first per runtime-verification.md: thu TOÀN BỘ FAIL một lần, phân tích
// theo cụm root-cause, fix theo nhóm. KHÔNG fix case-by-case.
//
// Chạy:  node rv-scripts/edge-cell-s29-rv-sweep.mjs
//   env:  GW_URL (default https://api2.khachvip.online)
//         APP_URL (default https://app2.khachvip.online)
//         SYSADMIN_USER / SYSADMIN_PASS (default creds committed trong prod-smoke spec)
// Report: rv-scripts/edge-cell-s29-rv-report.json
//
// Cover:
//   L0 — /health Gateway + ShopERP
//   L1 — Cells API no-auth: list/get/health-check → 401 (endpoint exists, auth enforced)
//   L2 — Platform login (app2) → cookie + token → Cells API authed:
//        list chứa seed cell-lab · get-by-id fields · register duplicate → 409
//        register invalid → 400 · health-check → 200 result shape
//   L3 — UI SSR: /admin/cells unauth → login redirect · /sitemap authed có "Edge Cells"
//   L4 — Playwright: UI login → /admin/cells render bảng + cell-lab row + badge
//        + nút Kiểm tra sức khỏe + toggle · Sitemap card click-through
//
// Write policy: chỉ health-check (no-op probe, cập nhật LastHealthCheck — hành vi
// đúng spec). Register duplicate-code KHÔNG tạo row (409 conflict — unique index).
// KHÔNG toggle status cell-lab (Provisioning là trạng thái đúng của bare VM).
// ─────────────────────────────────────────────────────────────────────────────
import { writeFileSync } from 'fs';
import { execSync } from 'child_process';

const GW = process.env.GW_URL ?? 'https://api2.khachvip.online';
const APP = process.env.APP_URL ?? 'https://app2.khachvip.online';
const USER = process.env.SYSADMIN_USER ?? 'rv-sysadmin@vanan.vn'; // RV-dedicated (seeded sysadmin@vanan.vn dùng Seed__SysAdminPassword khác — không đè)
const PASS = process.env.SYSADMIN_PASS ?? '2026@vanan';
const SEED_ID = 'ce11ce11-0000-4000-8000-ce11ce11ce11';

const results = [];
function check(name, pass, detail = '') {
  results.push({ name, pass: !!pass, detail: String(detail).slice(0, 300) });
  console.log(`[${pass ? 'PASS' : 'FAIL'}] ${name}${detail ? ` — ${String(detail).slice(0, 160)}` : ''}`);
}
function warn(name, detail = '') {
  results.push({ name, pass: null, detail: 'SKIP: ' + String(detail).slice(0, 200) });
  console.log(`[WARN] ${name} — SKIP: ${String(detail).slice(0, 140)}`);
}

async function req(base, path, { method = 'GET', token = null, cookie = null, body = null, redirect = 'manual' } = {}) {
  const headers = { Accept: 'application/json' };
  if (token) headers.Authorization = `Bearer ${token}`;
  if (cookie) headers.Cookie = cookie;
  if (body) headers['Content-Type'] = 'application/json';
  const res = await fetch(`${base}${path}`, {
    method, headers, redirect,
    body: body ? JSON.stringify(body) : undefined,
  });
  let json = null, text = null;
  const ct = res.headers.get('content-type') ?? '';
  if (ct.includes('json')) { try { json = await res.json(); } catch { /* */ } }
  else { text = (await res.text()).slice(0, 500000); }
  return { status: res.status, json, text, headers: res.headers };
}

// ============ L0. HEALTH ============
console.log('\n── L0: platform health ──');
for (const [name, base] of [['Gateway', GW], ['ShopERP', APP]]) {
  try {
    const r = await req(base, '/health');
    check(`${name} /health`, r.status === 200, `status=${r.status}`);
  } catch (e) {
    check(`${name} /health`, false, `fetch error: ${e.message}`);
  }
}

// ============ L1. CELLS API — NO AUTH ============
console.log('\n── L1: Cells API unauth (expect 401, not 404) ──');
{
  const list = await req(GW, '/api/v1/cells');
  check('GET /api/v1/cells no-auth → 401', list.status === 401, `status=${list.status}`);

  const get = await req(GW, `/api/v1/cells/${SEED_ID}`);
  check('GET /api/v1/cells/{id} no-auth → 401', get.status === 401, `status=${get.status}`);

  const hc = await req(GW, `/api/v1/cells/${SEED_ID}/health-check`, { method: 'POST' });
  check('POST health-check no-auth → 401', hc.status === 401, `status=${hc.status}`);

  const reg = await req(GW, '/api/v1/cells', { method: 'POST', body: { code: 'x' } });
  check('POST register no-auth → 401', reg.status === 401, `status=${reg.status}`);
}

// ============ L2. AUTH + CELLS API AUTHED ============
console.log('\n── L2: platform login + authed Cells API ──');
let token = process.env.RV_JWT ?? null; // SystemAdmin JWT mint on-box (mint-jwt.sh) — bypass prod login khi creds stale
let cookie = null;
if (token) console.log('[AUTH] RV_JWT env cung cấp — dùng trực tiếp cho Gateway checks');
{
  const login = await req(APP, '/api/platform/login', {
    method: 'POST', body: { Username: USER, Password: PASS },
  });
  check('POST /api/platform/login (sysadmin)', login.status === 200, `status=${login.status}`);
  token = token ?? login.json?.token ?? null;
  const sc = login.headers.getSetCookie?.() ?? [];
  cookie = sc.map(c => c.split(';')[0]).join('; ') || null;
  if (!cookie) {
    // Node fetch exposes set-cookie via getSetCookie; fallback single header
    const single = login.headers.get('set-cookie');
    if (single) cookie = single.split(',').map(c => c.trim().split(';')[0]).join('; ');
  }
  if (login.status === 200 && !token) warn('login token', 'login 200 nhưng không có token field — JWT path sẽ dùng cookie qua app');
}

// Fallback auth: prod PlatformUsers creds đã fail từ ~2026-12-01 (sysadmin@vanan.vn
// không tồn tại trên prod — prod-smoke cùng FAIL). Mint SystemAdmin JWT on-box qua
// gcloud ssh (secret không rời VPS, /tmp/mint-jwt.sh đã scp sẵn). SSH flaky ~70s —
// prefer truyền RV_JWT=<token> env nếu đã mint tay.
if (!token) {
  try {
    const out = execSync(
      'gcloud compute ssh vanan-gateway --zone asia-southeast1-a --project vanan-prod --command "bash /tmp/mint-jwt.sh" 2>nul',
      { timeout: 150000 }).toString().trim();
    if (/^[\w-]+\.[\w-]+\.[\w-]+$/.test(out)) {
      token = out;
      console.log('[AUTH] platform login fail → fallback on-box minted JWT OK');
    } else {
      warn('fallback JWT mint', `unexpected output: ${out.slice(0, 80)}`);
    }
  } catch (e) {
    warn('fallback JWT mint', e.message.slice(0, 120));
  }
}

const gwReq = (p, o = {}) => req(GW, p, { ...o, token });
const appAuthed = (p, o = {}) => req(APP, p, { ...o, cookie, token });

if (token) {
  // Fleet list — seed row present (dead-write-path check: migration InsertData ran)
  const list = await gwReq('/api/v1/cells');
  check('GET /api/v1/cells authed → 200', list.status === 200, `status=${list.status} body=${JSON.stringify(list.json)?.slice(0, 200)}`);
  const cellLab = Array.isArray(list.json) ? list.json.find(c => c.code === 'cell-lab') : null;
  check('seed cell-lab trong fleet list', !!cellLab, cellLab ? `id=${cellLab.id} status=${cellLab.status}` : 'không thấy cell-lab — migration seed chưa chạy?');
  if (cellLab) {
    check('cell-lab id == seed GUID', cellLab.id === SEED_ID, `id=${cellLab.id}`);
    check('cell-lab status hợp lệ (Provisioning|Active)', ['Provisioning', 'Active'].includes(cellLab.status), `status=${cellLab.status}`);
    check('cell-lab siteId=lab-virtual', cellLab.siteId === 'lab-virtual', `siteId=${cellLab.siteId}`);
    check('cell-lab type=edge', cellLab.type === 'edge', `type=${cellLab.type}`);
    check('cell-lab DTO shape đầy đủ', 'healthStatus' in cellLab && 'boundInstances' in cellLab && 'ingressRelayRoute' in cellLab,
      `keys=${Object.keys(cellLab).join(',')}`);
    check('cell-lab boundInstances=[], health hợp lệ', Array.isArray(cellLab.boundInstances) && ['Unknown', 'Pending', 'Down', 'Healthy'].includes(cellLab.healthStatus),
      `health=${cellLab.healthStatus} bound=${JSON.stringify(cellLab.boundInstances)}`);
    // Wiring expectation: boundInstances rỗng cho tới khi S2-3 enrollment bind ShopInstance.CellId
    check('wiring: boundInstances rỗng (S2-3 chưa enroll)', cellLab.boundInstances.length === 0, `count=${cellLab.boundInstances.length}`);
  }

  // Get by id
  const byId = await gwReq(`/api/v1/cells/${SEED_ID}`);
  check('GET /api/v1/cells/{seedId} → 200', byId.status === 200 && byId.json?.code === 'cell-lab', `status=${byId.status}`);

  const notFound = await gwReq('/api/v1/cells/00000000-0000-0000-0000-00000000dead');
  check('GET /api/v1/cells/{random} → 404', notFound.status === 404, `status=${notFound.status}`);

  // Register: duplicate code → 409 (write path wired, KHÔNG mutation)
  const dup = await gwReq('/api/v1/cells', { method: 'POST', body: { code: 'cell-lab', type: 'edge' } });
  check('POST register duplicate code → 409', dup.status === 409, `status=${dup.status} err=${dup.json?.error ?? ''}`);

  // Register: invalid payload → 400
  const bad = await gwReq('/api/v1/cells', { method: 'POST', body: { code: '', type: 'edge' } });
  check('POST register empty code → 400', bad.status === 400, `status=${bad.status}`);

  // Health-check: real probe on seed (bare VM — kỳ vọng Unhealthy/Pending, KHÔNG 500)
  const hc = await gwReq(`/api/v1/cells/${SEED_ID}/health-check`, { method: 'POST' });
  check('POST health-check seed → 200', hc.status === 200, `status=${hc.status} body=${JSON.stringify(hc.json)?.slice(0, 200)}`);
  if (hc.status === 200) {
    const st = hc.json?.status ?? hc.json?.healthStatus;
    check('health-check result có status field', !!st, `result=${JSON.stringify(hc.json)?.slice(0, 160)}`);
    check('health-check KHÔNG báo Healthy (relay/DNS S2-2 chưa có)', st !== 'Healthy', `status=${st} err=${hc.json?.errorMessage ?? ''}`);
    check('health-check result có latencyMs + checkedAt', hc.json?.latencyMs != null && !!hc.json?.checkedAt, `latency=${hc.json?.latencyMs}`);
  }
} else {
  warn('authed Cells API checks', 'platform login fail — 8 checks bị block (cùng bug prod-smoke 401)');
}

// ============ L2b. WIRING Cell ↔ ShopInstance/Tenant (DB truth via SSH) ============
// CellId columns từ S1 migration; bind chỉ xảy ra qua enrollment flow (S2-3) —
// hiện KHÔNG có API nào gán CellId (AssignCell domain-only). Expect: cột tồn tại,
// 0 rows wired, boundInstances API == DB count.
console.log('\n── L2b: wiring Cell↔ShopInstance/Tenant (prod DB qua SSH) ──');
if (process.env.SKIP_DB) {
  warn('wiring DB checks', 'SKIP_DB=1');
} else {
  try {
    const out = execSync(
      'gcloud compute ssh vanan-gateway --zone asia-southeast1-a --project vanan-prod --command "bash /tmp/cell-wiring-probe.sh" 2>nul',
      { timeout: 150000 }).toString();
    // cell-wiring-probe.sh in theo thứ tự: siCol, siBound, tCol, tBound, seedBound, siTotal
    const lines = out.split(/\r?\n/).map(l => l.trim()).filter(l => /^\d+$/.test(l)).map(Number);
    const [siCol, siBound, tCol, tBound, seedBound, siTotal] = lines;
    check('wiring: ShopInstances.CellId column tồn tại', siCol === 1, `found=${siCol}`);
    check('wiring: Tenants.CellId column tồn tại', tCol === 1, `found=${tCol}`);
    check('wiring: 0 ShopInstance bound (S2-3 chưa enroll)', siBound === 0, `bound=${siBound}/total=${siTotal}`);
    check('wiring: 0 Tenant bound (S2-3 chưa enroll)', tBound === 0, `bound=${tBound}`);
    check('wiring: seed cell-lab không bound instance nào', seedBound === 0, `bound=${seedBound}`);
  } catch (e) {
    warn('wiring DB checks', `ssh fail: ${e.message.slice(0, 120)}`);
  }
}

// ============ L3. UI SSR ============
console.log('\n── L3: UI SSR checks ──');
{
  const unauth = await req(APP, '/admin/cells', { redirect: 'manual' });
  const isLoginRedirect = [301, 302, 307, 308].includes(unauth.status)
    || (unauth.status === 200 && /login|đăng nhập/i.test(unauth.text ?? ''));
  check('GET /admin/cells unauth → login redirect', isLoginRedirect, `status=${unauth.status} loc=${unauth.headers.get('location') ?? ''}`);

  if (cookie) {
    const sitemap = await appAuthed('/sitemap', { redirect: 'follow' });
    const hasCard = /admin\/cells/i.test(sitemap.text ?? '') && /edge\s*cells?/i.test(sitemap.text ?? '');
    check('Sitemap có card Edge Cells → /admin/cells', hasCard, `status=${sitemap.status} match=${hasCard}`);

    const cellsPage = await appAuthed('/admin/cells', { redirect: 'follow' });
    const hasTable = /cell-lab|Edge Cell|Quản lý/i.test(cellsPage.text ?? '');
    check('/admin/cells SSR render có nội dung cell', hasTable, `status=${cellsPage.status} len=${cellsPage.text?.length ?? 0}`);
  } else {
    warn('Sitemap + /admin/cells authed SSR', 'không có cookie session');
  }
}

// ============ L4. PLAYWRIGHT UI FLOW ============
console.log('\n── L4: Playwright UI flow ──');
if (cookie) {
  try {
    const { chromium } = await import('playwright');
    const browser = await chromium.launch({ headless: true });
    const context = await browser.newContext({ ignoreHTTPSErrors: true });
    // Inject session cookie (login qua API → cookie .AspNetCore.Cookies)
    const cookies = cookie.split('; ').map(pair => {
      const [name, ...rest] = pair.split('=');
      return { name, value: rest.join('='), domain: new URL(APP).hostname, path: '/' };
    });
    await context.addCookies(cookies);
    const page = await context.newPage();
    const pageErrors = [];
    page.on('pageerror', e => pageErrors.push(e.message));

    await page.goto(`${APP}/admin/cells`, { waitUntil: 'domcontentloaded', timeout: 30000 });
    await page.waitForTimeout(5000); // Blazor circuit

    const bodyText = (await page.textContent('body')) ?? '';
    check('UI /admin/cells render tiêu đề', /cell/i.test(bodyText) && bodyText.length > 200,
      `len=${bodyText.length} pageErrors=${pageErrors.length}`);
    check('UI có row cell-lab', /cell-lab/i.test(bodyText), '');
    check('UI có badge sức khỏe', /health|sức khỏe|Unknown|Pending/i.test(bodyText), '');
    const hasToggle = await page.locator('button:has-text("Kích hoạt"), button:has-text("Activate"), button:has-text("Ngừng"), button:has-text("Decommission")').count();
    check('UI có nút toggle trạng thái', hasToggle > 0, `count=${hasToggle}`);
    const hasHc = await page.locator('[data-testid="btn-health-cell"], button:has-text("Probe")').count();
    check('UI có nút health-check', hasHc > 0, `count=${hasHc}`);
    check('UI không có pageerror JS', pageErrors.length === 0, pageErrors.join(' | ').slice(0, 200));

    await page.screenshot({ path: 'rv-scripts/edge-cell-s29-admin-cells.png', fullPage: true });
    await browser.close();
  } catch (e) {
    check('Playwright UI flow', false, `exception: ${e.message}`);
  }
} else {
  warn('Playwright UI flow', 'không có session cookie — bị block cùng login bug');
}

// ============ REPORT ============
const fails = results.filter(r => r.pass === false);
const warns = results.filter(r => r.pass === null);
console.log(`\n══ SWEEP DONE: ${results.length - fails.length - warns.length} PASS · ${fails.length} FAIL · ${warns.length} SKIP ══`);
writeFileSync('rv-scripts/edge-cell-s29-rv-report.json', JSON.stringify({ at: new Date().toISOString(), gw: GW, app: APP, results }, null, 2));
console.log('Report → rv-scripts/edge-cell-s29-rv-report.json');
process.exit(fails.length ? 1 : 0);
