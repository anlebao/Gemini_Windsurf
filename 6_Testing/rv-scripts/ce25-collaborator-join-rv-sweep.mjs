#!/usr/bin/env node
// ─────────────────────────────────────────────────────────────────────────────
// RV SWEEP — CE-2.5 Self-Service Collaborator Activation — PRODUCTION
// Quét TOÀN BỘ join-request API surface + UI render trong 1 lần chạy,
// thu tất cả FAIL vào report. KHÔNG fix case-by-case.
//
// Layer 1: API auth/negative checks (không cần token)
// Layer 2: static assets — deployed WASM chứa markers mới
// Layer 3: authenticated API — cần dev-token window (env tokens)
// Layer 4: Playwright runtime — /profile render sections với token thật
//
// Chạy:  node 6_Testing/rv-scripts/ce25-collaborator-join-rv-sweep.mjs
// Env:
//   GW_URL              default https://api2.khachvip.online
//   KL_URL              default https://commienphi.timlathay.com
//   RV_TENANT_ID        default a5b6c7d8-1234-5678-9abc-def012345678 (commienphi)
//   RV_CUSTOMER_TOKEN   X-Customer-Token của test customer (dev-token minted)
//   RV_OWNER_TOKEN      X-Customer-Token của owner test (OwnerCustomerId đã set)
//   SKIP_UI=1           bỏ layer 4 (no playwright)
// Report: rv-scripts/ce25-collaborator-join-report.json
// ─────────────────────────────────────────────────────────────────────────────
import { readFileSync, writeFileSync } from 'fs';
import { join, dirname } from 'path';
import { fileURLToPath } from 'url';

const __dirname = dirname(fileURLToPath(import.meta.url));

const GW = process.env.GW_URL ?? 'https://api2.khachvip.online';
const KL = process.env.KL_URL ?? 'https://commienphi.timlathay.com';
const TID = process.env.RV_TENANT_ID ?? 'a5b6c7d8-1234-5678-9abc-def012345678';
const CUST_TOK = process.env.RV_CUSTOMER_TOKEN ?? '';
const OWNER_TOK = process.env.RV_OWNER_TOKEN ?? '';
const SKIP_UI = process.env.SKIP_UI === '1';
const BAD_TOK = 'rv-invalid-token-00000000';

const results = [];
const failures = [];
function check(name, ok, detail = '') {
  results.push({ name, ok: !!ok, detail });
  console.log(`  [${ok ? 'PASS' : 'FAIL'}] ${name}${detail ? ` — ${String(detail).slice(0, 240)}` : ''}`);
  if (!ok) failures.push({ name, detail });
}

