// RV W4-V5 — storageState cho customer-context tenant (Test HKD 6aaf19e4) trên prod.
// Clone rv-booking-auth.cjs, output auth/rv-customer-context.json. Pass: RV_PASS env.
const { chromium } = require('@playwright/test');

const APP2 = 'https://app2.khachvip.online';
const TENANT_ID = '6aaf19e4-8b55-48cd-94d7-b61c96a2d66d';
const OUT = 'auth/rv-customer-context.json';

(async () => {
  const browser = await chromium.launch({
    headless: true,
    args: ['--host-resolver-rules=' +
      'MAP app2.khachvip.online 136.85.94.119, MAP api2.khachvip.online 136.85.94.119, ' +
      'MAP api.khachvip.online 136.85.94.119, MAP khachvip.online 136.85.94.119, MAP www2.khachvip.online 136.85.94.119'],
  });
  const context = await browser.newContext({ ignoreHTTPSErrors: true });

  const login = await context.request.post(`${APP2}/api/platform/login`, {
    data: { Username: 'sysadmin@vanan.vn', Password: process.env.RV_PASS || 'vanaN@2027' },
    headers: { 'Content-Type': 'application/json' },
  });
  if (!login.ok()) { console.error(`Login fail: ${login.status()}`); process.exit(1); }
  console.log('Login sysadmin OK');

  const imp = await context.request.post(`${APP2}/api/admin/impersonate/${TENANT_ID}`);
  if (!imp.ok()) { console.error(`Impersonate fail: ${imp.status()} ${await imp.text()}`); process.exit(1); }
  console.log(`Impersonate ${TENANT_ID} OK`);

  const page = await context.newPage();
  await page.goto(`${APP2}/counter/customer-context`, { waitUntil: 'domcontentloaded', timeout: 30000 });
  await page.waitForTimeout(5000);
  await context.storageState({ path: OUT });
  console.log(`Saved ${OUT}`);
  await browser.close();
})();
