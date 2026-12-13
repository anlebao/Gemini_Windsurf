import { chromium } from 'playwright';
const b = await chromium.launch({ args: ['--host-resolver-rules=MAP timlathay.com 136.85.94.119, MAP *.timlathay.com 136.85.94.119, MAP *.khachvip.online 136.85.94.119'] });
const p = await b.newPage({ ignoreHTTPSErrors: true });
p.on('console', m => { if (m.type() === 'error') console.log('[err]', m.text().slice(0, 160)); });
await p.goto('https://timlathay.com', { waitUntil: 'domcontentloaded' });
await p.waitForSelector('.vanan-ai-widget .vanan-ai-bubble-btn', { timeout: 90000 });
console.log('bubble found', Date.now());
for (let i = 0; i < 10; i++) {
  const t = Date.now();
  try { await p.click('.vanan-ai-widget .vanan-ai-bubble-btn', { timeout: 5000 }); console.log(`click ${i} ok ${Date.now()-t}ms`); }
  catch (e) { console.log(`click ${i} fail ${Date.now()-t}ms: ${e.message.split('\n')[0].slice(0,120)}`); }
  const vis = await p.locator('.vanan-ai-panel').isVisible().catch(() => false);
  console.log(`panel visible=${vis}`);
  if (vis) break;
  await p.waitForTimeout(2000);
}
console.log('reconnect modal:', await p.locator('#components-reconnect-modal').getAttribute('class').catch(() => 'none'));
await b.close();
