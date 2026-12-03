// Probe: tại sao Blazor WASM không mount trên /guard/ — capture console/pageerror/network.
import { chromium } from 'playwright';

const APP = process.env.GUARDAPP_URL || 'https://timlathay.com/guard';
const browser = await chromium.launch();
const page = await browser.newPage();

page.on('console', m => console.log(`[console:${m.type()}]`, m.text().slice(0, 300)));
page.on('pageerror', e => console.log('[pageerror]', String(e).slice(0, 500)));
page.on('requestfailed', r => console.log('[reqfail]', r.url(), '-', r.failure()?.errorText));
page.on('response', r => {
    const u = r.url();
    if ((u.includes('_framework') || u.includes('.wasm') || u.includes('blazor')) && r.status() !== 200)
        console.log('[bad-status]', r.status(), u.slice(0, 140));
});

console.log('GOTO', `${APP}/pair`);
await page.goto(`${APP}/pair`, { waitUntil: 'domcontentloaded', timeout: 60000 }).catch(e => console.log('goto err', e.message));

// Poll Blazor mount state every 5s up to 60s
for (let i = 0; i < 12; i++) {
    await page.waitForTimeout(5000);
    const state = await page.evaluate(() => ({
        card: document.querySelectorAll('.vanan-card').length,
        boot: document.querySelectorAll('.guard-boot').length,
        scripts: [...document.scripts].map(s => s.src).filter(Boolean),
    }));
    console.log(`t+${(i + 1) * 5}s card=${state.card} boot=${state.boot}`);
    if (state.card > 0) break;
}

await browser.close();