async function api(method, path, { token, body, headers = {} } = {}) {
  const h = { 'Content-Type': 'application/json', ...headers };
  if (token !== undefined && token !== null) h['X-Customer-Token'] = token;
  const res = await fetch(`${GW}${path}`, {
    method, headers: h,
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  let data = null;
  try { data = await res.json(); } catch { /* non-json */ }
  return { status: res.status, data };
}
const j = (d) => (d === null || d === undefined ? '' : JSON.stringify(d)).slice(0, 300);

// ═══════════════════════════════ LAYER 1 — API ═══════════════════════════════
console.log('\n── LAYER 1: API auth + negative checks ──');
{
  const J = '/api/collaborator/join-requests';
  let r = await api('POST', J, { body: { targetTenantId: TID, desiredRole: 'Shipper' } });
  check('L1 POST submit no token → 401', r.status === 401, `status=${r.status}`);

  r = await api('POST', J, { token: BAD_TOK, body: { targetTenantId: TID, desiredRole: 'Shipper' } });
  check('L1 POST submit bad token → 401', r.status === 401, `status=${r.status}`);

  r = await api('GET', `${J}/my`);
  check('L1 GET my no token → 401', r.status === 401, `status=${r.status}`);

  r = await api('GET', `${J}/pending/${TID}`);
  check('L1 GET pending no token → 401', r.status === 401, `status=${r.status}`);

  r = await api('POST', `${J}/approve/${crypto.randomUUID()}`);
  check('L1 POST approve no token → 401', r.status === 401, `status=${r.status}`);

  r = await api('POST', `${J}/reject/${crypto.randomUUID()}`, { body: { reason: 'x' } });
  check('L1 POST reject no token → 401', r.status === 401, `status=${r.status}`);

  // Security gate: dev-token must never mint without the secret —
  // 404 when disabled (normal prod), 401 when an RV window is open.
  r = await api('POST', '/api/customer-identity/dev-token', { body: { phoneNumber: '+84900000000' } });
  check('L1 dev-token no secret → 404/401 (never 200)', r.status === 404 || r.status === 401, `status=${r.status}`);

  r = await api('POST', '/api/customer-identity/dev-token',
    { headers: { 'X-Dev-Secret': 'wrong-secret' }, body: { phoneNumber: '+84900000000' } });
  check('L1 dev-token wrong secret → 401/404', r.status === 401 || r.status === 404, `status=${r.status}`);

  // Existing verification status endpoint still guarded.
  r = await api('GET', '/api/collaborator-verification/status');
  check('L1 verification status no token → 401', r.status === 401, `status=${r.status}`);
}

// ════════════════════════ LAYER 2 — STATIC ASSETS ════════════════════════════
console.log('\n── LAYER 2: deployed WASM markers ──');
{
  try {
    const page = await fetch(`${KL}/profile`);
    const html = await page.text();
    check('L2 /profile serves shell', page.ok && html.includes('blazor.webassembly'),
      `status=${page.status}`);

    const boot = await fetch(`${KL}/_framework/blazor.boot.json`);
    const bootJson = await boot.json();
    const assemblies = bootJson.resources?.assembly ?? {};
    const appDll = Object.keys(assemblies).find(n => n.includes('KhachLink') && (n.endsWith('.dll') || n.endsWith('.wasm')));
    check('L2 KhachLink.dll in boot.json', !!appDll, `dll=${appDll ?? 'none'}`);

    if (appDll) {
      const dllRes = await fetch(`${KL}/_framework/${appDll}`);
      const buf = Buffer.from(await dllRes.arrayBuffer());
      check('L2 DLL fetched', dllRes.ok && buf.length > 100000, `${(buf.length / 1e6).toFixed(1)}MB`);
      for (const marker of ['my-joins-section', 'join-submit', 'owner-joins-section', 'my-apps-section']) {
        // .NET string literals are UTF-16LE in the #US heap — search utf16le bytes.
        const hit = buf.includes(Buffer.from(marker, 'utf16le'));
        check(`L2 WASM contains "${marker}"`, hit,
          hit ? 'found' : 'STALE DLL — section strings absent');
      }
    }
  } catch (e) {
    check('L2 static asset probe', false, String(e).slice(0, 200));
  }
}

// ═══════════════════ LAYER 3 — AUTHENTICATED API (window) ════════════════════
console.log('\n── LAYER 3: authenticated flow ──');
let submittedId = null;
let rejectedId = null;
if (!CUST_TOK || !OWNER_TOK) {
  console.log('  [SKIP] RV_CUSTOMER_TOKEN / RV_OWNER_TOKEN not set — open dev-token window first');
} else {
  const J = '/api/collaborator/join-requests';
  // 3a. Happy submit
  let r = await api('POST', J, {
    token: CUST_TOK,
    body: { targetTenantId: TID, desiredRole: 'Shipper', note: 'RV sweep CE-2.5 approve' },
  });
  check('L3 submit join request → 200', r.status === 200, `status=${r.status} ${j(r.data)}`);
  submittedId = r.data?.id ?? r.data?.requestId ?? null;
  check('L3 submit returns id + Submitted status',
    !!submittedId && /submitted/i.test(r.data?.status ?? ''),
    `id=${submittedId} status=${r.data?.status}`);

  // 3b. Duplicate guard (unique index / service check)
  r = await api('POST', J, {
    token: CUST_TOK,
    body: { targetTenantId: TID, desiredRole: 'Shipper', note: 'dup' },
  });
  check('L3 duplicate submit → 4xx (not 500, no dup row)',
    r.status === 400 || r.status === 409 || r.status === 422,
    `status=${r.status} ${j(r.data)}`);

  // 3c. Second request for REJECT path (Salesman — different role, not a dup)
  r = await api('POST', J, {
    token: CUST_TOK,
    body: { targetTenantId: TID, desiredRole: 'Salesman', note: 'RV sweep CE-2.5 reject' },
  });
  rejectedId = r.data?.id ?? r.data?.requestId ?? null;
  check('L3 submit second (Salesman) → 200', r.status === 200 && !!rejectedId,
    `status=${r.status} id=${rejectedId}`);

  // 3d. my list
  r = await api('GET', `${J}/my`, { token: CUST_TOK });
  const mine = Array.isArray(r.data) ? r.data : (r.data?.items ?? []);
  check('L3 GET my → 200 + >=2 items', r.status === 200 && mine.length >= 2,
    `status=${r.status} count=${mine.length}`);
  const mineHasNew = mine.some(x => (x.id ?? x.requestId) === submittedId);
  check('L3 my contains submitted request', mineHasNew, `ids=${mine.map(x => x.id ?? x.requestId).join(',')}`);

  // 3e. IDOR: customer (non-owner) cannot read pending
  r = await api('GET', `${J}/pending/${TID}`, { token: CUST_TOK });
  check('L3 pending as non-owner → 403', r.status === 403, `status=${r.status}`);

  r = await api('POST', `${J}/approve/${submittedId}`, { token: CUST_TOK });
  check('L3 approve as non-owner → 403', r.status === 403, `status=${r.status}`);

  r = await api('POST', `${J}/reject/${submittedId}`, { token: CUST_TOK, body: { reason: 'idor' } });
  check('L3 reject as non-owner → 403', r.status === 403, `status=${r.status}`);

  // 3f. Owner pending list
  r = await api('GET', `${J}/pending/${TID}`, { token: OWNER_TOK });
  const pending = Array.isArray(r.data) ? r.data : (r.data?.items ?? []);
  check('L3 owner GET pending → 200 + contains new request',
    r.status === 200 && pending.some(x => (x.requestId ?? x.id) === submittedId),
    `status=${r.status} count=${pending.length}`);

  // 3g. Reject without reason → 400
  r = await api('POST', `${J}/reject/${rejectedId}`, { token: OWNER_TOK, body: { reason: '' } });
  check('L3 reject empty reason → 400', r.status === 400, `status=${r.status}`);

  // 3h. Reject with reason → 200 + status persisted
  r = await api('POST', `${J}/reject/${rejectedId}`, { token: OWNER_TOK, body: { reason: 'RV reject' } });
  check('L3 owner reject → 200 + Rejected', r.status === 200 && /rejected/i.test(r.data?.status ?? ''),
    `status=${r.status} ${j(r.data)}`);

  // 3i. Approve → 200 + Approved + persists on reload
  r = await api('POST', `${J}/approve/${submittedId}`, { token: OWNER_TOK });
  check('L3 owner approve → 200 + Approved', r.status === 200 && /approved/i.test(r.data?.status ?? ''),
    `status=${r.status} ${j(r.data)}`);

  r = await api('GET', `${J}/my`, { token: CUST_TOK });
  const mine2 = Array.isArray(r.data) ? r.data : (r.data?.items ?? []);
  const approved = mine2.find(x => (x.id ?? x.requestId) === submittedId);
  const rejected = mine2.find(x => (x.id ?? x.requestId) === rejectedId);
  check('L3 approved persisted on reload', /approved/i.test(approved?.status ?? ''),
    `status=${approved?.status}`);
  check('L3 rejected persisted + reason kept',
    /rejected/i.test(rejected?.status ?? '') && !!rejected?.rejectionReason,
    `status=${rejected?.status} reason=${rejected?.rejectionReason}`);

  // 3j. Role activation: approve → CommunityRoles row → /api/community/role reflects it
  r = await api('GET', '/api/community/role', { token: CUST_TOK });
  check('L3 community/role shows Shipper active after approve',
    r.status === 200 && r.data?.isShipper === true,
    `status=${r.status} ${j(r.data)}`);

  // 3k. Double-approve guard
  r = await api('POST', `${J}/approve/${submittedId}`, { token: OWNER_TOK });
  check('L3 re-approve approved request → 4xx (not 500)',
    (r.status === 400 || r.status === 404 || r.status === 409 || r.status === 422),
    `status=${r.status}`);
}

// ════════════════════════ LAYER 4 — UI RUNTIME ═══════════════════════════════
console.log('\n── LAYER 4: Playwright UI render ──');
if (SKIP_UI || !CUST_TOK || !OWNER_TOK) {
  console.log(`  [SKIP] ${SKIP_UI ? 'SKIP_UI=1' : 'tokens missing'}`);
} else {
  try {
    const { chromium } = await import('playwright');
    const browser = await chromium.launch({ headless: true });
    const newPage = (token) => browser.newPage().then(async (p) => {
      if (token) await p.addInitScript(
        (t) => localStorage.setItem('customer_token', t), token);
      return p;
    });
    // Track failed HTTP responses (URL + status) so console-error noise maps to endpoints.
    const failedReqs = (p) => {
      const errs = [];
      p.on('response', r => { if (r.status() >= 400) errs.push(`${r.status()} ${r.url()}`); });
      p.on('pageerror', e => errs.push(`pageerror: ${e}`));
      return errs;
    };
    const isBenign = (e) => /Failed to load resource.*status of (401|403)/.test(e)
      || /(401|403).*join-requests\/pending/.test(e)
      || /favicon/.test(e);
    const consoleErrs = (p) => {
      const errs = [];
      p.on('console', m => { if (m.type() === 'error') errs.push(m.text()); });
      p.on('pageerror', e => errs.push(String(e)));
      return errs;
    };

    // 4a. Guest: no sections, no crash
    {
      const p = await newPage(null);
      const errs = consoleErrs(p);
      await p.goto(`${KL}/profile`, { waitUntil: 'networkidle', timeout: 60000 });
      await p.waitForTimeout(3500);
      const guestMy = await p.locator('[data-testid="my-joins-section"]').count();
      const guestOwner = await p.locator('[data-testid="owner-joins-section"]').count();
      check('L4 guest: my-joins-section hidden', guestMy === 0, `count=${guestMy}`);
      check('L4 guest: owner-joins-section hidden', guestOwner === 0, `count=${guestOwner}`);
      check('L4 guest: profile rendered without fatal',
        await p.locator('body').count() === 1,
        `consoleErrs=${errs.slice(0, 2).join(' | ') || 'none'}`);
      await p.close();
    }

    // 4b. Customer: submit section + own requests rendered
    {
      const p = await newPage(CUST_TOK);
      const errs = consoleErrs(p);
      await p.goto(`${KL}/profile`, { waitUntil: 'networkidle', timeout: 60000 });
      await p.waitForTimeout(5000);
      check('L4 customer: my-joins-section rendered',
        await p.locator('[data-testid="my-joins-section"]').count() === 1);
      check('L4 customer: existing request rows rendered',
        await p.locator(`[data-testid="my-join-${submittedId}"]`).count() === 1,
        `my-join-${submittedId}`);
      const hasForm = await p.locator('[data-testid="join-form"], [data-testid="join-open-form"]').count();
      check('L4 customer: submit entry point present (form or open-btn)', hasForm >= 1, `count=${hasForm}`);
      const fatal = errs.filter(e => !isBenign(e));
      check('L4 customer: no JS fatal errors', fatal.length === 0, fatal.slice(0, 3).join(' | ') || 'none');
      await p.close();
    }

    // 4c. Owner: submit a FRESH request first (L3 already resolved the others —
    //     the section only renders while pending > 0), then the owner page must
    //     show section + row + approve/reject buttons.
    {
      const r = await api('POST', '/api/collaborator/join-requests', {
        token: CUST_TOK,
        body: { targetTenantId: TID, desiredRole: 'Shipper', note: 'RV sweep CE-2.5 UI pending row' },
      });
      const uiReqId = r.data?.id ?? r.data?.requestId;
      check('L4 owner: fresh pending request for UI', r.status === 200 && !!uiReqId,
        `status=${r.status}`);

      const p = await newPage(OWNER_TOK);
      const errs = consoleErrs(p);
      const reqs = failedReqs(p);
      await p.goto(`${KL}/profile`, { waitUntil: 'networkidle', timeout: 60000 });
      await p.waitForTimeout(5000);
      check('L4 owner: owner-joins-section rendered',
        await p.locator('[data-testid="owner-joins-section"]').count() === 1,
        `failedReqs=${reqs.slice(0, 3).join(' | ') || 'none'}`);
      check('L4 owner: title shows count',
        await p.locator('[data-testid="owner-joins-title"]').count() === 1);
      check('L4 owner: pending row rendered',
        await p.locator(`[data-testid="owner-join-${uiReqId}"]`).count() === 1,
        `owner-join-${uiReqId}`);
      check('L4 owner: approve + reject buttons actionable',
        await p.locator(`[data-testid="approve-${uiReqId}"]`).count() === 1
          && await p.locator(`[data-testid="reject-toggle-${uiReqId}"]`).count() === 1);
      const fatal = errs.filter(e => !isBenign(e));
      check('L4 owner: no JS fatal errors', fatal.length === 0, fatal.slice(0, 3).join(' | ') || 'none');
      await p.close();
    }

    await browser.close();
  } catch (e) {
    check('L4 playwright layer', false, String(e).slice(0, 300));
  }
}

// ═══════════════════════════════ REPORT ══════════════════════════════════════
const passed = results.filter(r => r.ok).length;
const report = {
  feature: 'CE-2.5 collaborator join requests',
  at: new Date().toISOString(),
  gw: GW, kl: KL, tenantId: TID,
  passed, failed: failures.length, results,
};
writeFileSync(join(__dirname, 'ce25-collaborator-join-report.json'), JSON.stringify(report, null, 2));
console.log(`\n═══ SWEEP DONE: ${passed}/${results.length} PASS, ${failures.length} FAIL ═══`);
if (failures.length) {
  console.log('FAILURES:');
  for (const f0 of failures) console.log(`  ✗ ${f0.name} — ${String(f0.detail).slice(0, 200)}`);
  process.exit(1);
}
