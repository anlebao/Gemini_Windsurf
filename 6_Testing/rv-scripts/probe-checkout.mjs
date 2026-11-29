import { chromium } from 'playwright';
const b = await chromium.launch();
const ctx = await b.newContext({ viewport: { width: 360, height: 800 } });
await ctx.addInitScript(() => {
  localStorage.setItem('vanan_cart', JSON.stringify({ items: [{ id: 'aaaa0000-0000-0000-0000-000000000001', productId: '11111111-1111-1111-1111-111111111111', productName: 'Cà phê sữa', description: '', quantity: 1, unitPrice: 25000, vatRate: 0.1, tenantId: 'e2d91cdf-d3c4-4399-b96e-e772a7a41630', tenantName: 'An Tâm', isFree: false, isCharity: false, notes: 'x' }], orderNote: '', orderType: 'TAKEAWAY', tableNumber: null }));
});
const page = await ctx.newPage();
await page.goto('https://diemthuong2.khachvip.online/cart', { waitUntil: 'domcontentloaded', timeout: 60000 });
await page.waitForTimeout(12000);
console.log('URL:', page.url());
console.log('cart items count (DOM .cart-item-row):', await page.locator('.cart-item-row').count());
console.log('empty alert:', await page.getByText('Giỏ hàng của bạn đang trống').count());
console.log('localStorage vanan_cart:', (await page.evaluate(() => localStorage.getItem('vanan_cart')) || '').slice(0, 120));
await b.close();