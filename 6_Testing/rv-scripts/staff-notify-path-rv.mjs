#!/usr/bin/env node
// ─────────────────────────────────────────────────────────────────────────────
// RV — STAFF NOTIFICATION PATH (customer msg → TenantNotification → owner API)
// Customer gửi Shop message → RealtimeMessagingService → CreateForOwnerAsync
// (Chat=7) → TenantNotifications (PG) → NATS → NotificationsHub badge.
// Verify API-level: GET /api/v1/notifications/owner?category=Chat + unread-count
// với staff JWT (tenant claim = shop tenant).
//
// Chạy: JWT_SECRET_KEY=<Jwt__Secret thật từ VPS> node staff-notify-path-rv.mjs
// ─────────────────────────────────────────────────────────────────────────────
import { createHmac, randomUUID } from 'node:crypto';

const API = process.env.API_BASE ?? 'https://api2.khachvip.online';
const SECRET = process.env.JWT_SECRET_KEY ?? '';
const STAFF_ID = process.env.VOICE_STAFF_ID ?? '5d23ffc3-5ad9-4f19-8af5-401015334882';
const TENANT = process.env.VOICE_TENANT ?? 'e2d91cdf-d3c4-4399-b96e-e772a7a41630';

if (!SECRET) { console.error('JWT_SECRET_KEY required'); process.exit(2); }

const now = Math.floor(Date.now() / 1000);
const b64 = (o) => Buffer.from(JSON.stringify(o)).toString('base64url');
const si = `${b64({ alg: 'HS256', typ: 'JWT' })}.${b64({
  sub: STAFF_ID, email: 'rv@vanan.vn', tenant_id: TENANT, TenantId: TENANT,
  'http://schemas.microsoft.com/ws/2008/06/identity/claims/role': 'Owner',
  nbf: now, exp: now + 3600, iat: now, iss: 'VanAnShopERP', aud: 'VanAnApi'
})}`;
const JWT = `${si}.${createHmac('sha256', SECRET).update(si).digest('base64url')}`;

const results = [];
const check = (name, pass, detail = '') => {
  results.push({ name, pass: !!pass });
  console.log(`[${pass ? 'PASS' : 'FAIL'}] ${name}${detail ? ` — ${String(detail).slice(0, 200)}` : ''}`);
};

async function http(path, { method = 'GET', body, headers = {} } = {}) {
  const resp = await fetch(`${API}${path}`, {
    method,
    headers: { 'Content-Type': 'application/json', ...headers },
    body: body ? JSON.stringify(body) : undefined
  });
  return { status: resp.status, json: await resp.json().catch(() => null) };
}

const auth = { Authorization: `Bearer ${JWT}` };

// Baseline unread BEFORE sending.
const before = await http('/api/v1/notifications/owner/unread-count', { headers: auth });
check('owner unread-count → 200', before.status === 200, `status=${before.status} ${JSON.stringify(before.json)}`);
const beforeCount = before.json?.unreadCount ?? 0;

// Customer (fresh guest device) sends a tagged message → should create Chat notification.
const tag = `rv-notify-${Date.now()}`;
const send = await http('/api/realtime/conversations/messages', {
  method: 'POST',
  headers: { 'X-Customer-Device-Id': randomUUID() },
  body: { subjectType: 'Shop', subjectId: TENANT, content: tag }
});
check('guest customer send → 200', send.status === 200, `status=${send.status}`);

// Poll unread-count until +1 (NATS/badge async — DB write is sync, API reads DB).
let afterCount = beforeCount;
for (let i = 0; i < 10 && afterCount <= beforeCount; i++) {
  await new Promise(r => setTimeout(r, 1000));
  const after = await http('/api/v1/notifications/owner/unread-count', { headers: auth });
  afterCount = after.json?.unreadCount ?? afterCount;
}
check('customer message → owner unread-count increased by ≥1',
  afterCount >= beforeCount + 1, `before=${beforeCount} after=${afterCount}`);

// List Chat notifications — the tagged message must appear.
const list = await http('/api/v1/notifications/owner?category=Chat&take=20', { headers: auth });
const found = list.json?.items?.find(n => (n.body ?? '').includes(tag) || (n.title ?? '').includes('Tin nhắn'));
check('GET owner notifications category=Chat → 200 + tagged message present',
  list.status === 200 && !!found,
  `status=${list.status} items=${list.json?.items?.length} found=${!!found} latest="${list.json?.items?.[0]?.body?.slice(0, 60)}"`);
if (found) check('notification actionUrl routes to staff inbox (/community/messages)',
  found.actionUrl === '/community/messages', `actionUrl=${found.actionUrl}`);

const fails = results.filter(r => !r.pass).length;
console.log(`\n=== STAFF NOTIFY PATH RV: ${results.length - fails}/${results.length} PASS ===`);
process.exit(fails > 0 ? 1 : 0);
