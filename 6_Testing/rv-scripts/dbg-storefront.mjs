import { chromium } from 'playwright';
const b = await chromium.launch();
const page = await (await b.newContext({ permissions: ['microphone'] })).newPage();
await page.goto('https://commienphi.timlathay.com/store/an-tam', { waitUntil:'domcontentloaded' });
await page.waitForTimeout(8000);
console.log('store-search-input:', await page.locator('#store-search-input').count());
console.log('store-search-mic:', await page.locator('.store-search-mic, button.store-search-mic').count());
console.log('any voice mic:', await page.locator('button[aria-label*="giọng nói"]').count());
await b.close();
