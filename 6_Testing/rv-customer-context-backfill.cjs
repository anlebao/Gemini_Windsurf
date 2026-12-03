// RV 2026-12-03 — chạy backfill lịch sử giữ xe trên ShopERP production.
// Creds từ .env.test.prod (ADMIN_USERNAME/ADMIN_PASSWORD) — KHÔNG hardcode, KHÔNG in ra log.
// Usage: node rv-customer-context-backfill.cjs <payloadFile.json>
//   payloadFile = { tenantId, visits:[{plate,issuedAtUtc,customerId,vehicleSessionId}] }
// Script impersonate đúng tenant rồi POST /api/customer-context/backfill.
const { chromium } = require('@playwright/test');
const fs = require('fs');
const path = require('path');

const env = {};
for (const line of fs.readFileSync(path.join(__dirname, '.env.test.prod'), 'utf8').split(/\r?\n/)) {
  const m = line.match(/^\s*([A-Z0-9_]+)\s*=\s*(.*?)\s*$/);
  if (m && !line.trim().startsWith('#')) env[m[1]] = m[2].replace(/^["']|["']$/g, '');
}

const APP2 = 'https://app2.khachvip.online';
const USERNAME = process.env.RV_ADMIN_USERNAME || env.ADMIN_USERNAME;
const PASSWORD = process.env.RV_ADMIN_PASSWORD || env.ADMIN_PASSWORD;

const payloadFile = process.argv[2];
if (!payloadFile) {
  console.error('Usage: node rv-customer-context-backfill.cjs <payloadFile.json>');
  process.exit(1);
}
const payload = JSON.parse(fs.readFileSync(payloadFile, 'utf8'));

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

  const imp = await context.request.post(`${APP2}/api/admin/impersonate/${payload.tenantId}`);
  if (!imp.ok()) {
    console.error(`Impersonate ${payload.tenantId} thất bại: ${imp.status()}`);
    process.exit(1);
  }
  console.log(`Impersonate ${payload.tenantId.slice(0, 8)} OK`);

  const res = await context.request.post(`${APP2}/api/customer-context/backfill`, {
    data: payload,
    headers: { 'Content-Type': 'application/json' },
  });
  const body = await res.text();
  console.log(`Backfill: ${res.status()} ${body}`);

  await browser.close();
  if (!res.ok()) process.exit(1);
})().catch((e) => {
  console.error(e);
  process.exit(1);
});
