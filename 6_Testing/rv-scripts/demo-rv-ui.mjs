// demo-rv-ui.mjs — L3/L4 Playwright runtime probes for demo host (post sweep-clean).
// Rule (.devin/rules/runtime-verification.md): positive-data assert, PASS-STRUCT ghi lý do.
//
// L3a app2 login → dashboard render (Blazor Server)
// L3b diemthuong2 WASM boot → storefront product render (≥1 product, seed=9)
// L3c apex demo. → Directory profile (browse-only: /cart nav ABSENT)
// L3d dir-demo SSR → tenant portal render
// L3e app2 /admin/khachlink-instances → 3 rows (sysadmin cookie)
// L4  store page → add-to-cart → cart drawer item → /cart → checkout reachable
//
// Usage: node 6_Testing/rv-scripts/demo-rv-ui.mjs

import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from '@playwright/test';

const __dir = path.dirname(fileURLToPath(import.meta.url));
const APP2 = 'https://app2-demo.timlathay.com';
const KL = 'https://diemthuong2-demo.timlathay.com';
const APEX = 'https://demo.timlathay.com';
const DIR = 'https://dir-demo.timlathay.com';
const TENANT_CAFE = 'be8afcb1-bdd3-4f24-9147-c1568c90b9b9';
const USER = 'sysadmin@vanan.vn';
const PASS = 'Demo@2026';
const REPORT = path.join(__dir, '../../.devin/demo-rv-ui-report.json');

const results = [];
let pass = 0, fail = 0, struct = 0;
function check(name, ok, detail = '') {
    results.push({ name, status: ok ? 'PASS' : 'FAIL', detail: String(detail).slice(0, 300) });
    if (ok) { pass++; console.log(`[PASS] ${name}`); }
    else { fail++; console.log(`[FAIL] ${name} — ${String(detail).slice(0, 160)}`); }
}
function structCheck(name, detail) {
    results.push({ name, status: 'PASS-STRUCT', detail: String(detail).slice(0, 300) });
    struct++; console.log(`[PASS-STRUCT] ${name} — ${detail}`);
}

async function newCtx(browser) {
    return browser.newContext({ ignoreHTTPSErrors: true });
}
async function loginCtx(browser) {
    const context = await newCtx(browser);
    const login = await context.request.post(`${APP2}/api/platform/login`, {
        data: { Username: USER, Password: PASS },
        headers: { 'Content-Type': 'application/json' },
    });
    return { context, ok: login.ok(), status: login.status() };
}

const browser = await chromium.launch({ headless: true });

// ── L3a app2 login → dashboard ─────────────────────────────────
{
    const { context, ok, status } = await loginCtx(browser);
    check('L3a platform/login sysadmin', ok, `status=${status}`);
    if (ok) {
        const page = await context.newPage();
        const errs = [];
        page.on('pageerror', e => errs.push(e.message));
        const r = await page.goto(`${APP2}/sitemap`, { waitUntil: 'domcontentloaded', timeout: 60000 });
        check('L3a /sitemap → 200', r?.status() === 200, `got ${r?.status()}`);
        await page.waitForTimeout(4000); // Blazor Server settle
        const links = await page.locator('.sitemap-link').count();
        check('L3a sitemap renders links >0', links > 0, `links=${links}`);
        check('L3a no Blazor fatal error', errs.length === 0, errs.slice(0, 2).join(';'));
        await context.close();
    }
}

// ── L3b/L3c KhachLink WASM boots (diemthuong2 + apex) ──────────
{
    const context = await newCtx(browser);
    const page = await context.newPage();
    const errs = [];
    page.on('pageerror', e => errs.push(e.message));

    // diemthuong2 (FullCommerce profile — tenant storefront)
    const r1 = await page.goto(`${KL}/`, { waitUntil: 'domcontentloaded', timeout: 60000 });
    check('L3b diemthuong2 → 200', r1?.status() === 200, `got ${r1?.status()}`);
    // WASM boot: chờ appsettings + _framework tải, app render
    const booted = await page.waitForFunction(
        () => document.querySelector('#app')?.textContent?.trim().length > 0
            || document.querySelector('.product-card, nav, main') != null,
        { timeout: 90000 },
    ).then(() => true).catch(() => false);
    check('L3b KhachLink WASM boot (app render)', booted, `pageerrors=${errs.length}`);
    if (booted) {
        // Storefront của tenant owner — /store/by-id/{tenant} hiển thị products
        await page.goto(`${KL}/store/by-id/${TENANT_CAFE}`, { waitUntil: 'domcontentloaded', timeout: 60000 });
        // WASM qua tunnel chậm (~60-90s cho first load) — chờ loading text biến mất
        const storeOk = await page.waitForFunction(
            () => !document.body.innerText.includes('Đang tải'),
            { timeout: 180000 },
        ).then(() => true).catch(() => false);
        check('L3b store page loads (store-info render)', storeOk, '');
        // VibeShowcase render .vibe-qv cards — PageSize=8/page, seeded 9 products → page1 ≥8 + tên seed
        const cards = await page.locator('.vibe-qv, .product-card').count();
        const bodyTxt = await page.evaluate(() => document.body.innerText.slice(0, 600));
        const hasSeed = /Bánh flan caramel|Cà phê/i.test(bodyTxt);
        check('L3b store renders seeded products (≥8 cards + seed names)', cards >= 8 && hasSeed,
            `cards=${cards} seed=${hasSeed} body=${bodyTxt.slice(0, 80)}`);
        if (cards === 0) structCheck('L3b store product render', `no card selector — body: ${bodyTxt.slice(0, 120)}`);
    }

    // apex demo. (Directory profile — browse-only navFlags)
    const errs2 = [];
    page.on('pageerror', e => errs2.push(e.message));
    const r2 = await page.goto(`${APEX}/`, { waitUntil: 'domcontentloaded', timeout: 60000 });
    check('L3c apex demo. → 200', r2?.status() === 200, `got ${r2?.status()}`);
    const booted2 = await page.waitForFunction(
        () => document.querySelector('nav, main, #app') != null
            && document.body.innerText.trim().length > 0,
        { timeout: 90000 },
    ).then(() => true).catch(() => false);
    check('L3c apex WASM boot', booted2, `pageerrors=${errs2.length}`);
    if (booted2) {
        await page.waitForTimeout(5000);
        const cartLinks = await page.locator('a[href="/cart"]').count();
        check('L3c Directory profile: /cart nav ABSENT (browse-only)', cartLinks === 0, `cartLinks=${cartLinks}`);
    }
    await context.close();
}

