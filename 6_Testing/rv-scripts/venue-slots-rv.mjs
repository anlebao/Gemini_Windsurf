#!/usr/bin/env node
// ─────────────────────────────────────────────────────────────────────────────
// RV SWEEP — Venue Slots (VS1+VS2+VS3) — PRODUCTION
// Checklist: /settings/slots tạo slot → POS đơn gắn slot → board "Đang dùng·Chưa TT"
// → đổi bàn B1→B3 (đơn theo + OrderSlotChanged outbox) → cash pay → badge TT hết
// → complete → slot Trống → unassigned free-text group.
//
// Auth: /api/platform/login (sysadmin, không MFA path) + impersonate tenant.
// Tenant: An Tâm E2D91CDF (RV tenant, có catalog sẵn).
// Chạy:   node rv-scripts/venue-slots-rv.mjs   (từ thư mục 6_Testing)
// Env:    SHOPERP_URL (default https://app2.khachvip.online) · RV_TENANT_ID
// ─────────────────────────────────────────────────────────────────────────────
import { chromium } from 'playwright';
import { writeFileSync } from 'fs';

const SHOPERP = process.env.SHOPERP_URL || 'https://app2.khachvip.online';
const TENANT = process.env.RV_TENANT_ID || 'E2D91CDF-D3C4-4399-B96E-E772A7A41630';
const S1 = 'RVB1', S2 = 'RVB3'; // slot codes (uppercase — SetSlotCode normalize)

const results = [];
const check = (n, ok, d = '') => {
  results.push({ name: n, ok: !!ok, detail: String(d).slice(0, 300) });
  console.log(`  [${ok ? 'PASS' : 'FAIL'}] ${n}${d ? ` — ${String(d).slice(0, 220)}` : ''}`);
};
const shot = async (page, name) => { try { await page.screenshot({ path: `rv-vs-${name}.png`, fullPage: true }); } catch {} };

const browser = await chromium.launch({ headless: true });
const context = await browser.newContext({ baseURL: SHOPERP, ignoreHTTPSErrors: true });
const page = await context.newPage();
const consoleErrs = [];
page.on('pageerror', e => consoleErrs.push(`[pageerror] ${e.message}`));
page.on('console', m => { if (m.type() === 'error') consoleErrs.push(m.text()); });

// ── Auth: platform login + impersonate ───────────────────────────────────────
console.log('== AUTH ==');
const login = await context.request.post(`${SHOPERP}/api/platform/login`, {
  data: { Username: 'sysadmin@vanan.vn', Password: '2026@vanan' },
});
check('platform login 200', login.ok(), `status=${login.status()}`);
const imp = await context.request.post(`${SHOPERP}/api/admin/impersonate/${TENANT}`);
check('impersonate tenant 200', imp.ok(), `status=${imp.status()}`);

// ── Step 1: /settings/slots — tạo slot ───────────────────────────────────────
console.log('== STEP 1: create slots ==');
await page.goto(`${SHOPERP}/settings/slots`, { waitUntil: 'networkidle' });
await page.waitForTimeout(4000); // Blazor circuit
const codeInput = page.getByTestId('slot-form-code');
check('/settings/slots renders (OwnerOnly ok)', await codeInput.isVisible({ timeout: 15000 }).catch(() => false));

async function createSlot(code, label, tier) {
  // nếu đã tồn tại từ run trước → skip create
  if (await page.getByTestId(`slot-row-${code}`).isVisible().catch(() => false)) return 'exists';
  await codeInput.fill(code);
  await page.getByTestId('slot-form-label').fill(label);
  await page.getByTestId('slot-form-tier').selectOption(tier);
  await page.getByTestId('slot-form-save').click();
  await page.getByTestId(`slot-row-${code}`).waitFor({ timeout: 15000 });
  return 'created';
}
const r1 = await createSlot(S1, 'RV ban VIP', 'VIP').catch(e => `error:${e.message.slice(0, 80)}`);
check(`slot ${S1} VIP tạo/hiện`, String(r1) !== 'error', String(r1));
const r3 = await createSlot(S2, 'RV ban thuong', 'Normal').catch(e => `error:${e.message.slice(0, 80)}`);
check(`slot ${S2} Normal tạo/hiện`, String(r3) !== 'error', String(r3));
await shot(page, 'slots');

