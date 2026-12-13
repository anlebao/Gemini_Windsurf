// NAV-UX Đợt 1 RV SWEEP — sitemap search + Kế Toán sub-groups + naming (post-deploy, prod).
// Sweep-first methodology (.devin/rules/runtime-verification.md): chạy 1 lần, thu TOÀN BỘ FAIL.
//
// Part A — static asset: js/sitemap-filter.js deployed + contains filterSitemap.
// Part B — UI sitemap search (sysadmin cookie): input render, filter realtime, hide cards, no-results.
// Part C — menu structure (impersonate tenant → Owner menus): Kế Toán sub-groups,
//          "Người dùng & Phân quyền", "Sản phẩm" link đơn. Read-only — exit impersonation sau cùng.
//
// Usage: node nav-ux-d1-rv-sweep.mjs

import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from '@playwright/test';

const __dir = path.dirname(fileURLToPath(import.meta.url));
const SHOPERP = process.env.SHOPERP_URL || 'https://app2.khachvip.online';
const ADMIN_USER = process.env.RV_ADMIN_USER || 'sysadmin@vanan.vn';
const ADMIN_PASS = process.env.RV_ADMIN_PASS || '2026@vanan';
const REPORT = path.join(__dir, 'nav-ux-d1-rv-sweep-report.json');

const results = [];
let pass = 0, fail = 0;
function check(name, ok, detail = '') {
    const r = { name, ok: !!ok, detail: String(detail).slice(0, 400) };
    results.push(r);
    if (ok) { pass++; console.log(`[PASS] ${name}`); }
    else { fail++; console.log(`[FAIL] ${name} — ${detail}`); }
}

// ════════════════════════════════════════════════════════════════════════
// PART A — STATIC ASSET
// ════════════════════════════════════════════════════════════════════════
async function sweepStatic() {
    console.log('\n═══ PART A — static asset ═══');
    const res = await fetch(`${SHOPERP}/js/sitemap-filter.js`, { redirect: 'manual' });
    const text = await res.text();
    check('A1 sitemap-filter.js → 200', res.status === 200, `got ${res.status}`);
    check('A2 contains vanAn.filterSitemap', text.includes('vanAn.filterSitemap'), `len=${text.length}`);
    check('A3 contains NFD normalize (bỏ dấu)', text.includes('normalize'), 'missing normalize');
}

