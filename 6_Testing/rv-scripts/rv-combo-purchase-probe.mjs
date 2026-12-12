#!/usr/bin/env node
// ─────────────────────────────────────────────────────────────────────────────
// RV L4 — Breakfast Combo PURCHASE→ACTIVATE write-path probe — PRODUCTION pilot
// Drive UI thật (rule L4: không seed state): /combo-buy → form → QR modal →
// self-confirm (AllowAnonymous webhook) → success QR thẻ → verify card ACTIVE
// qua public status API + SoldCount tăng.
//
// TẠO DỮ LIỆU THẬT trên tenant pilot (Vạn An Cafe 0000...0001):
//   - 1 order Paid (self-confirm, KHÔNG tiền thật) — cần user hủy/đối soát sau
//   - 1 CustomerCombo ACTIVE + 1 customer stub "RV Probe" + SoldCount+1
// Báo cáo orderId + accessCode ở cuối để user quyết định dùng hay khóa thẻ.
//
// Chạy:  node rv-scripts/rv-combo-purchase-probe.mjs
// ─────────────────────────────────────────────────────────────────────────────
import { chromium } from 'playwright';
import { join, dirname } from 'path';
import { fileURLToPath } from 'url';

const __dirname = dirname(fileURLToPath(import.meta.url));
const GW = process.env.GW_URL ?? 'https://api2.khachvip.online';
const KL = process.env.KL_URL ?? 'https://shopai.timlathay.com';
const SHOPERP_API = `${GW}/shoperp`;
const TEMPLATE_ID = process.env.TEMPLATE_ID ?? '5aa8f716-74bc-4243-a05c-3a4a16e0e671';

const checks = [];
let pass = 0, fail = 0;
function check(name, ok, detail = '') {
  checks.push({ name, ok, detail });
  if (ok) { pass++; console.log(`[PASS] ${name}`); }
  else { fail++; console.log(`[FAIL] ${name} — ${detail}`); }
}

async function api(path) {
  const res = await fetch(`${SHOPERP_API}${path}`, { redirect: 'manual' });
  const text = await res.text();
  let json = null; try { json = JSON.parse(text); } catch {}
  return { status: res.status, json };
}

// Snapshot SoldCount trước.
const before = await api(`/api/public/combo-templates/${TEMPLATE_ID}`);
check('L4.0 template tồn tại trước probe', before.status === 200, `status=${before.status}`);
if (before.status !== 200) process.exit(1);
const soldBefore = before.json.soldCount;
const totalUnits = before.json.totalUnits;
console.log(`   soldCount before = ${soldBefore}, totalUnits = ${totalUnits}`);

const browser = await chromium.launch({ headless: true });
const context = await browser.newContext({ bypassCSP: true, ignoreHTTPSErrors: true });
const page = await context.newPage();
const consoleErrs = [];
page.on('console', m => { if (m.type() === 'error') consoleErrs.push(m.text()); });
page.on('pageerror', e => consoleErrs.push(`pageerror: ${e.message}`));

// 1. Form mua — drive UI thật.
await page.goto(`${KL}/combo-buy/${TEMPLATE_ID}`, { waitUntil: 'networkidle' });
await page.waitForTimeout(4000);
await page.locator('[data-testid="combo-buy-name"]').fill('RV Probe');
await page.locator('[data-testid="combo-buy-phone"]').fill('0900000001');
await page.locator('[data-testid="combo-buy-submit"]').click();

// 2. QR modal + self-confirm (AllowAnonymous — Tingee webhook path thật).
await page.locator('[data-testid="btn-confirm-payment"]').waitFor({ timeout: 20000 });
const hasQr = await page.locator('img.qr-image').count() > 0;
check('L4.1 VietQR modal hiện sau submit (order + register purchase OK)', hasQr, '');
await page.locator('[data-testid="btn-confirm-payment"]').click();

// 3. Success screen → QR thẻ + link trạng thái.
await page.locator('[data-testid="combo-success"]').waitFor({ timeout: 20000 });
check('L4.2 success screen sau confirm', true, '');
const statusHref = await page.locator('[data-testid="combo-status-link"]').getAttribute('href');
const accessCode = statusHref?.split('/combo/')[1];
check('L4.3 accessCode lấy từ status link', !!accessCode, `href=${statusHref}`);
await page.screenshot({ path: join(__dirname, 'rv-combo-success.png'), fullPage: true });

// 4. DB-layer verify: SoldCount +1 và card ACTIVE qua public API.
await page.waitForTimeout(3000); // NATS payment.confirmed → ShopERP activate (async)
const after = await api(`/api/public/combo-templates/${TEMPLATE_ID}`);
check('L4.4 SoldCount tăng +1', after.json?.soldCount === soldBefore + 1,
  `before=${soldBefore} after=${after.json?.soldCount}`);

// Activation async qua NATS — poll tới 30s.
let card = null;
for (let i = 0; i < 10 && accessCode; i++) {
  const r = await api(`/api/public/combos/${encodeURIComponent(accessCode)}`);
  if (r.status === 200) { card = r.json; if (card.status === 'active') break; }
  await new Promise(r => setTimeout(r, 3000));
}
check('L4.5 card ACTIVE qua public status (kích hoạt qua payment.confirmed)',
  card?.status === 'active', `status=${card?.status}`);
check('L4.6 unitsRemaining == totalUnits', card?.unitsRemaining === totalUnits,
  `units=${card?.unitsRemaining}/${totalUnits}`);

// 5. Trang tra thẻ render đúng trạng thái Active.
if (accessCode) {
  await page.goto(`${KL}/combo/${accessCode}`, { waitUntil: 'networkidle' });
  await page.waitForTimeout(4000);
  const hasCard = await page.locator('[data-testid="combo-status-balance"]').count() > 0
    && await page.locator('[data-testid="combo-status-badge"]').count() > 0;
  check('L4.7 /combo/{code} → trạng thái thẻ render', hasCard,
    await page.locator('body').innerText().then(t => t.slice(0, 200)));
  await page.screenshot({ path: join(__dirname, 'rv-combo-status.png'), fullPage: true });
}

check('L4.8 không có pageerror nghiêm trọng',
  consoleErrs.filter(e => !/favicon|net::ERR_|Failed to load resource/.test(e)).length === 0,
  consoleErrs.slice(0, 5).join(' | '));

await browser.close();

console.log(`\n═══ RV L4: ${pass} PASS / ${fail} FAIL ═══`);
console.log(`\n📦 ARTIFACTS TẠO TRÊN PROD (báo user dọn):`);
console.log(`   - accessCode: ${accessCode}`);
console.log(`   - statusUrl:  ${KL}/combo/${accessCode}`);
console.log(`   - customer:   "RV Probe" / 0900000001 (guest stub)`);
console.log(`   - order:      self-confirm KHÔNG tiền thật — kiểm Đơn hàng POS để hủy nếu cần`);
process.exit(fail > 0 ? 1 : 0);
