import { chromium } from 'playwright';
const b = await chromium.launch();
const page = await (await b.newContext({ viewport: { width: 360, height: 800 } })).newPage();
await page.route('**/api/tenants/*/feature-settings', async route => {
  await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({
    Takeaway_Mode_Enabled: true, QR_TableNumber_Enabled: true, VibeShowcase_Section_Enabled: true,
    Campaign_Section_Enabled: false, GoogleMap_Section_Enabled: false,
    SocialHub_Section_Enabled: false, AIChat_Enabled: false
  })});
});
await page.goto('https://commienphi.timlathay.com/store/an-tam', { waitUntil: 'domcontentloaded', timeout: 60000 });
await page.waitForTimeout(18000);
const html = await page.locator('.store-page').innerHTML();
console.log('FULL TAG LEN:', html.length);
console.log(html);
console.log('=== Blazor global keys:', await page.evaluate(() => Object.keys(window.Blazor || {}).slice(0, 10)));
console.log('=== _framework loaded:', await page.evaluate(() => !!document.querySelector('script[src*="blazor.webassembly"]') || !!document.querySelector('script[src*="blazor.boot"]')));
await b.close();