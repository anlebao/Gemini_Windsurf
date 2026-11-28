#!/usr/bin/env node
// ─────────────────────────────────────────────────────────────────────────────
// RV — I1 UNIFIED INBOX (customer side) — PRODUCTION api2.khachvip.online
// Verifies GET /api/realtime/my/conversations + POST .../{id}/read end-to-end:
//   1. liveness + contract (guest device → 200 empty inbox)
//   2. auth semantics (no headers → 401, staff JWT → 403)
//   3. CROSS-CUSTOMER LEAK PROBE (T-I2): guest device A creates a real shop
//      conversation → A sees it, device B does NOT, B mark-read → 404
//   4. two-way unread flow: staff reply → A unread=1 → mark-read → unread=0
//   5. response contract (subjectType/subjectId/counterpartName/unreadCount)
//
// Chạy: JWT_SECRET_KEY=<Jwt__Secret> node my-conversations-i1-rv.mjs
//   (STAFF_ID/TENANT defaults = RV fixtures từ messaging-push-e2e.mjs)
// ─────────────────────────────────────────────────────────────────────────────
import { createHmac, randomUUID } from 'node:crypto';

const API = process.env.API_BASE ?? 'https://api2.khachvip.online';
const SECRET = process.env.JWT_SECRET_KEY ?? '';
const STAFF_ID = process.env.VOICE_STAFF_ID ?? '5d23ffc3-5ad9-4f19-8af5-401015334882';
const TENANT = process.env.VOICE_TENANT ?? 'e2d91cdf-d3c4-4399-b96e-e772a7a41630';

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

const deviceA = randomUUID();
const deviceB = randomUUID();
const staffJwt = mintStaffJwt(STAFF_ID);
const tag = `rv-i1-${Date.now()}`;

// ── 1. liveness + contract: fresh guest → empty inbox ────────────────────────
const empty = await http('/api/realtime/my/conversations', {
  headers: { 'X-Customer-Device-Id': deviceB }
});
check('fresh guest device → 200 empty inbox',
  empty.status === 200 && empty.json?.totalUnread === 0 && Array.isArray(empty.json?.conversations),
  `status=${empty.status} body=${JSON.stringify(empty.json)?.slice(0, 160)}`);

// ── 2. auth semantics ────────────────────────────────────────────────────────
const noAuth = await http('/api/realtime/my/conversations');
check('no identity headers → 401', noAuth.status === 401, `status=${noAuth.status}`);

const staffAsCust = await http('/api/realtime/my/conversations', {
  headers: { Authorization: `Bearer ${staffJwt}` }
});
check('staff JWT on customer inbox → 403', staffAsCust.status === 403, `status=${staffAsCust.status}`);

// ── 3. leak probe setup: device A opens a real Shop conversation ─────────────
const send = await http('/api/realtime/conversations/messages', {
  method: 'POST',
  headers: { 'X-Customer-Device-Id': deviceA },
  body: { subjectType: 'Shop', subjectId: TENANT, content: tag }
});
check('device A send → 200 (conversation created)', send.status === 200,
  `status=${send.status} ${JSON.stringify(send.json)?.slice(0, 120)}`);

const inboxA1 = await http('/api/realtime/my/conversations', {
  headers: { 'X-Customer-Device-Id': deviceA }
});
const convA = inboxA1.json?.conversations?.find(c => c.lastMessage === tag)
  ?? inboxA1.json?.conversations?.[0];
check('device A inbox contains the new Shop conversation',
  inboxA1.status === 200 && !!convA && convA.subjectType === 'Shop'
    && String(convA.subjectId).toLowerCase() === TENANT,
  `status=${inboxA1.status} conv=${JSON.stringify(convA)?.slice(0, 200)}`);

const inboxB = await http('/api/realtime/my/conversations', {
  headers: { 'X-Customer-Device-Id': deviceB }
});
const leakB = inboxB.json?.conversations?.some(c => c.conversationId === convA?.conversationId
  || c.lastMessage === tag);
check('T-I2: device B inbox does NOT contain A conversation',
  inboxB.status === 200 && !leakB,
  `B items=${inboxB.json?.conversations?.length ?? 'n/a'}`);

const markB = await http(`/api/realtime/my/conversations/${convA?.conversationId}/read`, {
  method: 'POST', headers: { 'X-Customer-Device-Id': deviceB }
});
check('T-I2: device B mark-read on A conversation → 404 (no existence leak)',
  markB.status === 404, `status=${markB.status}`);

// ── 4. contract: counterpart fields ──────────────────────────────────────────
check('item contract: conversationId/subjectType/subjectId/counterpartName/unreadCount present',
  !!convA && typeof convA.conversationId === 'string' && convA.subjectType === 'Shop'
    && typeof convA.counterpartName === 'string' && typeof convA.unreadCount === 'number',
  `counterpartName=${convA?.counterpartName} unread=${convA?.unreadCount}`);

// ── 5. two-way unread flow: staff reply → A unread=1 → mark-read → 0 ────────
const reply = await http('/api/realtime/conversations/messages', {
  method: 'POST',
  headers: { Authorization: `Bearer ${staffJwt}` },
  body: { subjectType: 'Shop', subjectId: TENANT, content: `rv-reply-${Date.now()}`, peerId: deviceA }
});
check('staff reply → 200', reply.status === 200, `status=${reply.status}`);

const inboxA2 = await http('/api/realtime/my/conversations', {
  headers: { 'X-Customer-Device-Id': deviceA }
});
const convA2 = inboxA2.json?.conversations?.find(c => c.conversationId === convA?.conversationId);
check('staff reply → customer unread = 1, totalUnread ≥ 1',
  convA2?.unreadCount === 1 && inboxA2.json?.totalUnread >= 1,
  `unread=${convA2?.unreadCount} total=${inboxA2.json?.totalUnread}`);

const markA = await http(`/api/realtime/my/conversations/${convA?.conversationId}/read`, {
  method: 'POST', headers: { 'X-Customer-Device-Id': deviceA }
});
check('customer mark-read → 200 markedRead=1',
  markA.status === 200 && markA.json?.markedRead === 1,
  `status=${markA.status} ${JSON.stringify(markA.json)?.slice(0, 120)}`);

const inboxA3 = await http('/api/realtime/my/conversations', {
  headers: { 'X-Customer-Device-Id': deviceA }
});
const convA3 = inboxA3.json?.conversations?.find(c => c.conversationId === convA?.conversationId);
check('after mark-read → unread = 0', convA3?.unreadCount === 0,
  `unread=${convA3?.unreadCount}`);

const fails = results.filter(r => !r.pass).length;
console.log(`\n=== I1 UNIFIED INBOX RV: ${results.length - fails}/${results.length} PASS ===`);
process.exit(fails > 0 ? 1 : 0);
