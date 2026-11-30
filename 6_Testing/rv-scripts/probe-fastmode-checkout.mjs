// L4 RV probe — Cafe Take-Away fast-mode checkout END-TO-END thật trên prod.
// Flow: /store/take-away/order → [+] add → ĐẶT → checkout fast-mode → submit
// "Đặt nhanh — trả tại quầy" (cash) → order created → tracking → pickup ticket.
// Tenant pilot: Vạn An Cafe (flag ON thật, không mock). TẠO ĐƠN THẬT trên prod.
// Run: node probe-fastmode-checkout.mjs
import { chromium } from 'playwright';

const STORE = process.env.RV_STORE_URL ?? 'https://vanan.timlathay.com/store/take-away/order';
const ORDER_NAME = 'RV Bot ' + new Date().toISOString().slice(11, 16);
const results = [];
const check = (name, ok, extra = '') => { results.push({ name, ok, extra }); console.log(`${ok ? '✅' : '❌'} ${name}${extra ? ' — ' + extra : ''}`); };

const browser = await chromium.launch();
const ctx = await browser.newContext({ viewport: { width: 360, height: 800 } });
const page = await ctx.newPage();
const errors = [];
page.on('pageerror', e => errors.push(e.message));
page.on('console', m => { if (m.type() === 'error') errors.push(m.text().slice(0, 200)); });

try {
  // ── 1. Takeaway storefront ──
  await page.goto(STORE, { waitUntil: 'domcontentloaded', timeout: 60000 });
  await page.locator('.takeaway-header').waitFor({ timeout: 60000 });
  check('takeaway layout render (header)', true);

  const firstRow = page.locator('.takeaway-menu-row').first();
  await firstRow.waitFor({ timeout: 30000 });
  check('menu có món thật', (await page.locator('.takeaway-menu-row').count()) > 0);

  // ── 2. [+] 1-chạm add → bottom bar → ĐẶT ──
  await page.locator('[data-testid="takeaway-add-btn"]').first().click();
  await page.locator('[data-testid="takeaway-order-bar"]').waitFor({ timeout: 15000 });
  check('bottom order bar hiện sau add', true);

  await page.locator('[data-testid="takeaway-order-bar-cta"]').click();
  await page.waitForURL(/\/checkout/, { timeout: 30000 });
  check('ĐẶT → /checkout', true, page.url());

  // ── 3. Fast-mode markers ──
  await page.locator('[data-testid="pickup-slot-selector"]').waitFor({ timeout: 30000 });
  check('checkout guest form render', true);

  check('fast: khóa hình thức "Mang về"', await page.locator('[data-testid="order-type-locked-takeaway"]').count() === 1);
  check('fast: selector 3 hình thức ẩn', await page.locator('[data-testid="order-type-selector"]').count() === 0);
  check('fast: pickup slot selector hiện', true);
  check('fast: tên gọi đơn hiện', await page.locator('[data-testid="checkout-input-order-name"]').count() === 1);
  check('fast: họ tên ẩn', await page.locator('[data-testid="checkout-input-name"]').count() === 0);
  check('fast: SĐT ẩn', await page.locator('[data-testid="checkout-input-phone"]').count() === 0);
  check('fast: label "Trả tại quầy"', await page.getByText('Trả tại quầy').count() >= 1);
  check('fast: cash checked mặc định', await page.locator('#payment-cash').isChecked());
  check('fast: nút "Đặt nhanh — trả tại quầy"', await page.getByText('Đặt nhanh').count() >= 1);

  // ── 4. Điền tên gọi đơn + slot 15' + submit cash → ĐƠN THẬT ──
  await page.locator('[data-testid="checkout-input-order-name"]').fill(ORDER_NAME);
  await page.locator('[data-testid="pickup-slot-15"]').click();

  await page.locator('[data-testid="checkout-btn-place-order"]').click();
  await page.waitForSelector('.order-success, [data-testid="checkout-link-tracking"]', { timeout: 60000 });
  check('order submit → success', true);

  const trackBtn = page.locator('[data-testid="checkout-link-tracking"]').first();
  const orderOk = await trackBtn.count() > 0;
  check('tracking link hiện', orderOk);

  // ── 5. Tracking → pickup ticket + mã lấy đồ ──
  if (orderOk) {
    await trackBtn.click();
    await page.waitForURL(/\/order-tracking\//, { timeout: 30000 });
    const code = page.locator('[data-testid="pickup-code"]');
    await code.waitFor({ timeout: 90000 }); // pickup code sync PG→ShopERP→PG qua NATS — chờ
    const codeText = await code.textContent();
    check('pickup ticket + mã lấy đồ', !!codeText?.trim(), codeText?.trim());
    console.log('TRACKING_URL=' + page.url());
    console.log('PICKUP_CODE=' + (codeText?.trim() ?? ''));
  }
} catch (e) {
  console.log('PROBE_ERROR:', e.message);
  check('probe hoàn tất không exception', false, e.message.slice(0, 120));
}

const pass = results.filter(r => r.ok).length;
console.log(`\n=== ${pass}/${results.length} checks pass ===`);
if (errors.length) { console.log('PAGE ERRORS:'); errors.slice(0, 8).forEach(e => console.log(' -', e)); }
await browser.close();
process.exit(pass === results.length ? 0 : 1);
