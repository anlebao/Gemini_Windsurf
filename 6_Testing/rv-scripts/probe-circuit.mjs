import { chromium } from 'playwright';
const b = await chromium.launch({ args: ['--host-resolver-rules=MAP timlathay.com 136.85.94.119, MAP *.timlathay.com 136.85.94.119, MAP *.khachvip.online 136.85.94.119'] });
const p = await b.newPage({ ignoreHTTPSErrors: true });
let wsFrames = { recv: 0, sent: 0 };
p.on('websocket', ws => {
  console.log('WS open:', ws.url().slice(0, 80));
  ws.on('framereceived', () => wsFrames.recv++);
  ws.on('framesent', () => wsFrames.sent++);
  ws.on('close', () => console.log('WS CLOSE at', new Date().toISOString().slice(11,19)));
});
await p.goto('https://timlathay.com', { waitUntil: 'domcontentloaded' });
await p.waitForSelector('.vanan-ai-widget .vanan-ai-bubble-btn', { timeout: 90000 });
const t0 = Date.now();
while (Date.now() - t0 < 120000) {
  await p.click('.vanan-ai-widget .vanan-ai-bubble-btn', { timeout: 3000 }).catch(() => {});
  if (await p.locator('.vanan-ai-panel').isVisible().catch(() => false)) break;
  await p.waitForTimeout(2000);
}
console.log('panel open; modal class=', await p.locator('#components-reconnect-modal').getAttribute('class').catch(()=>'none'));
// quan sát 90s: ws frames + modal state mỗi 15s
for (let i = 0; i < 6; i++) {
  await p.waitForTimeout(15000);
  const modal = await p.locator('#components-reconnect-modal').getAttribute('class').catch(() => 'gone');
  console.log(`t+${(i+1)*15}s frames sent=${wsFrames.sent} recv=${wsFrames.recv} modal=${modal}`);
}
await b.close();
