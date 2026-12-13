import { chromium } from 'playwright';
const b = await chromium.launch({ args: ['--host-resolver-rules=MAP timlathay.com 136.85.94.119, MAP *.timlathay.com 136.85.94.119, MAP *.khachvip.online 136.85.94.119'] });
const p = await b.newPage({ ignoreHTTPSErrors: true });
p.on('console', m => { if (m.type() === 'error') console.log('[err]', m.text().slice(0, 140)); });
await p.goto('https://timlathay.com', { waitUntil: 'domcontentloaded' });
await p.waitForSelector('.vanan-ai-widget .vanan-ai-bubble-btn', { timeout: 90000 });
const t0 = Date.now();
while (Date.now() - t0 < 120000) {
  await p.click('.vanan-ai-widget .vanan-ai-bubble-btn', { timeout: 3000 }).catch(() => {});
  if (await p.locator('.vanan-ai-panel').isVisible().catch(() => false)) break;
  await p.waitForTimeout(2000);
}
console.log('panel open');
// đợi circuit ổn định + history load xong
await p.waitForTimeout(8000);
console.log('session=', await p.evaluate(() => localStorage.getItem('vanan_concierge_session')));
console.log('msgs=', await p.locator('.vanan-ai-msg').count());
// click clear — đợi 5s rồi đo lại
await p.locator("[data-testid='btn-clear-chat']").click();
await p.waitForTimeout(5000);
console.log('after: msgs=', await p.locator('.vanan-ai-msg').count(),
            'welcome=', await p.locator('.vanan-ai-welcome').count(),
            'session=', await p.evaluate(() => localStorage.getItem('vanan_concierge_session')));
const html = await p.locator('.vanan-ai-msg').first().evaluate(el => el.outerHTML.slice(0, 300)).catch(() => 'none');
console.log('first msg:', html.replace(/\s+/g,' '));
await b.close();
