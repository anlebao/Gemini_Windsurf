#!/usr/bin/env node
// ─────────────────────────────────────────────────────────────────────────────
// RV SWEEP — CEE WAVE (CE-1.1 → CE-2.3 cooperative economic engine) — PRODUCTION
// Sweep-first: chạy 1 lần thu TOÀN BỘ FAIL, phân tích theo nhóm root cause.
//
// Surface mới deploy (merge bbb08c52):
//   Gateway: api/admin/htx/* (capital, governance, membership/lookup, resolutions,
//            classification, patronage, fund) + api/member/{id}/statement|transactions
//   ShopERP: /admin/htx/{capital,governance,resolutions,classification,fund} + /admin/patronage
//   KhachLink WASM: /coop/statement + MyCoopSection (Profile) + module card portal
//   PG: 4 migrations (CoopCapitalGovernance, CoopDistributionResolution,
//       TransactionClassification, HtxCommonFund) — auto-migrate khi Gateway boot.
//
// Chạy:  node cee-wave-rv-sweep.mjs
// Env:   CEE_GW  (default https://api2.khachvip.online)
//        CEE_APP (default https://app2.khachvip.online — ShopERP, platform login)
//        CEE_KL  (default https://vanan.timlathay.com — KhachLink domain)
//        CEE_HTX (default https://hoptacxa.timlathay.com — portal HTX, chứa
//                 module card "Quyền lợi thành viên" + /coop/statement)
//        CEE_USER / CEE_PASS — REQUIRED: sysadmin creds (KHÔNG hardcode, truyền
//                 qua env; script không echo giá trị)
//        CEE_HOST_MAP (optional: "app2.khachvip.online=IP,api2..." cho direct-VPS test)
// ─────────────────────────────────────────────────────────────────────────────
import fs from 'node:fs';

const GW = process.env.CEE_GW ?? 'https://api2.khachvip.online';
const APP = process.env.CEE_APP ?? 'https://app2.khachvip.online';
const KL = process.env.CEE_KL ?? 'https://vanan.timlathay.com';
const HTX_PORTAL = process.env.CEE_HTX ?? 'https://hoptacxa.timlathay.com';
const USER = process.env.CEE_USER ?? '';
const PASS = process.env.CEE_PASS ?? '';

const results = [];
const check = (name, pass, detail = '') => {
  results.push({ name, pass: !!pass });
  console.log(`[${pass ? 'PASS' : 'FAIL'}] ${name}${detail ? ` — ${String(detail).slice(0, 220)}` : ''}`);
};
const info = (name, detail = '') =>
  console.log(`[INFO] ${name}${detail ? ` — ${String(detail).slice(0, 220)}` : ''}`);

