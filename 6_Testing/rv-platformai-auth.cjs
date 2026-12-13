// Task AI-P12 RV — storageStates for /admin/platform-ai/* + /admin/tenant-ai/knowledge.
// rv-sysadmin@vanan.vn = disposable RV account (temp bcrypt set via VPS sqlite per
// runtime-verification.md RV-ops; hash re-randomized at window close).
const { chromium } = require('@playwright/test');

const APP2 = 'https://app2.khachvip.online';
const TENANT_ID = 'e2d91cdf-d3c4-4399-b96e-e772a7a41630'; // An Tâm pilot
const MAP = 'MAP app2.khachvip.online 136.85.94.119, MAP api2.khachvip.online 136.85.94.119, ' +
  'MAP api.khachvip.online 136.85.94.119, MAP khachvip.online 136.85.94.119, MAP www2.khachvip.online 136.85.94.119';

(async () => {
  const browser = await chromium.launch({ headless: true, args: ['--host-resolver-rules=' + MAP] });
  const context = await browser.newContext({ ignoreHTTPSErrors: true });

  const login = await context.request.post(`${APP2}/api/platform/login`, {
    data: { Username: 'rv-sysadmin@vanan.vn', Password: 'rvP12test' },
    headers: { 'Content-Type': 'application/json' },
  });
  if (!login.ok()) { console.error(`Login thất bại: ${login.status()} ${await login.text()}`); process.exit(1); }
  console.log('Login rv-sysadmin OK');

  const page = await context.newPage();
  const r1 = await page.goto(`${APP2}/sitemap`, { waitUntil: 'networkidle', timeout: 60000 });
  console.log(`sitemap (sysadmin): ${r1?.status()}`);
  await context.storageState({ path: 'auth/rv-platformai-admin.json' });
  console.log('saved auth/rv-platformai-admin.json');

  // impersonate An Tâm → tenant-ai knowledge as Owner-context
  const imp = await context.request.post(`${APP2}/api/admin/impersonate/${TENANT_ID}`);
  if (!imp.ok()) { console.error(`Impersonate failed: ${imp.status()}`); process.exit(1); }
  const r2 = await page.goto(`${APP2}/dashboard`, { waitUntil: 'networkidle', timeout: 60000 });
  console.log(`dashboard (impersonated): ${r2?.status()}`);
  await context.storageState({ path: 'auth/rv-tenantai-admin.json' });
  console.log('saved auth/rv-tenantai-admin.json');
  await browser.close();
})().catch((e) => { console.error(e); process.exit(1); });