// ════════════════════════════════════════════════════════════════════════
// PART B — UI SITEMAP SEARCH (sysadmin)
// ════════════════════════════════════════════════════════════════════════
async function sweepUi(browser) {
    console.log('\n═══ PART B — UI sitemap search (sysadmin cookie) ═══');
    const context = await browser.newContext({ bypassCSP: true, ignoreHTTPSErrors: true });
    const page = await context.newPage();
    const consoleErrs = [];
    page.on('console', m => { if (m.type() === 'error') consoleErrs.push(m.text()); });
    page.on('pageerror', e => consoleErrs.push(`[pageerror] ${e.message}`));

    // B1. login cookie
    const login = await context.request.post(`${SHOPERP}/api/platform/login`, {
        data: { Username: ADMIN_USER, Password: ADMIN_PASS },
        headers: { 'Content-Type': 'application/json' },
    });
    check('B1 login sysadmin → 2xx', login.ok(), `got ${login.status()}`);
    if (!login.ok()) { await context.close(); return context; }

    // B2. sitemap page
    const r2 = await page.goto(`${SHOPERP}/sitemap`, { waitUntil: 'networkidle', timeout: 60000 });
    check('B2 /sitemap → 200', r2?.status() === 200, `got ${r2?.status()}`);
    await page.waitForTimeout(3000); // Blazor Server settle

    // B3. search input renders
    check('B3 sitemap-search input', await page.locator('[data-testid="sitemap-search"]').count() === 1);

    // B4. no-results element present + hidden by default
    const noRes = page.locator('[data-testid="sitemap-no-results"]');
    check('B4 sitemap-no-results hidden default',
        await noRes.count() === 1 && !(await noRes.isVisible()),
        `count=${await noRes.count()} visible=${await noRes.isVisible().catch(() => 'err')}`);

    // B5. JS function loaded
    const fnType = await page.evaluate(() => typeof (window.vanAn || {}).filterSitemap);
    check('B5 window.vanAn.filterSitemap loaded', fnType === 'function', `typeof=${fnType}`);

    const countLinks = () => page.evaluate(() => {
        const links = [...document.querySelectorAll('.sitemap-link')];
        return {
            total: links.length,
            visible: links.filter(l => l.style.display !== 'none').length,
            hidden: links.filter(l => l.style.display === 'none').length,
        };
    });
    const base = await countLinks();
    check('B6 baseline links > 0', base.total > 0, `total=${base.total}`);

    // B7. filter "tenant" (platform-level link sysadmin vẫn thấy — POS giờ đã gate
    // khỏi sysadmin nên không dùng "pos" làm query nữa) — subset visible, rest hidden
    await page.locator('[data-testid="sitemap-search"]').fill('tenant');
    await page.waitForTimeout(800);
    const afterPos = await countLinks();
    check('B7 filter "tenant" hides non-matching', afterPos.visible > 0 && afterPos.hidden > 0,
        JSON.stringify(afterPos));
    const posMismatch = await page.evaluate(() => {
        const norm = s => (s || '').toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/[đĐ]/g, 'd');
        return [...document.querySelectorAll('.sitemap-link')]
            .filter(l => l.style.display !== 'none')
            .filter(l => !norm(l.textContent).includes('tenant')).length;
    });
    check('B7b every visible link matches "tenant"', posMismatch === 0, `mismatch=${posMismatch}`);

    // B8. nonsense query → all links + all cards hidden, no-results shown
    await page.locator('[data-testid="sitemap-search"]').fill('zzzzxxx999');
    await page.waitForTimeout(800);
    const afterNone = await countLinks();
    const cardsHidden = await page.evaluate(() =>
        [...document.querySelectorAll('.vanan-card')].filter(c => c.style.display === 'none').length);
    const cardsTotal = await page.locator('.vanan-card').count();
    check('B8 nonsense → 0 links visible', afterNone.visible === 0, JSON.stringify(afterNone));
    check('B8b nonsense → all cards hidden', cardsHidden === cardsTotal && cardsTotal > 0,
        `hidden=${cardsHidden}/${cardsTotal}`);
    check('B8c no-results visible', await page.locator('[data-testid="sitemap-no-results"]').isVisible());

    // B9. clear → restore all
    await page.locator('[data-testid="sitemap-search"]').fill('');
    await page.waitForTimeout(800);
    const restored = await countLinks();
    check('B9 clear → all links visible', restored.visible === restored.total, JSON.stringify(restored));
    check('B9b no-results hidden again', !(await page.locator('[data-testid="sitemap-no-results"]').isVisible()));

    // B11. SystemAdmin chưa impersonate: link tenant-level KHÔNG render trong DOM
    // (không phải chỉ "ẩn" — AuthorizeView đã bỏ SystemAdmin khỏi tenant gates)
    const tenantLeak = await page.evaluate(() => {
        const ids = ['link-kitchen-display', 'link-pos', 'link-orders-list',
            'link-einvoice-dashboard', 'link-financial-dashboard'];
        return ids.filter(id => document.querySelector(`[data-testid="${id}"]`) !== null);
    });
    check('B11 sysadmin sitemap: 0 tenant links trong DOM', tenantLeak.length === 0,
        `leaked=${tenantLeak.join(',') || 'none'}`);

    // B12. GET /kitchen trực tiếp → bị chặn (KitchenAccess không còn SystemAdmin)
    // → server 302 về /access-denied (AccessDeniedPath — trang Blazor 403 thật)
    await page.goto(`${SHOPERP}/kitchen`, { waitUntil: 'networkidle', timeout: 60000 });
    await page.waitForTimeout(2500);
    const kitchenBlocked = page.url().toLowerCase().includes('access-denied')
        && (await page.locator('[data-testid="kitchen-display"], .kitchen-display').count()) === 0;
    check('B12 sysadmin /kitchen → access-denied', kitchenBlocked, `url=${page.url()}`);

    await page.goto(`${SHOPERP}/sitemap`, { waitUntil: 'networkidle', timeout: 60000 });
    await page.waitForTimeout(1500);
    await page.screenshot({ path: path.join(__dir, 'nav-ux-d1-sitemap.png'), fullPage: true });

    // B10. zero console errors
    check('B10 zero console errors', consoleErrs.length === 0,
        consoleErrs.slice(0, 3).join(' | ') || 'none');

    return context;
}

