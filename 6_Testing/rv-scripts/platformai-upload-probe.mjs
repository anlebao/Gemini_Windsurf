// Probe: why doesn't file upload fill the textarea on prod?
import { chromium } from 'playwright';

const MAP = 'MAP app2.khachvip.online 136.85.94.119, MAP api2.khachvip.online 136.85.94.119, MAP api.khachvip.online 136.85.94.119';
const browser = await chromium.launch({ headless: true, args: ['--host-resolver-rules=' + MAP] });
const context = await browser.newContext({ storageState: 'auth/rv-platformai-admin.json', ignoreHTTPSErrors: true });
const page = await context.newPage();
page.on('console', m => { if (m.type() === 'error' || m.type() === 'warning') console.log('CONSOLE', m.type(), m.text().slice(0, 300)); });
page.on('pageerror', e => console.log('PAGEERROR', String(e).slice(0, 300)));

await page.goto('https://app2.khachvip.online/admin/platform-ai/knowledge', { waitUntil: 'networkidle', timeout: 60000 });
await page.getByTestId('tab-add').click();
await page.waitForSelector('[data-testid="input-doc-file"]', { timeout: 15000 });
await page.setInputFiles('[data-testid="input-doc-file"]', { name: 'probe.txt', mimeType: 'text/plain', buffer: Buffer.from('probe content 123', 'utf-8') });
await page.waitForTimeout(8000);
console.log('content value:', JSON.stringify(await page.locator('[data-testid="input-doc-content"]').inputValue().catch(() => '<no el>')));
console.log('title value:', JSON.stringify(await page.locator('[data-testid="input-doc-title"]').inputValue().catch(() => '<no el>')));
const alerts = await page.locator('.alert').allTextContents().catch(() => []);
console.log('alerts:', alerts.map(a => a.trim().slice(0, 200)));
const reading = await page.locator('text=Đang đọc file').count();
console.log('reading-indicator:', reading);
await browser.close();
