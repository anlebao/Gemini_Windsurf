import { chromium } from 'playwright';
const b = await chromium.launch({ args: ['--host-resolver-rules=MAP timlathay.com 136.85.94.119, MAP *.timlathay.com 136.85.94.119, MAP *.khachvip.online 136.85.94.119'] });
const p = await b.newPage({ ignoreHTTPSErrors: true });
p.on('console', m => { if (m.type() === 'error' || m.type() === 'warning') console.log('[con]', m.type(), m.text().slice(0,140)); });
p.on('pageerror', e => console.log('[pageerr]', String(e).slice(0,200)));
await p.goto('https://timlathay.com', { waitUntil: 'domcontentloaded' });
await p.waitForSelector('.vanan-ai-widget .vanan-ai-bubble-btn', { timeout: 90000 });
const t0 = Date.now();
while (Date.now() - t0 < 120000) {
  await p.click('.vanan-ai-widget .vanan-ai-bubble-btn', { timeout: 3000 }).catch(() => {});
  if (await p.locator('.vanan-ai-panel').isVisible().catch(() => false)) break;
  await p.waitForTimeout(2000);
}
await p.waitForTimeout(5000);
const dump = async tag => {
  const items = await p.locator('.vanan-ai-msg').evaluateAll(els => els.map(e => e.className + ' | ' + e.innerText.slice(0,60).replace(/\n/g,' ')));
  console.log(tag, JSON.stringify(items));
};
await dump('before');
await p.locator('.vanan-ai-panel input').first().fill('Xin chào');
await p.locator('button.vanan-ai-send').click();
await p.waitForTimeout(15000);
await dump('t+15s');
await p.waitForTimeout(30000);
await dump('t+45s');
console.log('modal:', await p.locator('#components-reconnect-modal').getAttribute('class').catch(()=>'gone'));
console.log('sending disabled?', await p.locator('.vanan-ai-panel input').first().isDisabled());
await b.close();
