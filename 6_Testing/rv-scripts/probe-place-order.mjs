import { chromium } from 'playwright';
const b = await chromium.launch();
const ctx = await b.newContext({ viewport: { width: 390, height: 844 } });
const page = await ctx.newPage();
let captured = null;
page.on('request', r => {
  if (r.url().includes('/api/public/orders') && r.method() === 'POST') {
    try { captured = r.postDataJSON(); } catch {}
  }
});
page.on('response', async r => {
  if (r.url().includes('/api/public/orders') && r.request().method() === 'POST') {
    const body = await r.json().catch(() => null);
    console.log('CHECKOUT RESP:', r.status(), JSON.stringify(body).slice(0, 300));
  }
});

await page.goto('https://diemthuong2.khachvip.online/store/an-tam/order', { waitUntil: 'domcontentloaded', timeout: 90000 });
await page.waitForTimeout(15000);
console.log('takeaway-header:', await page.locator('.takeaway-header').count());
console.log('menu rows:', await page.locator('.takeaway-menu-row').count());
const row = page.locator('.takeaway-menu-row').first();
if (await row.count() > 0) {
  await row.click();
  await page.waitForTimeout(2000);
  const sheet = page.locator('.takeaway-quick-sheet');
  console.log('quick sheet:', await sheet.count());
  const addBtn = page.locator('[data-testid="takeaway-sheet-add"]');
  // NORMAL user click (hit-test) — verify root-cause fix: không còn AiChatWidget/stacking trap
  if (await addBtn.count() > 0) await addBtn.click({ timeout: 5000 });
  await page.waitForTimeout(2500);
  console.log('sheet after add:', await page.locator('.takeaway-quick-sheet').count());
  console.log('cart ls:', await page.evaluate(() => { try { return JSON.parse(localStorage.getItem('vanan_cart') || '{}').items?.length ?? -1; } catch { return -2; } }));
  await page.waitForTimeout(2000);
  const cta = page.locator('.takeaway-order-bar__cta');
  console.log('order bar:', await cta.count());
  if (await cta.count() > 0) { await cta.click({ timeout: 5000 }); } // normal click — verify no overlay block
  await page.waitForTimeout(4000);
  console.log('URL after ĐẶT:', page.url());
  // guest form — điền tên + sđt
  const nameInput = page.locator('input[type="text"], input[type="tel"]').first();
  console.log('form inputs:', await page.locator('input').count());
  await page.locator('input').nth(1).fill('RV Khách').catch(() => {});
  await page.locator('input[type="tel"]').first().fill('0900000111').catch(() => {});
  // submit
  const btns = await page.locator('button').allInnerTexts();
  console.log('buttons:', JSON.stringify(btns.slice(0, 12)));
  const submit = page.locator('button:has-text("Đặt hàng"), button:has-text("Hoàn tất"), button[type="submit"]').first();
  console.log('submit btn:', await submit.count());
  if (await submit.count() > 0) await submit.dispatchEvent('click');
  await page.waitForTimeout(6000);
  console.log('captured payload:', captured ? JSON.stringify({ orderType: captured.orderType, items: captured.items?.map(i => ({ n: i.productName, q: i.quantity, notes: i.notes })) }) : 'NULL');
  console.log('URL after submit:', page.url());
  // tracking — mã lấy đồ
  await page.waitForTimeout(3000);
  console.log('pickup code:', await page.locator('[data-testid="pickup-code"]').innerText().catch(() => 'none'));
} else {
  console.log('NO MENU ROWS — cần kiểm tra products active của An Tâm');
}
await b.close();