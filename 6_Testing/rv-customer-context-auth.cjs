// RV 2026-12-02 — storageState cho Customer Context (ShopERP prod).
// Creds lấy từ .env.test.prod (ADMIN_USERNAME/ADMIN_PASSWORD) — KHÔNG hardcode, KHÔNG in ra log.
// Pattern: rv-booking-auth.cjs (login platform → impersonate tenant → mở dashboard hoàn tất session).
const { chromium } = require('@playwright/test');
const fs = require('fs');

const env = {};
for (const line of fs.readFileSync('.env.test.prod', 'utf8').split(/\r?\n/)) {
  const m = line.match(/^\s*([A-Z0-9_]+)\s*=\s*(.*?)\s*$/);
  if (m && !line.trim().startsWith('#')) env[m[1]] = m[2].replace(/^["']|["']$/g, '');
}

const APP2 = 'https://app2.khachvip.online';
const TENANT_ID = process.argv[2] || '6aaf19e4-8b55-48cd-94d7-b61c96a2d66d'; // Test HKD
const OUT = process.argv[3] || 'auth/rv-customer-context.json';

const USERNAME = process.env.RV_ADMIN_USERNAME || env.ADMIN_USERNAME;
const PASSWORD = process.env.RV_ADMIN_PASSWORD || env.ADMIN_PASSWORD;

(async () => {
  if (!USERNAME || !PASSWORD) {
    console.error('Thiếu credentials (RV_ADMIN_* hoặc ADMIN_* trong .env.test.prod)');
    process.exit(1);
  }

  const browser = await chromium.launch({
    headless: true,
    args: [
      '--host-resolver-rules=' +
        'MAP app2.khachvip.online 136.85.94.119, MAP api2.khachvip.online 136.85.94.119, ' +
        'MAP api.khachvip.online 136.85.94.119, MAP khachvip.online 136.85.94.119, MAP www2.khachvip.online 136.85.94.119',
    ],
  });
  const context = await browser.newContext({ ignoreHTTPSErrors: true });

  const login = await context.request.post(`${APP2}/api/platform/login`, {
    data: { Username: USERNAME, Password: PASSWORD },
    headers: { 'Content-Type': 'application/json' },
  });
  if (!login.ok()) {
    console.error(`Login thất bại: ${login.status()}`);
    process.exit(1);
  }
  console.log('Login platform OK');

  const imp = await context.request.post(`${APP2}/api/admin/impersonate/${TENANT_ID}`);
  if (!imp.ok()) {
    console.error(`Impersonate thất bại: ${imp.status()}`);
    process.exit(1);
  }
  console.log(`Impersonate ${TENANT_ID.slice(0, 8)} OK`);

  const page = await context.newPage();
  const resp = await page.goto(`${APP2}/sitemap`, { waitUntil: 'domcontentloaded', timeout: 60000 });
  console.log(`Sitemap: ${resp?.status()}`);

  await context.storageState({ path: OUT });
  console.log(`StorageState saved: ${OUT}`);
  await browser.close();
})().catch((e) => {
  console.error(e);
  process.exit(1);
});
