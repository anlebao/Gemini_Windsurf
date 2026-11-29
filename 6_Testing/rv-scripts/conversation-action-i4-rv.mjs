// I4 Conversation-to-Action — production RV sweep (api2.khachvip.online)
// Flow: staff creates a real booking (tenant API) → guest sends shop message
// (creates conversation) → POST actions link (booking ref) → verify link +
// server system message in BOTH inboxes + dedupe + auth boundaries.
// Checks:
//   0. create real booking via tenant API (staff JWT) → publicBookingCode
//   1. guest device → POST conversations/messages (Shop) → convId
//   2. POST conversations/{id}/actions {booking, code} → 200 created:true
//   3. repeat POST → 200 created:false (dedupe, no dup)
//   4. my/conversations preview = "📅 Đã tạo đặt lịch hẹn · Mã {code}"
//   5. shop/conversations (staff) sees same system message
//   6. fake booking ref → 404 (verify-exists, KPI integrity)
//   7. stranger device → 404 (T-I2 participant check)
//   8. staff POST actions → 403 (staff-side deferred, Q-I4-6)
//   9. actionType="order" / ref charset → 400 (allowlist + opaque-ref guard)
// Usage:
//   JWT_SECRET_KEY=<Jwt__Secret from VPS> node conversation-action-i4-rv.mjs

import { createHmac, randomUUID } from 'node:crypto';

const API = process.env.API_BASE ?? 'https://api2.khachvip.online';
const SECRET = process.env.JWT_SECRET_KEY ?? '';
const STAFF_ID = process.env.VOICE_STAFF_ID ?? '5d23ffc3-5ad9-4f19-8af5-401015334882';
const TENANT = process.env.VOICE_TENANT ?? 'e2d91cdf-d3c4-4399-b96e-e772a7a41630';
const OFFERING = process.env.OFFERING_ID ?? '';      // resolved from catalog if empty
const STAFF_RES = process.env.STAFF_RES_ID ?? '';    // resolved from catalog if empty

if (!SECRET) { console.error('JWT_SECRET_KEY required'); process.exit(2); }

function mintStaffJwt(userId) {
  const now = Math.floor(Date.now() / 1000);
  const b64 = (o) => Buffer.from(JSON.stringify(o)).toString('base64url');
  const payload = {
    sub: userId, email: 'rv@vanan.vn', tenant_id: TENANT, TenantId: TENANT,
    'http://schemas.microsoft.com/ws/2008/06/identity/claims/role': 'Owner',
    nbf: now, exp: now + 3600, iat: now, iss: 'VanAnShopERP', aud: 'VanAnApi'
  };
  const si = `${b64({ alg: 'HS256', typ: 'JWT' })}.${b64(payload)}`;
  return `${si}.${createHmac('sha256', SECRET).update(si).digest('base64url')}`;
}

const results = [];
const check = (name, pass, detail = '') => {
  results.push({ name, pass: !!pass });
  console.log(`[${pass ? 'PASS' : 'FAIL'}] ${name}${detail ? ` — ${String(detail).slice(0, 220)}` : ''}`);
};

async function http(path, { method = 'GET', body, headers = {} } = {}) {
  const resp = await fetch(`${API}${path}`, {
    method,
    headers: { 'Content-Type': 'application/json', ...headers },
    body: body ? JSON.stringify(body) : undefined
  });
  return { status: resp.status, json: await resp.json().catch(() => null) };
}

const staffJwt = mintStaffJwt(STAFF_ID);
const authH = { Authorization: `Bearer ${staffJwt}` };
const devA = randomUUID();
const devB = randomUUID();
const hdrA = { 'X-Customer-Device-Id': devA };
const hdrB = { 'X-Customer-Device-Id': devB };

// ── 0. create a real booking (tenant API — An Tâm) ────────────────────────────
console.log('\n[0] real booking via tenant API');
let code = null;
{
  const cat = await http(`/api/public/booking/tenants/${TENANT}/services`);
  const offering = (cat.json?.offerings ?? [])[0];
  const staff = (cat.json?.staff ?? [])[0];
  const date = new Date(Date.now() + 86400e3).toISOString().slice(0, 10);
  const avail = await http(
    `/api/public/booking/availability?tenantId=${TENANT}&offeringId=${offering?.id ?? OFFERING}&date=${date}&staffId=${staff?.id ?? STAFF_RES}`);
  const slot = (avail.json ?? []).sort((a, b) => a.startAt.localeCompare(b.startAt))[0]?.startAt;
  check('catalog + slot resolved', !!offering && !!slot, `offering=${offering?.id} slot=${slot}`);

  if (slot) {
    const create = await http('/api/tenant/booking/bookings', {
      method: 'POST',
      headers: { ...authH, 'Idempotency-Key': `rv-i4-${Date.now()}` },
      body: { OfferingId: offering.id, StartAt: slot, StaffId: staff?.id, CustomerName: 'RV I4', CustomerNote: 'rv sweep' }
    });
    code = create.json?.publicBookingCode;
    check('booking created → publicBookingCode', create.status === 201 && !!code,
      `status=${create.status} code=${code}`);
  }
}

