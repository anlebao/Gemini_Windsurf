#!/usr/bin/env node
// ─────────────────────────────────────────────────────────────────────────────
// RV SWEEP — Breakfast Combo anonymous-tenant fix (734d4712) — PRODUCTION
// Bug: public combo endpoints trả rỗng cho anonymous (TenantId=Empty) →
// /combo-buy "Hết combo" + storefront không show gói.
// Fix: EnsureTenantScope → Seed:TenantId khi không có claim.
//
// Bài học RV trước: "list trả []" bị đếm là PASS → sweep này yêu cầu
// POSITIVE DATA checks — template thật PHẢI nằm trong response.
//
// Chạy:  node rv-scripts/rv-combo-tenant-fix.mjs
// ─────────────────────────────────────────────────────────────────────────────
import { chromium } from 'playwright';
import { writeFileSync } from 'fs';
import { join, dirname } from 'path';
import { fileURLToPath } from 'url';

const __dirname = dirname(fileURLToPath(import.meta.url));
const GW = process.env.GW_URL ?? 'https://api2.khachvip.online';
const KL = process.env.KL_URL ?? 'https://shopai.timlathay.com';
const SHOPERP_API = `${GW}/shoperp`;
const TENANT = '00000000-0000-0000-0000-000000000001';
const TEMPLATE_ID = process.env.TEMPLATE_ID ?? '5aa8f716-74bc-4243-a05c-3a4a16e0e671';
const FAKE_GUID = '11111111-2222-3333-4444-555555555555';

const checks = [];
let pass = 0, fail = 0;
function check(name, ok, detail = '') {
  checks.push({ name, ok, detail });
  if (ok) { pass++; console.log(`[PASS] ${name}`); }
  else { fail++; console.log(`[FAIL] ${name} — ${detail}`); }
}

async function api(path, opts = {}) {
  const res = await fetch(`${SHOPERP_API}${path}`, { redirect: 'manual', ...opts });
  const text = await res.text();
  let json = null;
  try { json = JSON.parse(text); } catch { /* html/text */ }
  return { status: res.status, json, text: text.slice(0, 300) };
}

console.log('=== L1: API checks ===');

// Positive: list PHẢI chứa template thật (không chấp nhận []).
{
  const r = await api('/api/public/combo-templates');
  const list = Array.isArray(r.json) ? r.json : [];
  const t = list.find(x => x.id === TEMPLATE_ID);
  check('L1.1 list templates 200 + array', r.status === 200 && Array.isArray(r.json), `status=${r.status} body=${r.text}`);
  check('L1.2 template THẬT nằm trong list (dead-path guard)', !!t,
    `list=${list.length} items, ids=[${list.map(x => x.id).join(',')}]`);
  if (t) {
    check('L1.3 template.available === true', t.available === true, JSON.stringify(t));
    check('L1.4 template.tenantId == instance tenant', t.tenantId === TENANT, `tenantId=${t.tenantId}`);
    check('L1.5 template fields đầy đủ (name/price/totalUnits/productName)',
      typeof t.name === 'string' && t.name.length > 0 && typeof t.price === 'number'
      && t.totalUnits > 0 && typeof t.productName === 'string', JSON.stringify(t));
  }
}

// Positive: GET by id → 200 + available.
{
  const r = await api(`/api/public/combo-templates/${TEMPLATE_ID}`);
  check('L1.6 template by id → 200', r.status === 200, `status=${r.status} body=${r.text}`);
  if (r.status === 200) {
    check('L1.7 by-id.available === true, soldOut === false',
      r.json?.available === true && r.json?.soldOut === false, JSON.stringify(r.json));
  }
}

// Negative: guid không tồn tại → 404.
{
  const r = await api(`/api/public/combo-templates/${FAKE_GUID}`);
  check('L1.8 template id không tồn tại → 404', r.status === 404, `status=${r.status}`);
}

// Negative: mã thẻ sai → 404 + message.
{
  const r = await api('/api/public/combos/ma-sai-xyz-123');
  check('L1.9 mã thẻ sai → 404 "Mã thẻ không hợp lệ."',
    r.status === 404 && r.json?.error === 'Mã thẻ không hợp lệ.', `status=${r.status} body=${r.text}`);
}

// Negative: customer endpoint — no token / bad token → 401 (redirect manual — pattern #38).
{
  const r1 = await api('/api/customer/combos');
  check('L1.10 customer/combos no token → 401', r1.status === 401, `status=${r1.status}`);
  const r2 = await api('/api/customer/combos', { headers: { 'X-Customer-Token': 'tok-sai' } });
  check('L1.11 customer/combos bad token → 401', r2.status === 401, `status=${r2.status}`);
}

