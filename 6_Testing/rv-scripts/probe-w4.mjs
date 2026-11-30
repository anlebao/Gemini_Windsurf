import { chromium } from 'playwright';
const b = await chromium.launch();
const page = await (await b.newContext({ viewport: { width: 360, height: 800 } })).newPage();
page.on('request', r => { if (r.url().includes('customer-preferences')) console.log('REQ:', r.url()); });
page.on('response', r => { if (r.url().includes('customer-preferences')) console.log('RESP:', r.status(), r.url()); });

await page.route('**/api/tenants/*/feature-settings', async route => {
  await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({
    Takeaway_Mode_Enabled: true, QR_TableNumber_Enabled: true, VibeShowcase_Section_Enabled: true,
    Campaign_Section_Enabled: false, GoogleMap_Section_Enabled: false, SocialHub_Section_Enabled: false, AIChat_Enabled: false
  })});
});
await page.route('**/shoperp/api/products**', async route => {
  await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify([
    { productId: '11111111-1111-1111-1111-111111111111', tenantId: 'e2d91cdf-d3c4-4399-b96e-e772a7a41630', name: 'Cà phê sữa', price: 25000, category: 'Cà phê', isActive: true, vatRate: 0.1 }
  ])});
});
await page.route('**/api/customer-preferences/me**', async route => {
  console.log('MOCK HIT:', route.request().url());
  await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ preferences: [{ productId: '11111111-1111-1111-1111-111111111111', productName: 'Cà phê sữa', latestNote: 'ít cà phê', orderCount: 3, confidence: 'high' }] }) });
});

await page.goto('https://commienphi.timlathay.com/store/an-tam', { waitUntil: 'domcontentloaded', timeout: 60000 });
await page.waitForTimeout(15000);
await page.locator('.takeaway-menu-row').first().click();
await page.waitForTimeout(3000);
console.log('memory chip:', await page.locator('[data-testid="takeaway-memory-chip"]').count());
await b.close();