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
page.on('console', m => { if (m.type() === 'error') errors.push(`console: ${m.text()}`); });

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

// 3. Island: chat widget bubble (AiChatWidget — InteractiveServer, config-driven)
try {
    await page.waitForSelector('.vanan-ai-widget', { timeout: 30000 });
    check('AiChatWidget island interactive', true);
} catch {
    check('AiChatWidget island interactive', false, 'không thấy bubble sau 30s — island circuit chết?');
}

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
await page.waitForSelector('#store-finder-map-data', { timeout: 15000 });
const mapData = await page.locator('#store-finder-map-data').textContent();
check('map JSON embedded', JSON.parse(mapData).stores?.length >= 1);
const geoBtn = await page.locator('[data-geo-template]').count();
check('geo button wired', geoBtn === 1);
await page.waitForSelector('#store-finder-map .leaflet-container', { timeout: 15000 });
check('leaflet map initialized', true);

// 9. /go allowlist — anchor trong card dùng /go (đã check #2); evil host → 400
const goResp = await page.request.get(`${BASE}/go?to=${encodeURIComponent('https://evil.example/x')}`);
check('/go open-redirect blocked', goResp.status() === 400, `status=${goResp.status()}`);

// 10. No JS errors (ignore extension noise / SW)
const realErrors = errors.filter(e =>
    !e.includes('Extension') && !e.includes('runtime.lastError') && !e.includes('message channel'));
check('no page errors', realErrors.length === 0, realErrors.slice(0, 3).join(' | '));

await browser.close();
console.log(`\n${pass} passed, ${fail} failed`);
process.exit(fail ? 1 : 0);
