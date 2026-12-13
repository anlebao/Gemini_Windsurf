// DIR-C1 RV: timlathay.com SSR + islands sau khi tách InteractiveServer.
// Positive-data asserts — không chỉ check status/selector tồn tại.
// Run: node 6_Testing/rv-scripts/directory-ssr-rv.mjs
import { chromium } from 'playwright';

const BASE = process.env.RV_BASE || 'https://timlathay.com';
let pass = 0, fail = 0;
const check = (name, ok, detail = '') => {
    if (ok) { pass++; console.log(`  PASS ${name}`); }
    else { fail++; console.log(`  FAIL ${name} ${detail}`); }
};

const browser = await chromium.launch();
const page = await browser.newPage();
const errors = [];
page.on('pageerror', e => errors.push(`pageerror: ${e.message}`));
page.on('console', m => { if (m.type() === 'error') errors.push(`console[${page.url()}]: ${m.text()}`); });

console.log(`RV — ${BASE} (DIR-C1 SSR islands)`);

// 1. Home SSR — search GET form thật sự submit → URL ?q=
await page.goto(`${BASE}/`, { waitUntil: 'domcontentloaded' });
check('home loads', page.url().startsWith(BASE));
const form = page.locator('form[method="get"][data-learned-scope]');
check('GET search form', await form.count() === 1);

// 2. Form submit → navigation ?q= (không cần circuit)
await page.fill('input[name="q"]', 'trà sữa');
await page.press('input[name="q"]', 'Enter');
await page.waitForURL(/[?&]q=/, { timeout: 15000 });
check('form submit → ?q= URL', /[?&]q=tr/.test(page.url()), page.url());
await page.waitForSelector('.store-card', { timeout: 15000 });
const cards = await page.locator('.store-card').count();
check('SSR results in HTML', cards >= 1, `cards=${cards}`);
const storeHref = await page.locator('.store-card a[href^="/go?to="]').first().getAttribute('href');
check('store card → /go metered link', storeHref !== null && storeHref.includes('&t='), storeHref);

// 3. Island: chat widget (AiChatWidget — InteractiveServer). SSR prerender đã
//    có .vanan-ai-widget markup → phải click bubble để chứng minh circuit sống
//    (ToggleOpen là Blazor handler). Cold-start sau deploy có thể chậm → 60s.
const t0 = Date.now();
let islandLive = false;
try {
    await page.waitForSelector('.vanan-ai-bubble-btn', { timeout: 60000 });
    // Click trong gap prerender→circuit-upgrade là dead click (Blazor không
    // queue) — retry như user thật: click lại cho tới khi panel mở.
    for (let i = 0; i < 8 && !islandLive; i++) {
        await page.click('.vanan-ai-bubble-btn').catch(() => {});
        islandLive = await page.waitForSelector('.vanan-ai-header', { timeout: 3000 })
            .then(() => true).catch(() => false);
    }
} catch { /* no bubble */ }
check('AiChatWidget island interactive', islandLive,
    `bubble không mở panel sau ${((Date.now() - t0) / 1000).toFixed(0)}s — island circuit chết?`);
if (islandLive) console.log(`       (circuit live sau ${((Date.now() - t0) / 1000).toFixed(1)}s)`);

// 4. Island: QR launcher button — markup có ngay, interactive sau circuit
try {
    await page.waitForSelector('button:has-text("Quét mã QR")', { timeout: 10000 });
    check('QrScanLauncher island rendered', true);
} catch {
    check('QrScanLauncher island rendered', false);
}

// 5. Voice button visibility phải khớp vananVoiceInput.isSupported() —
//    directory-ssr.js ẩn nút khi browser không hỗ trợ SR.
const voiceSupported = await page.evaluate(() =>
    window.vananVoiceInput && window.vananVoiceInput.isSupported());
const voiceBtn = page.locator('[data-voice-input]');
const voiceVisible = (await voiceBtn.count()) > 0 &&
    (await voiceBtn.evaluate(el => getComputedStyle(el).display !== 'none'));
