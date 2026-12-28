#!/usr/bin/env node
// ─────────────────────────────────────────────────────────────────────────────
// RV SWEEP — BCT Compliance (legal profile + storefront legal pages/footer/badge)
// Quét TOÀN BỘ API + page surface của feature trong 1 lần chạy.
// Positive-data theo T4: seed trước (script seed riêng hoặc admin endpoint),
// verify nội dung xuất hiện. `200 []` KHÔNG tính PASS.
//
// Chạy:  node rv-scripts/bct-rv-sweep.mjs
// Env:   6_Testing/.env.test (URLs) + .devin/rv-bct.env (seed — KHÔNG commit):
//        BCT_TEST_TENANT_ID, BCT_TEST_SLUG, BCT_ADMIN_TOKEN, BCT_TENANT_TOKEN,
//        BCT_SEED_TAXCODE, BCT_SEED_CCCD, BCT_SEED_BANKNO, BCT_SEED_MARKER
// Report: rv-scripts/bct-rv-report.json + console summary
// ─────────────────────────────────────────────────────────────────────────────
import { readFileSync, writeFileSync } from 'fs';
import { join, dirname } from 'path';
import { fileURLToPath } from 'url';

const __dirname = dirname(fileURLToPath(import.meta.url));
const REPO = join(__dirname, '..', '..');

function loadEnvFile(path) {
  try {
    const txt = readFileSync(path, 'utf-8');
    const out = {};
    for (const line of txt.split('\n')) {
      const t = line.trim();
      if (t && !t.startsWith('#')) {
        const i = t.indexOf('=');
        if (i > 0) out[t.slice(0, i).trim()] = t.slice(i + 1).trim();
      }
    }
    return out;
  } catch { return {}; }
}
const envTest = loadEnvFile(join(REPO, '6_Testing', '.env.test'));
const envSeed = loadEnvFile(join(REPO, '.devin', 'rv-bct.env'));

// Default trỏ demo host; prod override qua env.
const GW = process.env.GW_URL ?? envTest.GATEWAY_URL ?? 'https://api2-demo.timlathay.com';
const KL = process.env.KL_URL ?? envTest.KHACHLINK_URL ?? 'https://app2-demo.timlathay.com';

const V = {
  TID:  process.env.BCT_TEST_TENANT_ID ?? envSeed.BCT_TEST_TENANT_ID ?? '',
  SLUG: process.env.BCT_TEST_SLUG ?? envSeed.BCT_TEST_SLUG ?? '',
  TOK_ADMIN:   process.env.BCT_ADMIN_TOKEN ?? envSeed.BCT_ADMIN_TOKEN ?? '',
  TOK_TENANT:  process.env.BCT_TENANT_TOKEN ?? envSeed.BCT_TENANT_TOKEN ?? '',
  TAXCODE: process.env.BCT_SEED_TAXCODE ?? envSeed.BCT_SEED_TAXCODE ?? '001099000111',
  CCCD:    process.env.BCT_SEED_CCCD ?? envSeed.BCT_SEED_CCCD ?? '001199001122',
  BANKNO:  process.env.BCT_SEED_BANKNO ?? envSeed.BCT_SEED_BANKNO ?? '000999888777',
  MARKER:  process.env.BCT_SEED_MARKER ?? envSeed.BCT_SEED_MARKER ?? 'BCT_RV_MARKER_2026',
};

const results = [];
const errors = [];
function check(name, ok, detail = '', structOnly = false) {
  results.push({ name, ok: !!ok, detail, structOnly });
  const mark = ok ? (structOnly ? 'PASS-STRUCT' : 'PASS') : 'FAIL';
  console.log(`  [${mark}] ${name}${detail ? ` — ${String(detail).slice(0, 220)}` : ''}`);
  if (!ok) errors.push({ name, detail });
}
const J = async (r) => { try { return await r.json(); } catch { return null; } };
const GET = (url, tok) => fetch(url, { headers: tok ? { Authorization: `Bearer ${tok}` } : {} });