// ── 1. guest → shop conversation ──────────────────────────────────────────────
console.log('\n[1] guest message → conversation');
let convId = null;
{
  const send = await http('/api/realtime/conversations/messages', {
    method: 'POST', headers: hdrA,
    body: { subjectType: 'Shop', subjectId: TENANT, content: `rv-i4 ${Date.now()} — xin hỏi đặt lịch` }
  });
  convId = send.json?.conversationId;
  check('send 200 + conversationId', send.status === 200 && !!convId, `status=${send.status}`);
}

// ── 2-3. link + dedupe ────────────────────────────────────────────────────────
console.log('\n[2-3] action link create + dedupe');
if (convId && code) {
  const link = await http(`/api/realtime/conversations/${convId}/actions`, {
    method: 'POST', headers: hdrA,
    body: { actionType: 'booking', actionRef: code, label: 'RV sweep' }
  });
  check('link 200 created:true', link.status === 200 && link.json?.created === true,
    `status=${link.status} ${JSON.stringify(link.json)?.slice(0, 160)}`);

  const again = await http(`/api/realtime/conversations/${convId}/actions`, {
    method: 'POST', headers: hdrA,
    body: { actionType: 'booking', actionRef: code }
  });
  check('repeat → created:false (idempotent)', again.status === 200 && again.json?.created === false,
    `status=${again.status} created=${again.json?.created}`);
}

// ── 4-5. system message visible in both inboxes ───────────────────────────────
console.log('\n[4-5] system message — both inboxes');
if (convId) {
  const mine = await http('/api/realtime/my/conversations', { headers: hdrA });
  const conv = (mine.json?.conversations ?? []).find(c => c.conversationId === convId);
  check('customer preview = system message "📅 Đã tạo đặt lịch hẹn"',
    (conv?.lastMessage ?? '').includes('Đã tạo đặt lịch hẹn'), `last=${conv?.lastMessage}`);

  const shop = await http('/api/realtime/shop/conversations', { headers: authH });
  const shopConv = (shop.json?.conversations ?? []).find(c => c.conversationId === convId);
  check('staff inbox sees system message', (shopConv?.lastMessage ?? '').includes('Đã tạo đặt lịch hẹn'),
    `last=${shopConv?.lastMessage}`);
}

// ── 6-9. boundaries ───────────────────────────────────────────────────────────
console.log('\n[6-9] negative paths');
if (convId) {
  const fake = await http(`/api/realtime/conversations/${convId}/actions`, {
    method: 'POST', headers: hdrA,
    body: { actionType: 'booking', actionRef: 'BK-DOES-NOT-EXIST' }
  });
  check('fake booking ref → 404 (verify-exists)', fake.status === 404, `status=${fake.status}`);

  const stranger = await http(`/api/realtime/conversations/${convId}/actions`, {
    method: 'POST', headers: hdrB,
    body: { actionType: 'booking', actionRef: code ?? 'X' }
  });
  check('stranger device → 404 (T-I2)', stranger.status === 404, `status=${stranger.status}`);

  const staffAct = await http(`/api/realtime/conversations/${convId}/actions`, {
    method: 'POST', headers: authH,
    body: { actionType: 'booking', actionRef: code ?? 'X' }
  });
  check('staff identity → 403 (Q-I4-6 defer)', staffAct.status === 403, `status=${staffAct.status}`);

  const badType = await http(`/api/realtime/conversations/${convId}/actions`, {
    method: 'POST', headers: hdrA,
    body: { actionType: 'order', actionRef: 'X' }
  });
  check('actionType=order → 400 (v1 allowlist)', badType.status === 400, `status=${badType.status}`);

  const badRef = await http(`/api/realtime/conversations/${convId}/actions`, {
    method: 'POST', headers: hdrA,
    body: { actionType: 'booking', actionRef: 'BK; DROP TABLE' }
  });
  check('ref charset injection → 400', badRef.status === 400, `status=${badRef.status}`);
}

const pass = results.filter(r => r.pass).length;
const fail = results.filter(r => !r.pass).length;
console.log(`\n== RESULT: ${pass} pass / ${fail} fail ==`);
process.exit(fail === 0 ? 0 : 1);
