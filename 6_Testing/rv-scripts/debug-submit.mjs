// Debug submit — fast-mode checkout trên prod: bấm đặt → dump request/response + DOM state
import { chromium } from 'playwright';
const STORE = 'https://vanan.timlathay.com/store/take-away/order';
const browser = await chromium.launch();
const page = await (await browser.newContext({ viewport: { width: 360, height: 800 } })).newPage();
const errors = [];
page.on('pageerror', e => errors.push('PAGEERROR: ' + e.message));
page.on('console', m => { if (m.type() === 'error') errors.push('CONSOLE: ' + m.text().slice(0, 300)); });
page.on('response', async r => {
  if (r.status() >= 400) {
    let body = '';
    try { body = (await r.text()).slice(0, 300); } catch {}
    console.log(`HTTP ${r.status()} ${r.request().method()} ${r.url()}\n  body: ${body}`);
  }
});

await page.goto(STORE, { waitUntil: 'domcontentloaded', timeout: 60000 });
await page.locator('.takeaway-menu-row').first().waitFor({ timeout: 60000 });
await page.locator('[data-testid="takeaway-add-btn"]').first().click();
await page.locator('[data-testid="takeaway-order-bar-cta"]').click();
await page.waitForURL(/\/checkout/, { timeout: 30000 });
await page.locator('[data-testid="pickup-slot-selector"]').waitFor({ timeout: 30000 });
await page.locator('[data-testid="checkout-input-order-name"]').fill('RV Debug');
await page.locator('[data-testid="pickup-slot-15"]').click();
await page.locator('[data-testid="checkout-btn-place-order"]').click();
await page.waitForTimeout(25000);
console.log('URL:', page.url());
console.log('success el:', await page.locator('.order-success').count());
console.log('tracking link:', await page.locator('[data-testid="checkout-link-tracking"]').count());
console.log('alert/error els:', await page.locator('.alert-danger, .alert-warning, .text-danger, [class*="error"]').count());
const bodyText = await page.evaluate(() => document.body.innerText.slice(0, 1500));
console.log('--- BODY ---\n' + bodyText + '\n---');
errors.slice(0, 10).forEach(e => console.log(e));
await browser.close();
