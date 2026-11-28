// ─────────────────────────────────────────────────────────────────────────────
// RV SWEEP — KhachLink 9 UX fixes — PRODUCTION
// Commit 24c6d5ab · fixes: login divider/Facebook/passkey wording, logout flag,
// hoptacxa stranded-cart (EffectiveShowCart + ProfileGuard.AlsoAllow),
// cart actionbar colors, vananCartPulse, LoyaltyCard summary.
// Env: KHACHLINK_URL (default commienphi), HOPTACXA_URL (default hoptacxa),
//      API_URL (api2.khachvip.online).
// ─────────────────────────────────────────────────────────────────────────────
import { chromium } from 'playwright';
import { writeFileSync, mkdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const HERE = dirname(fileURLToPath(import.meta.url));
const REPORT = join(HERE, '..', '..', '.devin', 'ux-fixes-rv-report.json');
const KHACHLINK = process.env.KHACHLINK_URL || 'https://commienphi.timlathay.com';
const HOPTACXA = process.env.HOPTACXA_URL || 'https://hoptacxa.timlathay.com';

const results = [];
const check = (n, p, d = '') => {
    results.push({ n, p: !!p, d: String(d).slice(0, 300) });
    console.log(`[${p ? 'PASS' : 'FAIL'}] ${n}${d ? ' — ' + String(d).slice(0, 300) : ''}`);
};

// ── L1: API — my-stores response có totalPointBalance + customerName ────────
try {
    const api = process.env.API_URL || 'https://api2.khachvip.online';
    const r = await fetch(`${api}/api/customers/my-stores`, {
        headers: { 'X-Customer-Device-Id': crypto.randomUUID() },
    });
    const body = r.ok ? await r.json() : null;
    check('L1 my-stores response shape: stores + customerName + totalPointBalance',
        r.ok && Array.isArray(body?.stores) && 'totalPointBalance' in (body ?? {})
            && 'customerName' in (body ?? {}),
        `status=${r.status} keys=${body ? Object.keys(body).join(',') : '-'}`);
} catch (e) { check('L1 my-stores shape', false, e.message); }

// ── L2: static markers ─────────────────────────────────────────────────────
try {
    const js = await fetch(`${KHACHLINK}/js/cart-animation.js`);
    const jsText = js.ok ? await js.text() : '';
    check('L2 cart-animation.js served + vananCartPulse present',
        js.ok && jsText.includes('vananCartPulse'), `status=${js.status}`);

    const r = await fetch(`${KHACHLINK}/_framework/VanAn.KhachLink.wasm`);
    const buf = Buffer.from(await r.arrayBuffer());
    const utf16 = s => Buffer.from(s, 'utf16le');
    check('L2 WASM contains khachlink_logged_out marker',
        r.ok && buf.includes(utf16('khachlink_logged_out')));
    check('L2 WASM contains AlsoAllow / EffectiveShowCart markers',
        buf.includes('AlsoAllow') && buf.includes('EffectiveShowCart'));
    check('L2 WASM contains loyalty-summary testid',
        buf.includes(utf16('loyalty-summary')));
    // 2026-11-28 follow-up: tổng điểm cross-tenant + tên + breakdown markers
    check('L2 WASM contains loyalty-store-breakdown + loyalty-customer-name markers',
        buf.includes(utf16('loyalty-store-breakdown')) && buf.includes(utf16('loyalty-customer-name')));
    check('L2 WASM contains hero-total-hint marker',
        buf.includes(utf16('hero-total-hint')));
} catch (e) { check('L2 static fetch', false, e.message); }

// ── L4: UI flow (Playwright) ───────────────────────────────────────────────
const browser = await chromium.launch({ headless: true });
const context = await browser.newContext({ bypassCSP: true, ignoreHTTPSErrors: true });
const page = await context.newPage();
const pageErrors = [];
page.on('pageerror', e => pageErrors.push(String(e)));

// Fix 3/4/5/6 — Login page: 1 divider "hoặc", no Facebook, passkey wording
await page.goto(`${KHACHLINK}/login`, { waitUntil: 'domcontentloaded' });
// Chờ WASM boot xong — đợi nút guest login render (stable anchor) thay vì fixed sleep.
await page.locator('[data-testid="btn-guest-login"]').waitFor({ timeout: 90000 }).catch(() => null);
await page.waitForTimeout(1500);

const orDividers = await page.locator('text=/^hoặc$/i').count();
check('L4 login: exactly 1 "hoặc" divider', orDividers === 1, `count=${orDividers}`);
const fbVisible = await page.locator('button:has-text("Facebook")').count();
check('L4 login: no Facebook button', fbVisible === 0, `count=${fbVisible}`);
const passkeyText = await page.locator('text=/vân tay, khuôn mặt hoặc mã PIN/i').count();
check('L4 login: passkey wording "vân tay, khuôn mặt hoặc mã PIN"',
    passkeyText > 0, `count=${passkeyText}`);
await page.screenshot({ path: 'rv-uxfixes-login.png', fullPage: true });

// Fix 3 — logged_out flag honored on /profile (guest random device, flag set)
await page.addInitScript(() => {
    try {
        localStorage.setItem('customer_device_id', crypto.randomUUID());
        localStorage.setItem('khachlink_logged_out', '1');
    } catch { /* noop */ }
});
await page.goto(`${KHACHLINK}/profile`, { waitUntil: 'domcontentloaded' });
await page.waitForTimeout(6000);
check('L4 profile + khachlink_logged_out → my-stores section hidden',
    await page.locator('[data-testid="my-stores-section"]').count() === 0);

// Fix 7 — hoptacxa stranded-cart: seed vanan_cart → icon appears → /cart reachable
const p2 = await (await browser.newContext({ bypassCSP: true, ignoreHTTPSErrors: true })).newPage();
await p2.addInitScript(() => {
    try {
        localStorage.clear();
        localStorage.setItem('vanan_cart', JSON.stringify({
            Items: [{
                Id: crypto.randomUUID(), ProductId: crypto.randomUUID(),
                ProductName: 'RV Test', Description: '', Quantity: 1, UnitPrice: 1000,
            }],
            OrderNote: '',
        }));
    } catch { /* noop */ }
});
await p2.goto(`${HOPTACXA}/`, { waitUntil: 'domcontentloaded' });
await p2.waitForTimeout(12000); // WASM boot + layout cart load
const cartIcon = p2.locator('#nav-cart');
check('L4 hoptacxa: cart icon visible when cart has items (ShowCart=false portal)',
    await cartIcon.count() > 0 && await cartIcon.isVisible().catch(() => false));

await cartIcon.click().catch(() => null);
await p2.waitForTimeout(5000);
check('L4 hoptacxa: /cart reachable — NOT bounced to / (ProfileGuard.AlsoAllow)',
    /\/cart/.test(p2.url()), `url=${p2.url()}`);
await p2.screenshot({ path: 'rv-uxfixes-hoptacxa-cart.png', fullPage: true });

check('L4 no page errors during flow', pageErrors.length === 0,
    pageErrors.slice(0, 2).join(' | '));

await browser.close();

// ── Report ──────────────────────────────────────────────────────────────────
const failed = results.filter(r => !r.p);
mkdirSync(dirname(REPORT), { recursive: true });
writeFileSync(REPORT, JSON.stringify({ when: new Date().toISOString(), results }, null, 2));
console.log(`\n═══ ${results.length - failed.length}/${results.length} PASS — ${REPORT}`);
process.exit(failed.length ? 1 : 0);