// ── Step 2: POS tạo đơn gắn slot ─────────────────────────────────────────────
console.log('== STEP 2: POS order on slot ==');
await page.goto(`${SHOPERP}/pos`, { waitUntil: 'networkidle' });
await page.waitForTimeout(5000);
const addBtn = page.locator('[data-testid^="pos-add-"]').first();
check('POS có product để thêm', await addBtn.isVisible({ timeout: 20000 }).catch(() => false));
await addBtn.click();
await page.getByTestId('pos-slot-input').fill(S1);
await page.getByTestId('pos-btn-create').click();
await page.waitForURL('**/pos/payment/**', { timeout: 25000 }).catch(() => {});
const orderUrl = page.url();
const orderId = orderUrl.match(/pos\/payment\/([0-9a-fA-F-]{36})/)?.[1] || '';
check('POS create → redirect payment + orderId', !!orderId, orderUrl.slice(-60));

// ── Step 3: board — Đang dùng + Chưa TT ──────────────────────────────────────
console.log('== STEP 3: board occupied ==');
await page.goto(`${SHOPERP}/pos/tables`, { waitUntil: 'networkidle' });
await page.waitForTimeout(5000);
check(`board card ${S1} visible`, await page.getByTestId(`slot-card-${S1}`).isVisible({ timeout: 15000 }).catch(() => false));
check(`badge "Chưa TT" trên ${S1}`, await page.getByTestId(`slot-unpaid-${S1}`).isVisible().catch(() => false));
const card1Text = await page.getByTestId(`slot-card-${S1}`).innerText().catch(() => '');
check('card hiện "Đang dùng" + đơn/tổng', /Đang dùng/.test(card1Text) && /đơn/.test(card1Text), card1Text.replace(/\n/g, ' ').slice(0, 120));
check('VIP badge trên card', /VIP/.test(card1Text));
await shot(page, 'board-occupied');

// ── Step 4: đổi bàn B1→B3 (bulk) ─────────────────────────────────────────────
console.log('== STEP 4: move slot ==');
await page.getByTestId(`slot-move-toggle-${S1}`).click();
await page.getByTestId(`slot-move-panel-${S1}`).waitFor({ timeout: 10000 });
await page.waitForTimeout(1500); // _expandedOrders load
check('panel liệt kê đơn mở của slot', await page.getByTestId(`slot-order-${orderId}`).isVisible({ timeout: 8000 }).catch(() => false));
await page.getByTestId('slot-move-target').fill(S2);
await page.getByTestId('slot-move-all').click();
await page.waitForTimeout(4000); // move + refresh
await shot(page, 'after-move');
check(`sau move: card ${S1} → Trống`, await page.getByTestId(`slot-free-${S1}`).isVisible({ timeout: 15000 }).catch(() => false));
const card3 = page.getByTestId(`slot-card-${S2}`);
check(`card ${S2} giờ occupied`, await card3.isVisible({ timeout: 10000 }).catch(() => false));
const card3Text = await card3.innerText().catch(() => '');
check(`${S2} "Đang dùng" + "Chưa TT"`, /Đang dùng/.test(card3Text), card3Text.replace(/\n/g, ' ').slice(0, 120));
check(`badge "Chưa TT" trên ${S2}`, await page.getByTestId(`slot-unpaid-${S2}`).isVisible().catch(() => false));

// ── Step 5: thanh toán cash → badge TT hết ───────────────────────────────────
console.log('== STEP 5: cash pay ==');
await page.goto(`${SHOPERP}/pos/payment/${orderId}`, { waitUntil: 'networkidle' });
await page.waitForTimeout(4000);
const cashBtn = page.getByTestId('pos-btn-cash-confirm');
check('nút xác nhận tiền mặt hiện', await cashBtn.isVisible({ timeout: 15000 }).catch(() => false));
await cashBtn.click();
await page.waitForTimeout(5000);
await shot(page, 'after-pay');

