// Debug — dump trạng thái thật của /checkout sau ĐẶT từ takeaway storefront
import { chromium } from 'playwright';
const STORE = 'https://vanan.timlathay.com/store/take-away/order';
const browser = await chromium.launch();
const page = await (await browser.newContext({ viewport: { width: 360, height: 800 } })).newPage();
const errors = [];
page.on('pageerror', e => errors.push('PAGEERROR: ' + e.message));
page.on('console', m => { if (m.type() === 'error') errors.push('CONSOLE: ' + m.text().slice(0, 250)); });

await page.goto(STORE, { waitUntil: 'domcontentloaded', timeout: 60000 });
await page.locator('.takeaway-menu-row').first().waitFor({ timeout: 60000 });
console.log('menu rows:', await page.locator('.takeaway-menu-row').count());
await page.locator('[data-testid="takeaway-add-btn"]').first().click();
await page.locator('[data-testid="takeaway-order-bar"]').waitFor({ timeout: 15000 });
console.log('cart localStorage:', (await page.evaluate(() => localStorage.getItem('vanan_cart')) || 'NULL').slice(0, 300));
await page.locator('[data-testid="takeaway-order-bar-cta"]').click();
await page.waitForURL(/\/checkout/, { timeout: 30000 });
await page.waitForTimeout(12000); // WASM + cart load

console.log('URL:', page.url());
console.log('slot-selector:', await page.locator('[data-testid="pickup-slot-selector"]').count());
console.log('order-type-selector:', await page.locator('[data-testid="order-type-selector"]').count());
console.log('locked-takeaway:', await page.locator('[data-testid="order-type-locked-takeaway"]').count());
console.log('input-name:', await page.locator('[data-testid="checkout-input-name"]').count());
console.log('input-phone:', await page.locator('[data-testid="checkout-input-phone"]').count());
console.log('input-order-name:', await page.locator('[data-testid="checkout-input-order-name"]').count());
console.log('btn-place-order:', await page.locator('[data-testid="checkout-btn-place-order"]').count());
console.log('empty-cart-text:', await page.getByText('trống').count());
console.log('cart after nav:', (await page.evaluate(() => localStorage.getItem('vanan_cart')) || 'NULL').slice(0, 300));
// body text snippet for state identification
const bodyText = await page.evaluate(() => document.body.innerText.slice(0, 1200));
console.log('--- BODY ---\n' + bodyText + '\n---');
await page.screenshot({ path: 'rv-scripts/debug-checkout.png', fullPage: true });
errors.slice(0, 10).forEach(e => console.log(e));
await browser.close();
