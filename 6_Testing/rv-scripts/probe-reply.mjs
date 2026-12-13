import { chromium } from 'playwright';
const b = await chromium.launch({ args: ['--host-resolver-rules=MAP timlathay.com 136.85.94.119, MAP *.timlathay.com 136.85.94.119, MAP *.khachvip.online 136.85.94.119'] });
const p = await b.newPage({ ignoreHTTPSErrors: true });
const reqs = [];
p.on('response', r => { if (r.url().includes('concierge') || r.url().includes('/ai') || r.url().includes('chat')) reqs.push(`${r.status()} ${r.url().slice(0,120)}`); });
await p.goto('https://timlathay.com', { waitUntil: 'domcontentloaded' });
await p.waitForSelector('.vanan-ai-widget .vanan-ai-bubble-btn', { timeout: 90000 });
const t0 = Date.now();
while (Date.now() - t0 < 120000) {
  await p.click('.vanan-ai-widget .vanan-ai-bubble-btn', { timeout: 3000 }).catch(() => {});
  if (await p.locator('.vanan-ai-panel').isVisible().catch(() => false)) break;
  await p.waitForTimeout(2000);
}
await p.waitForTimeout(5000);
const before = await p.locator('.vanan-ai-msg').count();
console.log('msgs before send:', before);
await p.locator('.vanan-ai-panel input').first().fill('Xin chào');
const t1 = Date.now();
await p.locator('button.vanan-ai-send').click();
for (let i = 0; i < 30; i++) {
  await p.waitForTimeout(4000);
  const n = await p.locator('.vanan-ai-msg').count();
  if (n >= before + 2) { console.log('reply at', ((Date.now()-t1)/1000).toFixed(1), 's'); break; }
  if (i % 5 === 4) console.log(`  ${((Date.now()-t1)/1000).toFixed(0)}s msgs=${n}`);
}
console.log('chat-ish reqs:', reqs.slice(0,10));
await b.close();