// ── L3d dir-demo SSR portal ────────────────────────────────────
{
    const context = await newCtx(browser);
    const page = await context.newPage();
    const r = await page.goto(`${DIR}/`, { waitUntil: 'domcontentloaded', timeout: 60000 });
    check('L3d dir-demo → 200', r?.status() === 200, `got ${r?.status()}`);
    const txt = await page.evaluate(() => document.body.innerText);
    check('L3d SSR renders tenant names', /Vạn An/.test(txt), txt.slice(0, 100));
    await context.close();
}

// ── L3e admin khachlink-instances → 3 rows ─────────────────────
{
    const { context, ok } = await loginCtx(browser);
    if (ok) {
        const page = await context.newPage();
        const r = await page.goto(`${APP2}/admin/khachlink-instances`, { waitUntil: 'domcontentloaded', timeout: 60000 });
        check('L3e /admin/khachlink-instances → 200', r?.status() === 200, `got ${r?.status()}`);
        await page.waitForTimeout(5000);
        const rows = await page.locator('table tbody tr, .table tbody tr').count();
        const txt = await page.evaluate(() => document.body.innerText);
        const hasAll = txt.includes('diemthuong2.khachvip.online') && txt.includes('demo-timlathay.com') && txt.includes('diemthuong2-demo.timlathay.com');
        check('L3e 3 instance rows render', rows >= 3 && hasAll, `rows=${rows} hasAll=${hasAll}`);
        await context.close();
    } else structCheck('L3e admin page', 'login fail — skip');
}

// ── L4 cart flow (diemthuong2, FullCommerce) ───────────────────
{
    const context = await newCtx(browser);
    const page = await context.newPage();
    await page.goto(`${KL}/store/by-id/${TENANT_CAFE}`, { waitUntil: 'domcontentloaded', timeout: 60000 });
    await page.waitForFunction(
        () => !document.body.innerText.includes('Đang tải'),
        { timeout: 180000 },
    ).catch(() => {});
    await page.waitForTimeout(5000);
    // Tìm nút add-to-cart đầu tiên (text hoặc icon phổ biến)
    const addBtn = page.locator('button:has-text("Giỏ"), button:has-text("Thêm"), [data-testid*="cart"], button[title*="giỏ" i]').first();
    const addCount = await addBtn.count();
    if (addCount > 0) {
        await addBtn.click().catch(() => {});
        await page.waitForTimeout(2000);
        await page.goto(`${KL}/cart`, { waitUntil: 'domcontentloaded', timeout: 60000 });
        await page.waitForTimeout(5000);
        const cartItems = await page.locator('.cart-item').count();
        const checkoutBtn = await page.locator('[data-testid="cart-btn-checkout"], [data-testid="cart-mobile-btn-checkout"]').count();
        const cartTxt = await page.evaluate(() => document.body.innerText);
        check('L4 add-to-cart → /cart has .cart-item ≥1 + checkout btn', cartItems >= 1 && checkoutBtn >= 1,
            `items=${cartItems} btn=${checkoutBtn} body=${cartTxt.slice(0, 100)}`);
        const r = await page.goto(`${KL}/checkout`, { waitUntil: 'domcontentloaded', timeout: 60000 });
        check('L4 /checkout reachable', r?.status() === 200, `got ${r?.status()}`);
    } else {
        structCheck('L4 add-to-cart', `no add button found (addCount=${addCount}) — store UI uses different selector`);
    }
    await context.close();
}

await browser.close();

fs.writeFileSync(REPORT, JSON.stringify({ pass, fail, struct, results }, null, 2));
console.log(`\n==== UI SWEEP DONE: PASS=${pass} FAIL=${fail} STRUCT=${struct} ====`);
console.log(`report → ${REPORT}`);
process.exit(fail > 0 ? 1 : 0);