// Negative: register purchase — guids rỗng → 400; template không tồn tại → 404.
{
  const r1 = await api('/api/combo-purchases', {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ templateId: '00000000-0000-0000-0000-000000000000', orderId: '00000000-0000-0000-0000-000000000000' }),
  });
  check('L1.12 purchase empty guids → 400', r1.status === 400, `status=${r1.status} body=${r1.text}`);
  const r2 = await api('/api/combo-purchases', {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ templateId: FAKE_GUID, orderId: FAKE_GUID, name: 'RV', phone: '0900' }),
  });
  check('L1.13 purchase template không tồn tại → 404', r2.status === 404, `status=${r2.status} body=${r2.text}`);
}

console.log('=== L3: Playwright runtime (WASM render thật) ===');
const browser = await chromium.launch({ headless: true });
const context = await browser.newContext({ bypassCSP: true, ignoreHTTPSErrors: true });
const page = await context.newPage();
const consoleErrs = [];
page.on('console', m => { if (m.type() === 'error') consoleErrs.push(m.text()); });
page.on('pageerror', e => consoleErrs.push(`pageerror: ${e.message}`));

// Positive: /combo-buy/{id thật} → FORM mua (không phải soldout) — regression chính.
await page.goto(`${KL}/combo-buy/${TEMPLATE_ID}`, { waitUntil: 'networkidle' });
await page.waitForTimeout(4000);
{
  const hasForm = await page.locator('[data-testid="combo-buy-form"]').count() > 0;
  const hasSoldout = await page.locator('[data-testid="combo-buy-soldout"]').count() > 0;
  check('L3.1 /combo-buy/{id thật} → form mua render', hasForm, hasSoldout ? 'hiện SOLDOUT thay vì form' : 'không thấy combo-buy-form');
  if (hasForm) {
    const price = await page.locator('[data-testid="combo-buy-submit"]').textContent();
    check('L3.2 form có giá + nút mua', /Mua combo — [\d.,]+đ/.test(price ?? ''), `button="${price}"`);
    const hasName = await page.locator('[data-testid="combo-buy-name"]').count() > 0;
    const hasPhone = await page.locator('[data-testid="combo-buy-phone"]').count() > 0;
    check('L3.3 form có input tên + SĐT', hasName && hasPhone, '');
  }
}
await page.screenshot({ path: join(__dirname, 'rv-combo-buy.png'), fullPage: true });

// Negative: /combo-buy/{fake} → soldout.
await page.goto(`${KL}/combo-buy/${FAKE_GUID}`, { waitUntil: 'networkidle' });
await page.waitForTimeout(4000);
{
  const hasSoldout = await page.locator('[data-testid="combo-buy-soldout"]').count() > 0;
  check('L3.4 /combo-buy/{fake} → soldout page', hasSoldout, '');
}

// Negative: /combo/{mã sai} → invalid.
await page.goto(`${KL}/combo/ma-sai-xyz-123`, { waitUntil: 'networkidle' });
await page.waitForTimeout(4000);
{
  const hasInvalid = await page.locator('[data-testid="combo-status-invalid"]').count() > 0;
  check('L3.5 /combo/{mã sai} → invalid card', hasInvalid, '');
}

// Positive: storefront → section combo + card template thật.
await page.goto(`${KL}/store/by-id/${TENANT}`, { waitUntil: 'networkidle' });
await page.waitForTimeout(5000);
{
  const hasSection = await page.locator('[data-testid="store-combo-section"]').count() > 0;
  check('L3.6 storefront → store-combo-section hiện', hasSection, '');
  if (hasSection) {
    const hasCard = await page.locator(`[data-testid="combo-template-${TEMPLATE_ID}"]`).count() > 0;
    check('L3.7 storefront có card của template thật', hasCard, '');
    const hasBuyLink = await page.locator(`[data-testid="combo-buy-${TEMPLATE_ID}"]`).count() > 0;
    check('L3.8 storefront có nút Mua combo', hasBuyLink, '');
  }
}
await page.screenshot({ path: join(__dirname, 'rv-combo-storefront.png'), fullPage: true });

check('L3.9 không có pageerror/console error nghiêm trọng',
  consoleErrs.filter(e => !/favicon|net::ERR_|Failed to load resource/.test(e)).length === 0,
  consoleErrs.slice(0, 5).join(' | '));

await browser.close();

// ── report ───────────────────────────────────────────────────────────────────
writeFileSync(join(__dirname, 'rv-combo-tenant-fix-report.json'),
  JSON.stringify({ at: new Date().toISOString(), gw: GW, kl: KL, pass, fail, checks, consoleErrs }, null, 2));
console.log(`\n═══ RV SWEEP: ${pass} PASS / ${fail} FAIL ═══`);
process.exit(fail > 0 ? 1 : 0);