// ── L1: public API ────────────────────────────────────────────────────────────
console.log(`\n== BCT RV SWEEP == GW=${GW} KL=${KL} tenant=${V.TID || '(none)'} slug=${V.SLUG || '(none)'}\n`);
console.log('— L1 public API —');
{
  const r = await GET(`${GW}/api/tenants/${V.TID}/legal-disclosure`);
  const j = await J(r);
  check('legal-disclosure 200', r.status === 200, `status=${r.status}`);
  check('disclosure has seeded taxCode (positive-data)', JSON.stringify(j ?? {}).includes(V.TAXCODE),
        JSON.stringify(j ?? {}).slice(0, 200));

  // negative-leak: CCCD / số ĐKDN / STK KHÔNG lộ qua public endpoint
  const body = JSON.stringify(j ?? {});
  check('disclosure NOT leaking CCCD', !body.includes(V.CCCD), 'seeded CCCD absent from payload');
  check('disclosure NOT leaking bank number', !body.includes(V.BANKNO), 'seeded bank number absent');

  for (const key of ['privacy', 'complaint', 'price', 'payment', 'conditions',
                     'delivery', 'returnService', 'warranty', 'support', 'terms',
                     'rights', 'about']) {
    const pr = await GET(`${GW}/api/tenants/${V.TID}/legal-pages/${key}`);
    const pj = await J(pr);
    const html = pj?.renderedHtml ?? pj?.html ?? JSON.stringify(pj ?? {});
    check(`legal-pages/${key} 200 + nội dung`, pr.status === 200 && html.length > 200,
          `status=${pr.status} len=${html.length}`);
  }

  const bad = await GET(`${GW}/api/tenants/${V.TID}/legal-pages/bogus-key`);
  check('legal-pages/bogus-key → 404', bad.status === 404, `status=${bad.status}`, true);

  const ghost = await GET(`${GW}/api/tenants/00000000-0000-0000-0000-000000000000/legal-disclosure`);
  check('unknown tenant → 404', ghost.status === 404, `status=${ghost.status}`, true);
}

// ── L1b: auth matrix ─────────────────────────────────────────────────────────
console.log('— L1b auth matrix —');
{
  const r = await GET(`${GW}/api/v1/tenants/me/legal-profile`);
  check('tenant profile w/o token → 401/403', [401, 403].includes(r.status), `status=${r.status}`, true);

  const a = await GET(`${GW}/api/v1/admin/tenants/${V.TID}/legal-profile`);
  check('admin profile w/o token → 401/403', [401, 403].includes(a.status), `status=${a.status}`, true);

  if (V.TOK_ADMIN) {
    const ar = await GET(`${GW}/api/v1/admin/tenants/${V.TID}/legal-profile`, V.TOK_ADMIN);
    check('admin reads profile (seeding exists)', ar.status === 200, `status=${ar.status}`);
  } else {
    check('admin token present', false, 'BCT_ADMIN_TOKEN missing — skip admin checks', true);
  }
  if (V.TOK_TENANT) {
    const tr = await GET(`${GW}/api/v1/tenants/me/legal-profile`, V.TOK_TENANT);
    const tj = await J(tr);
    check('tenant reads own profile + CCCD visible to owner', tr.status === 200 && JSON.stringify(tj ?? {}).includes(V.CCCD),
          `status=${tr.status}`);
  }
}

// ── L1c: storefront pages (HTTP — full render verify ở L3 Playwright) ─────────
console.log('— L1c storefront HTTP —');
{
  const sr = await GET(`${KL}/store/${V.SLUG}`);
  const shtml = await sr.text();
  check(`store /store/${V.SLUG} 200`, sr.status === 200, `status=${sr.status}`);
  check('store HTML has legal footer marker', /legal-footer|tmdt|legal\/privacy/i.test(shtml),
        `len=${shtml.length}`);

  const lr = await GET(`${KL}/store/${V.SLUG}/legal/privacy`);
  check('legal/privacy page 200', lr.status === 200, `status=${lr.status}`);
}

// ── summary ──────────────────────────────────────────────────────────────────
const pass = results.filter((r) => r.ok && !r.structOnly).length;
const struct = results.filter((r) => r.ok && r.structOnly).length;
const fail = errors.length;
console.log(`\n== SUMMARY: ${pass} PASS (positive-data) · ${struct} PASS-STRUCT · ${fail} FAIL ==`);
writeFileSync(join(__dirname, 'bct-rv-report.json'),
  JSON.stringify({ gw: GW, kl: KL, tenant: V.TID, slug: V.SLUG, at: new Date().toISOString(), pass, structOnly: struct, fail, results, errors }, null, 2));
console.log(`Report → rv-scripts/bct-rv-report.json`);
process.exit(fail ? 1 : 0);