check('voice btn visibility matches SR support', voiceVisible === !!voiceSupported,
    `supported=${voiceSupported} visible=${voiceVisible}`);

// 6. Learned-corrections flow — seed localStorage → submit → ?from= + note
await page.evaluate(() => {
    localStorage.setItem('vanan_search_corrections', JSON.stringify({
        v: 1, scopes: { tenant: { 'ca phe': { c: 'cà phê', d: 'cà phê', n: 2, t: Date.now(), s: 'test' } } }
    }));
});
await page.goto(`${BASE}/`, { waitUntil: 'domcontentloaded' });
await page.fill('input[name="q"]', 'ca phe');
await page.press('input[name="q"]', 'Enter');
await page.waitForURL(/[?&]q=/, { timeout: 15000 });
const url = decodeURIComponent(page.url());
check('learned correction rewrite', /[?&]from=/.test(page.url()), url);
check('learned note rendered', await page.locator('.search-learned-note').count() === 1, url);
// Hoàn tác — click undo → forget + search câu gốc
await page.click('.search-learned-undo');
await page.waitForURL(/[?&]q=/, { timeout: 15000 });
const undone = await page.evaluate(() => {
    const root = JSON.parse(localStorage.getItem('vanan_search_corrections'));
    return !root?.scopes?.tenant?.['ca phe'];
});
check('undo forgets correction', undone, decodeURIComponent(page.url()));

// 7. Recent searches — search xong quay lại home → chips render từ localStorage
await page.goto(`${BASE}/?q=ca%20phe`, { waitUntil: 'domcontentloaded' });
// (submit qua URL trực tiếp không chạy submit handler → seed thủ công rồi load home)
await page.evaluate(() => localStorage.setItem('directory_recent_searches', JSON.stringify(['trà sữa', 'cà phê'])));
await page.goto(`${BASE}/`, { waitUntil: 'domcontentloaded' });
await page.waitForSelector('[data-recent-searches]:not([hidden])', { timeout: 5000 });
const recentCount = await page.locator('[data-recent-list] a').count();
check('recent searches rendered', recentCount === 2, `count=${recentCount}`);

// 8. StoreFinder — geo button + radius links + map data (không có geo → fallback keyword)
await page.goto(`${BASE}/stores?q=c%C3%A0%20ph%C3%AA`, { waitUntil: 'domcontentloaded' });
await page.waitForSelector('#store-finder-map-data', { state: 'attached', timeout: 15000 });
const mapData = await page.locator('#store-finder-map-data').textContent();
check('map JSON embedded', JSON.parse(mapData).stores?.length >= 1);
const geoBtn = await page.locator('[data-geo-template]').count();
check('geo button wired', geoBtn === 1);
await page.waitForSelector('#store-finder-map.leaflet-container', { timeout: 15000 });
check('leaflet map initialized', true);

// 9. /go allowlist — anchor trong card dùng /go (đã check #2); evil host → 400
const goResp = await page.request.get(`${BASE}/go?to=${encodeURIComponent('https://evil.example/x')}`);
check('/go open-redirect blocked', goResp.status() === 400, `status=${goResp.status()}`);

// 10. No JS errors — bỏ qua extension noise + SignalR negotiate abort khi
// full-page navigate giữa chừng circuit connect (noise cố hữu của SSR+islands:
// user click link khi island đang negotiate cũng log y hệt; island-connect
// đã được check riêng ở #3/#4).
const realErrors = errors.filter(e =>
    !e.includes('Extension') && !e.includes('runtime.lastError') && !e.includes('message channel')
    && !e.includes('Failed to complete negotiation') && !e.includes('Failed to start the connection'));
check('no page errors', realErrors.length === 0, realErrors.slice(0, 3).join(' | '));

await browser.close();
console.log(`\n${pass} passed, ${fail} failed`);
process.exit(fail ? 1 : 0);
