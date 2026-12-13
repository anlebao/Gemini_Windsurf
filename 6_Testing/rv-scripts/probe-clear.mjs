import { chromium } from 'playwright';
const b = await chromium.launch({ args: ['--host-resolver-rules=MAP timlathay.com 136.85.94.119, MAP *.timlathay.com 136.85.94.119, MAP *.khachvip.online 136.85.94.119'] });
const p = await b.newPage({ ignoreHTTPSErrors: true });
await p.goto('https://timlathay.com', { waitUntil: 'domcontentloaded' });
await p.waitForSelector('.vanan-ai-widget .vanan-ai-bubble-btn', { timeout: 90000 });
const t0 = Date.now();
while (Date.now() - t0 < 120000) {
  await p.click('.vanan-ai-widget .vanan-ai-bubble-btn', { timeout: 3000 }).catch(() => {});
  if (await p.locator('.vanan-ai-panel').isVisible().catch(() => false)) break;
  await p.waitForTimeout(2000);
}
console.log('panel open', Date.now());
// send chat
await p.locator('.vanan-ai-panel input').first().fill('Xin chào');
await p.locator('button.vanan-ai-send').first().click();
await p.waitForFunction(() => {
  const b = document.querySelectorAll('.vanan-ai-msg-assistant .vanan-ai-bubble');
  return b.length && b[b.length-1].innerText.trim().length > 10;
}, { timeout: 90000 });
console.log('reply arrived; msgs=', await p.locator('.vanan-ai-msg').count());
// clear
await p.locator("[data-testid='btn-clear-chat']").click();
await p.waitForTimeout(3000);
console.log('after clear msgs=', await p.locator('.vanan-ai-msg').count());
const html = await p.locator('.vanan-ai-msg').first().evaluate(el => el.outerHTML.slice(0, 900)).catch(() => 'none');
console.log('first msg:', html);
console.log('welcome?', await p.locator('.vanan-ai-welcome').count());
await b.close();