// ════════════════════════════════════════════════════════════════════════
// PART C — MENU STRUCTURE (impersonate → Owner menus)
// ════════════════════════════════════════════════════════════════════════
async function sweepMenu(browser) {
    console.log('\n═══ PART C — menu structure (impersonate Owner) ═══');
    const context = await browser.newContext({ bypassCSP: true, ignoreHTTPSErrors: true });
    const page = await context.newPage();
    const consoleErrs = [];
    page.on('pageerror', e => consoleErrs.push(`[pageerror] ${e.message}`));

    const login = await context.request.post(`${SHOPERP}/api/platform/login`, {
        data: { Username: ADMIN_USER, Password: ADMIN_PASS },
        headers: { 'Content-Type': 'application/json' },
    });
    check('C1 login sysadmin → 2xx', login.ok(), `got ${login.status()}`);
    if (!login.ok()) { await context.close(); return; }

    // C2. lấy tenant GUID đầu tiên từ /admin/tenants (detail link /admin/tenants/{guid})
    await page.goto(`${SHOPERP}/admin/tenants`, { waitUntil: 'networkidle', timeout: 60000 });
    await page.waitForTimeout(3000);
    const tenantId = await page.evaluate(() => {
        const a = [...document.querySelectorAll('a[href]')]
            .map(a => a.getAttribute('href'))
            .map(h => (h || '').match(/\/admin\/tenants\/([0-9a-f-]{36})/i))
            .find(m => m);
        return a ? a[1] : null;
    });
    check('C2 tenant GUID found on /admin/tenants', !!tenantId, `id=${tenantId}`);
    if (!tenantId) { await context.close(); return; }

    // C3. impersonate → Owner menus
    const imp = await context.request.post(`${SHOPERP}/api/admin/impersonate/${tenantId}`);
    check('C3 impersonate → 2xx', imp.ok(), `got ${imp.status()}`);

    await page.goto(`${SHOPERP}/sitemap`, { waitUntil: 'networkidle', timeout: 60000 });
    await page.waitForTimeout(3000);
    const nav = page.locator('nav.vanan-navigation');
    check('C4 sidebar nav renders', await nav.count() >= 1, `navs=${await nav.count()}`);

    // C5. "Kế Toán" group chứa sub-groups "Phiếu chứng từ" + "Kỳ & Cấu hình" (nested details/summary)
    // innerText = '' cho summary bên trong <details> đang đóng → mở hết trước khi đọc label
    await page.evaluate(() =>
        document.querySelectorAll('nav.vanan-navigation details').forEach(d => { d.open = true; }));
    await page.waitForTimeout(300);
    const summaries = await page.locator('nav.vanan-navigation summary').allInnerTexts();
    const summaryTrim = summaries.map(s => s.trim());
    check('C5 sub-group "Phiếu chứng từ"', summaryTrim.some(s => s.includes('Phiếu chứng từ')),
        `summaries=${summaryTrim.join(' | ').slice(0, 300)}`);
    check('C5b sub-group "Kỳ & Cấu hình"', summaryTrim.some(s => s.includes('Kỳ & Cấu hình')), '');
    check('C5c nested = subitem--group (không phẳng)',
        await page.locator('nav.vanan-navigation li.vanan-navigation__subitem--group').count() >= 2,
        `nestedGroups=${await page.locator('nav.vanan-navigation li.vanan-navigation__subitem--group').count()}`);

    // C6. sub-group children đúng URL
    const sublinks = await page.locator('nav.vanan-navigation a.vanan-navigation__sublink').evaluateAll(
        els => els.map(e => e.getAttribute('href')));
    check('C6 voucher group có /accounting/revenue', sublinks.includes('/accounting/revenue'), '');
    check('C6b voucher group có /accounting/purchase-receipts', sublinks.includes('/accounting/purchase-receipts'), '');
    check('C6c period group có /accounting/import', sublinks.includes('/accounting/import'), '');
    check('C6d period group có /accounting/period-closing', sublinks.includes('/accounting/period-closing'), '');

    // C7. "Người dùng & Phân quyền" thay "Quản trị" (exact-text, tránh match "Báo Cáo Quản Trị")
    check('C7 "Người dùng & Phân quyền" present', summaryTrim.some(s => s === 'Người dùng & Phân quyền'), '');
    check('C7b old title "Quản trị" gone', !summaryTrim.some(s => s === 'Quản trị'),
        `summaries=${summaryTrim.join(' | ').slice(0, 300)}`);

    // C8. "Sản phẩm" = link đơn top-level (a.vanan-navigation__link, KHÔNG nằm trong details)
    const sanPhamDirect = await page.evaluate(() => {
        const a = [...document.querySelectorAll('nav.vanan-navigation a.vanan-navigation__link')]
            .find(a => (a.getAttribute('href') || '') === '/products');
        return !!a;
    });
    check('C8 "Sản phẩm" direct top-level link /products', sanPhamDirect, '');

    // C9. exit impersonation (cleanup)
    const exit = await context.request.post(`${SHOPERP}/api/admin/exit-impersonation`);
    check('C9 exit-impersonation → 2xx', exit.ok(), `got ${exit.status()}`);

    await page.screenshot({ path: path.join(__dir, 'nav-ux-d1-menu.png'), fullPage: true });
    check('C10 zero pageerrors', consoleErrs.length === 0, consoleErrs.slice(0, 3).join(' | ') || 'none');
    await context.close();
}

// ════════════════════════════════════════════════════════════════════════
const browser = await chromium.launch({ headless: true });
try {
    await sweepStatic();
    const ctx = await sweepUi(browser);
    await ctx.close();
    await sweepMenu(browser);
} finally {
    await browser.close();
}

fs.writeFileSync(REPORT, JSON.stringify({ pass, fail, total: pass + fail, results }, null, 2));
console.log(`\n═══ NAV-UX ĐỢT 1 RV SWEEP: ${pass}/${pass + fail} PASS (${fail} FAIL) — report: ${REPORT}`);
process.exit(fail === 0 ? 0 : 1);