async function http(method, url, { bearer = null, token = null, headers = {}, body } = {}) {
  const h = { ...headers };
  if (bearer) h['Authorization'] = `Bearer ${bearer}`;
  if (token) h['X-Customer-Token'] = token;
  if (body !== undefined) h['Content-Type'] = 'application/json';
  const res = await fetch(url, {
    method, headers: h, redirect: 'manual',           // Pattern #38: không follow 302→login
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  let json = null, text = '';
  try { text = await res.text(); json = JSON.parse(text); } catch { /* html/empty */ }
  return { status: res.status, json, text, headers: res.headers };
}

async function main() {
  console.log(`CEE wave sweep → GW=${GW} APP=${APP} KL=${KL} HTX=${HTX_PORTAL}`);

  // ── L0: health ────────────────────────────────────────────────────────────
  try {
    const h = await http('GET', `${GW}/health`);
    check('L0 gateway /health', h.status === 200, `status=${h.status}`);
  } catch (e) { check('L0 gateway /health', false, e.message); }
  try {
    const hd = await http('GET', `${GW}/health/detail`);
    check('L0 gateway /health/detail (DB reachable)', hd.status === 200, `status=${hd.status}`);
  } catch (e) { check('L0 gateway /health/detail', false, e.message); }

  // ── L1a: auth negatives — admin endpoints phải 401/302 chứ KHÔNG 404 ───────
  // 404 = route chưa deploy (build cũ). 401/302 = endpoint tồn tại + auth chặn đúng.
  const tidProbe = '00000000-0000-4000-8000-000000000001';
  const adminPaths = [
    ['capital', `/api/admin/htx/capital?htxTenantId=${tidProbe}`],
    ['capital/summary', `/api/admin/htx/capital/summary?htxTenantId=${tidProbe}`],
    ['governance/terms', `/api/admin/htx/governance/terms?htxTenantId=${tidProbe}`],
    ['governance/positions', `/api/admin/htx/governance/positions?htxTenantId=${tidProbe}`],
    ['membership/lookup', `/api/admin/htx/membership/lookup?htxTenantId=${tidProbe}&at=2026-12-01`],
    ['resolutions', `/api/admin/htx/resolutions?htxTenantId=${tidProbe}`],
    ['resolutions/config', `/api/admin/htx/resolutions/config?htxTenantId=${tidProbe}`],
    ['classification', `/api/admin/htx/classification?htxTenantId=${tidProbe}`],
    ['classification/reconcile', `/api/admin/htx/classification/reconcile?htxTenantId=${tidProbe}`],
    ['patronage', `/api/admin/htx/patronage?htxTenantId=${tidProbe}`],
    ['fund', `/api/admin/htx/fund?htxTenantId=${tidProbe}`],
    // CE-3.1/3.2 + A1 (deploy 54a73737)
    ['revenue-cost report', `/api/admin/htx/revenue-cost?htxTenantId=${tidProbe}&period=2026-Q4`],
    ['distributions list', `/api/admin/htx/distributions?htxTenantId=${tidProbe}`],
    ['tncn report', `/api/admin/tncn-withholding/report?tenantId=${tidProbe}&from=2026-01-01&to=2026-12-31`],
    ['tncn config', `/api/admin/tncn-withholding/config?tenantId=${tidProbe}`],
    // A2: compliance obligation checklist + evaluate
    ['a2 checklist', `/api/admin/compliance/invoice-obligations?tenantId=${tidProbe}&from=2026-01-01&to=2026-12-31`],
    ['a2 evaluate', `/api/admin/compliance/invoice-obligations/evaluate?flow=1&tenantId=${tidProbe}`],
  ];
  for (const [label, path] of adminPaths) {
    const r = await http('GET', `${GW}${path}`);
    check(`L1 admin ${label} no-auth ≠404`, r.status !== 404, `status=${r.status}`);
    check(`L1 admin ${label} no-auth chặn (401/302/403)`, [401, 302, 403].includes(r.status), `status=${r.status}`);
  }

  // POST endpoints CE-3.2 — no-auth phải chặn (≠404 chứng minh route tồn tại)
  const runProbe = '00000000-0000-4000-8000-000000000009';
  for (const [label, path, body] of [
    ['dist generate', '/api/admin/htx/distributions/generate', { HtxTenantId: tidProbe, Period: 'x', PeriodFrom: '2026-01-01', PeriodTo: '2026-02-01' }],
    ['dist approve', `/api/admin/htx/distributions/${runProbe}/approve`, {}],
    ['dist voucher', `/api/admin/htx/distributions/${runProbe}/voucher`, {}],
    ['dist mark-paid', `/api/admin/htx/distributions/${runProbe}/mark-paid`, {}],
    ['revenue entry', '/api/admin/htx/revenue-entries', { HtxTenantId: tidProbe, Period: 'x', Source: 'Manual', Amount: 1 }],
    ['cost entry', '/api/admin/htx/cost-entries', { HtxTenantId: tidProbe, Period: 'x', Category: 'Other', Amount: 1 }],
    ['revenue collect', '/api/admin/htx/revenue-entries/collect', { HtxTenantId: tidProbe }],
  ]) {
    const r = await http('POST', `${GW}${path}`, { body });
    check(`L1 admin POST ${label} no-auth ≠404`, r.status !== 404, `status=${r.status}`);
    check(`L1 admin POST ${label} no-auth chặn`, [401, 302, 403].includes(r.status), `status=${r.status}`);
  }

  // A1 member-facing preview: X-Customer-Token pattern → 401
  const wp = await http('GET', `${GW}/api/community/wallet/withdrawal-preview?amount=5000000`);
  check('L1 withdrawal-preview no-token=401', wp.status === 401, `status=${wp.status}`);

  // member-facing: controller có [AllowAnonymous] + manual token check → 401 kèm error text riêng
  const mProbe = '00000000-0000-4000-8000-000000000002';
  for (const [label, path] of [
    ['statement', `/api/member/${mProbe}/statement`],
    ['transactions', `/api/member/${mProbe}/transactions`],
  ]) {
    const noTok = await http('GET', `${GW}${path}`);
    check(`L1 member ${label} no-token=401`, noTok.status === 401, `status=${noTok.status}`);
    check(`L1 member ${label} no-token error text`, /X-Customer-Token/i.test(noTok.text),
      `body=${noTok.text.slice(0, 120)}`);
    const badTok = await http('GET', `${GW}${path}`, { token: 'bad-token-xyz' });
    check(`L1 member ${label} bad-token=401`, badTok.status === 401, `status=${badTok.status}`);
  }

  // ── L1b: sysadmin JWT → happy path (200 chứng minh endpoint + migration) ────
  let jwt = null;
  if (!USER || !PASS) {
    info('L1b SKIP — thiếu env CEE_USER/CEE_PASS (không hardcode creds)');
    check('L1b creds via env', false, 'CEE_USER/CEE_PASS not set');
  }
  const login = USER && PASS
    ? await http('POST', `${APP}/api/platform/login`, { body: { Username: USER, Password: PASS } })
    : { status: 0, json: null };
  jwt = login.json?.token ?? login.json?.accessToken ?? null;
  if (USER && PASS) {
    check('L1b platform/login → JWT', login.status === 200 && !!jwt, `status=${login.status}`);
  }

  let htxTenantId = null;
  if (jwt) {
    // Tìm HTX tenant: paged list lọc type=="HTX" (enum serialize string)
    const paged = await http('GET', `${GW}/api/v1/tenants/paged?pageSize=200`, { bearer: jwt });
    if (paged.status === 200) {
      const items = paged.json?.items ?? paged.json?.Items ?? [];
      const htx = items.filter(t => (t.type ?? t.Type) === 'HTX');
      check('L1b tenants paged có ≥1 HTX', htx.length > 0, `found=${htx.length}`);
      if (htx.length > 0) {
        htxTenantId = htx[0].id ?? htx[0].Id;
        info('HTX tenant', `${htx[0].name ?? htx[0].Name} (${htxTenantId})`);
        for (const t of htx.slice(1)) info('HTX khác', `${t.name ?? t.Name} (${t.id ?? t.Id})`);
      }
    } else {
      check('L1b tenants paged 200', false, `status=${paged.status}`);
    }

    if (htxTenantId) {
      // Các endpoint này query bảng mới → 200 chứng minh migration đã apply trên PG prod.
      const happy = [
        ['capital list', `/api/admin/htx/capital?htxTenantId=${htxTenantId}`],
        ['capital summary', `/api/admin/htx/capital/summary?htxTenantId=${htxTenantId}`],
        ['governance terms', `/api/admin/htx/governance/terms?htxTenantId=${htxTenantId}`],
        ['governance positions', `/api/admin/htx/governance/positions?htxTenantId=${htxTenantId}`],
        ['resolutions list', `/api/admin/htx/resolutions?htxTenantId=${htxTenantId}`],
        ['resolutions config', `/api/admin/htx/resolutions/config?htxTenantId=${htxTenantId}`],
        ['classification', `/api/admin/htx/classification?htxTenantId=${htxTenantId}`],
        ['reconcile', `/api/admin/htx/classification/reconcile?htxTenantId=${htxTenantId}`],
        ['patronage', `/api/admin/htx/patronage?htxTenantId=${htxTenantId}`],
        ['fund report', `/api/admin/htx/fund?htxTenantId=${htxTenantId}`],
        // CE-3: query bảng mới → 200 chứng minh migration CoopDistributionEngine+Approval
        ['revenue-cost report', `/api/admin/htx/revenue-cost?htxTenantId=${htxTenantId}&period=2026-Q4`],
        ['distributions list', `/api/admin/htx/distributions?htxTenantId=${htxTenantId}`],
        ['tncn report', `/api/admin/tncn-withholding/report?tenantId=${htxTenantId}&from=2026-01-01&to=2026-12-31`],
        ['tncn config', `/api/admin/tncn-withholding/config?tenantId=${htxTenantId}`],
        // A2: checklist query nhiều bảng → 200 chứng minh service + DI chạy được
        ['a2 checklist', `/api/admin/compliance/invoice-obligations?tenantId=${htxTenantId}&from=2026-01-01&to=2026-12-31`],
        ['a2 evaluate', `/api/admin/compliance/invoice-obligations/evaluate?flow=4&tenantId=${htxTenantId}`],
      ];
      for (const [label, path] of happy) {
        const r = await http('GET', `${GW}${path}`, { bearer: jwt });
        check(`L1b ${label} →200`, r.status === 200,
          `status=${r.status} body=${r.text.slice(0, 140)}`);
      }

      // CE-3.2: approve/voucher/mark-paid trên runId giả → service query bảng có
      // cột mới rồi trả "not found" → 400 chứng minh cả route lẫn schema. 404=route
      // thiếu, 500=schema thiếu cột.
      for (const [label, action] of [['approve', 'approve'], ['voucher', 'voucher'], ['mark-paid', 'mark-paid']]) {
        const r = await http('POST', `${GW}/api/admin/htx/distributions/${runProbe}/${action}`,
          { bearer: jwt, body: {} });
        check(`L1b dist ${label} fake-run →400 not-found`, r.status === 400,
          `status=${r.status} body=${r.text.slice(0, 140)}`);
      }

      // membership/lookup point-in-time (at= now)
      const look = await http('GET',
        `${GW}/api/admin/htx/membership/lookup?htxTenantId=${htxTenantId}&at=${encodeURIComponent(new Date().toISOString())}`,
        { bearer: jwt });
      check('L1b membership/lookup →200', look.status === 200, `status=${look.status}`);
    }
  }

  // ── L2: WASM deploy markers (type names — UTF-8 #Strings, Pattern #13) ──────
  // KhachLink WASM phục vụ CẢ vanan.timlathay.com VÀ hoptacxa.timlathay.com
  // (cùng binary, khác instance config) → check markers trên cả hai domain.
  for (const [label, origin] of [['KL', KL], ['HTX-portal', HTX_PORTAL]]) {
    try {
      const wasm = await fetch(`${origin}/_framework/VanAn.KhachLink.wasm`);
      if (wasm.status === 200) {
        const buf = Buffer.from(await wasm.arrayBuffer());
        for (const marker of ['CoopStatementContent', 'MyCoopSection', 'MembershipHttpService']) {
          check(`L2 ${label} WASM marker ${marker}`, buf.includes(marker), `size=${buf.length}`);
        }
      } else {
        check(`L2 ${label} WASM fetch`, false, `status=${wasm.status}`);
      }
    } catch (e) { check(`L2 ${label} WASM fetch`, false, e.message); }
  }

  // Portal HTX: instance config + route tồn tại (SPA shell 200; render thật ở L3 probe)
  try {
    const host = new URL(HTX_PORTAL).host;
    const inst = await http('GET',
      `${GW}/api/v1/khachlink-instances/by-domain/${host}`, { headers: { Origin: HTX_PORTAL } });
    check('L2 hoptacxa instance by-domain 200', inst.status === 200, `status=${inst.status}`);
    if (inst.status === 200) {
      const j = inst.json ?? {};
      check('L2 hoptacxa instance isActive', j.isActive === true || j.IsActive === true,
        `isActive=${JSON.stringify(j.isActive ?? j.IsActive)}`);
    }
  } catch (e) { check('L2 hoptacxa instance by-domain', false, e.message); }
  for (const [label, path] of [
    ['hoptacxa home', '/'],
    ['hoptacxa /coop/statement', '/coop/statement'],
  ]) {
    const r = await http('GET', `${HTX_PORTAL}${path}`);
    check(`L2 ${label} →200`, r.status === 200, `status=${r.status}`);
  }
  const klStmt = await http('GET', `${KL}/coop/statement`);
  check('L2 KL /coop/statement →200', klStmt.status === 200, `status=${klStmt.status}`);

  // ShopERP: page markers trong server-rendered HTML của admin pages (cần cookie —
  // nhưng redirect→login cũng chứng minh route tồn tại). Check ≠404 khi chưa auth.
  for (const [label, path] of [
    ['/admin/htx/capital', '/admin/htx/capital'],
    ['/admin/htx/governance', '/admin/htx/governance'],
    ['/admin/htx/resolutions', '/admin/htx/resolutions'],
    ['/admin/htx/classification', '/admin/htx/classification'],
    ['/admin/patronage', '/admin/patronage'],
    ['/admin/htx/fund', '/admin/htx/fund'],
    ['/admin/htx/distributions', '/admin/htx/distributions'],
    ['/admin/withdrawals', '/admin/withdrawals'],
    ['/admin/tncn-withholding', '/admin/tncn-withholding'],
  ]) {
    const r = await http('GET', `${APP}${path}`);
    check(`L2 ShopERP ${label} ≠404`, r.status !== 404, `status=${r.status}`);
  }

  // ── Report ────────────────────────────────────────────────────────────────
  const fails = results.filter(r => !r.pass);
  console.log('\n═══ SWEEP SUMMARY ═══');
  console.log(`PASS=${results.length - fails.length} FAIL=${fails.length} TOTAL=${results.length}`);
  if (fails.length > 0) {
    console.log('FAIL list:');
    for (const f of fails) console.log(`  - ${f.name}`);
  }
  fs.writeFileSync('.devin/cee-wave-rv-report.json',
    JSON.stringify({ at: new Date().toISOString(), gw: GW, app: APP, kl: KL, results }, null, 2));
  process.exit(fails.length > 0 ? 1 : 0);
}

main().catch(e => { console.error('SWEEP ERROR', e); process.exit(2); });