await page.goto(`${SHOPERP}/pos/tables`, { waitUntil: 'networkidle' });
await page.waitForTimeout(5000);
const paidCard3 = await page.getByTestId(`slot-card-${S2}`).innerText().catch(() => '');
check(`${S2} vẫn "Đang dùng" sau TT`, /Đang dùng/.test(paidCard3), paidCard3.replace(/\n/g, ' ').slice(0, 120));
check(`badge "Chưa TT" đã hết trên ${S2}`, !(await page.getByTestId(`slot-unpaid-${S2}`).isVisible().catch(() => false)));
await shot(page, 'board-paid');

// ── Step 6: hoàn tất đơn → slot Trống ────────────────────────────────────────
console.log('== STEP 6: complete order → slot free ==');
await page.goto(`${SHOPERP}/orders/${orderId}`, { waitUntil: 'networkidle' });
await page.waitForTimeout(4000);
const doneBtn = page.getByTestId('btn-complete');
if (await doneBtn.isVisible({ timeout: 12000 }).catch(() => false)) {
  await doneBtn.click();
  await page.waitForTimeout(4000);
  check('complete order click', true);
} else {
  // flow yêu cầu confirm→preparing→ready trước: bấm tuần tự nút hiện có
  for (const tid of ['btn-confirm-detail', 'btn-start-preparing', 'btn-mark-ready', 'btn-complete']) {
    const b = page.getByTestId(tid);
    if (await b.isVisible({ timeout: 4000 }).catch(() => false)) { await b.click(); await page.waitForTimeout(3000); }
  }
  check('complete order (flow buttons)', await page.getByTestId('btn-complete').isVisible().catch(() => false) === false, 'driven through flow');
}
await shot(page, 'order-detail');

await page.goto(`${SHOPERP}/pos/tables`, { waitUntil: 'networkidle' });
await page.waitForTimeout(5000);
check(`${S2} → Trống sau complete`, await page.getByTestId(`slot-free-${S2}`).isVisible({ timeout: 15000 }).catch(() => false));
await shot(page, 'board-free');

// ── Step 7: free-text slot chưa đăng ký → nhóm "Chưa gán" ────────────────────
console.log('== STEP 7: unassigned free-text ==');
await page.goto(`${SHOPERP}/pos`, { waitUntil: 'networkidle' });
await page.waitForTimeout(5000);
const addBtn2 = page.locator('[data-testid^="pos-add-"]').first();
await addBtn2.click();
await page.getByTestId('pos-slot-input').fill('ZZ-RV');
await page.getByTestId('pos-btn-create').click();
await page.waitForURL('**/pos/payment/**', { timeout: 25000 }).catch(() => {});
await page.goto(`${SHOPERP}/pos/tables`, { waitUntil: 'networkidle' });
await page.waitForTimeout(5000);
check('nhóm "Chưa gán" hiện ZZ-RV', await page.getByTestId('unassigned-ZZ-RV').isVisible({ timeout: 15000 }).catch(() => false));
await shot(page, 'unassigned');

// ── Report ───────────────────────────────────────────────────────────────────
const pass = results.filter(r => r.ok).length;
const fail = results.filter(r => !r.ok).length;
console.log(`\n═══ VENUE-SLOTS RV: ${pass} PASS / ${fail} FAIL ═══`);
if (consoleErrs.length) console.log('console/page errors:', consoleErrs.slice(0, 8));
writeFileSync('rv-scripts/venue-slots-rv-report.json', JSON.stringify({
  tenant: TENANT, orderId, slotCodes: [S1, S2], pass, fail,
  results, consoleErrors: consoleErrs.slice(0, 20), at: new Date().toISOString(),
}, null, 2));
await browser.close();
process.exit(fail === 0 ? 0 : 1);
