#!/usr/bin/env node
// ─────────────────────────────────────────────────────────────────────────────
// RV SWEEP — I5 Platform AI concierge (timlathay.com index) — PRODUCTION
// Sau migration: /api/public/concierge/chat → vanan-ai /v1/chat (ChatOrchestrator
// + QuotaGate + RAG corpus PlatformTenant). Legacy /v1/concierge/chat đã xóa.
//
// Env:
//   RV_BASE        — gateway base (default https://api2.khachvip.online)
//   RV_ADMIN_JWT   — optional sysadmin JWT → thêm checks kill-switch + restore
// ─────────────────────────────────────────────────────────────────────────────
import fs from 'node:fs';
import { fileURLToPath } from 'node:url';

const BASE = process.env.RV_BASE ?? 'https://api2.khachvip.online';
const ADMIN = process.env.RV_ADMIN_JWT ?? '';
const API = `${BASE}/api/public/concierge`;
const SID = `rv-i5-${Date.now().toString(36)}`;
const MID = () => `m-${Date.now().toString(36)}-${Math.floor(Math.random() * 1e5)}`;

const results = [];
const check = (name, pass, detail = '') => {
  results.push({ name, pass: !!pass, detail });
  console.log(`[${pass ? 'PASS' : 'FAIL'}] ${name}${detail ? ` — ${String(detail).slice(0, 220)}` : ''}`);
};
const info = (name, detail = '') => console.log(`[INFO] ${name}${detail ? ` — ${String(detail).slice(0, 220)}` : ''}`);

async function call(method, path, { bearer = '', body } = {}) {
  const h = {};
  if (bearer) h['Authorization'] = `Bearer ${bearer}`;
  if (body !== undefined) h['Content-Type'] = 'application/json';
  const res = await fetch(`${API}${path}`, {
    method, headers: h, redirect: 'manual',
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  let json = null;
  try { json = await res.json(); } catch { /* empty */ }
  return { status: res.status, json };
}

async function main() {
  console.log(`I5 concierge platform sweep → ${API} (session ${SID})`);

  // ── L1 widget-config — gate ẩn/hiện + persona ────────────────────────────
  const wc = await call('GET', '/widget-config');
  check('L1 widget-config 200 + aiEnabled:true', wc.status === 200 && wc.json?.aiEnabled === true,
    `status=${wc.status} aiEnabled=${wc.json?.aiEnabled}`);
  check('L1 widget-config greeting/aiName non-empty',
    typeof wc.json?.greeting === 'string' && wc.json.greeting.length > 0
    && typeof wc.json?.aiName === 'string' && wc.json.aiName.length > 0,
    `aiName=${wc.json?.aiName}`);

  // ── L1 chat happy path — answer + deterministic cards ────────────────────
  const mid1 = MID();
  const chat = await call('POST', '/chat', {
    body: { sessionId: SID, messageId: mid1, text: 'tìm quán trà sữa', channel: 'directory_concierge' },
  });
  check('L1 chat → 200', chat.status === 200, `status=${chat.status}`);
  const j = chat.json ?? {};
  check('L1 chat answer non-empty (positive-data)', typeof j.answer === 'string' && j.answer.length > 0,
    `answer=${String(j.answer).slice(0, 120)}`);
  check('L1 chat shape: degraded + intent + cards arrays',
    typeof j.degraded === 'boolean' && typeof j.intent === 'string'
    && Array.isArray(j.stores) && Array.isArray(j.offerings),
    `degraded=${j.degraded} intent=${j.intent} stores=${j.stores?.length} offerings=${j.offerings?.length}`);
  if (j.degraded) {
    info('chat degraded:true → upstream /v1/chat fail HOẶC QuotaGate refuse — check ops '
      + '(platform wallet grant? BootstrapIngestScope? TenantAi:PlatformIngestCaller*)');
  }
  if (/hạn mức|quota|ví|tạm nghỉ/i.test(j.answer ?? '')) {
    info('answer trông giống refusal/quota → QuotaGate platform đang chặn — cần wallet grant');
  }
  info(`cards: stores=${j.stores?.length ?? 0} offerings=${j.offerings?.length ?? 0} matchStrategy=${j.matchStrategy}`);

  // ── L1 idempotent replay — cùng messageId → 200, không double ────────────
  const replay = await call('POST', '/chat', {
    body: { sessionId: SID, messageId: mid1, text: 'tìm quán trà sữa', channel: 'directory_concierge' },
  });
  check('L1 replay cùng messageId → 200 (dedupe)', replay.status === 200, `status=${replay.status}`);

  // ── L1 session resume — positive-data: user + assistant messages ─────────
  const hist = await call('GET', `/sessions/${SID}/messages`);
  const msgs = hist.json?.messages ?? hist.json?.Messages ?? [];
  const roles = msgs.map(m => m.role ?? m.Role);
  check('L1 session resume → 200 + có user & assistant message',
    hist.status === 200 && roles.includes('user') && roles.includes('assistant'),
    `status=${hist.status} messages=${msgs.length} roles=${[...new Set(roles)]}`);

  // ── L2 validation negatives ──────────────────────────────────────────────
  const emptyText = await call('POST', '/chat', { body: { sessionId: SID, messageId: MID(), text: '   ' } });
  check('L2 text trống → 400', emptyText.status === 400, `got ${emptyText.status}`);
  const noSid = await call('POST', '/chat', { body: { sessionId: '', messageId: MID(), text: 'hello' } });
  check('L2 thiếu sessionId → 400', noSid.status === 400, `got ${noSid.status}`);
  const longText = await call('POST', '/chat', { body: { sessionId: SID, messageId: MID(), text: 'x'.repeat(2001) } });
  check('L2 text >2000 → 400', longText.status === 400, `got ${longText.status}`);
  const badSession = await call('GET', `/sessions/${'x'.repeat(65)}/messages`);
  check('L2 sessionId >64 → 400', badSession.status === 400, `got ${badSession.status}`);

  // ── L2 booking-intent path (cards từ offerings flow) ─────────────────────
  const booking = await call('POST', '/chat', {
    body: { sessionId: `${SID}-b`, messageId: MID(), text: 'đặt lịch cắt tóc', channel: 'directory_concierge' },
  });
  const bj = booking.json ?? {};
  check('L2 booking intent → 200 + intent=booking|ambiguous',
    booking.status === 200 && ['booking', 'ambiguous'].includes(bj.intent),
    `status=${booking.status} intent=${bj.intent} offerings=${bj.offerings?.length}`);

  // ── L3 kill-switch (optional — cần sysadmin JWT, restore sau check) ───────
  if (ADMIN) {
    const adm = async (method, path, body) => {
      const h = { Authorization: `Bearer ${ADMIN}` };
      if (body !== undefined) h['Content-Type'] = 'application/json';
      const r = await fetch(`${BASE}/api/admin/background-services/${path}`, {
        method, headers: h, body: body === undefined ? undefined : JSON.stringify(body),
      });
      return { status: r.status, json: await r.json().catch(() => null) };
    };
    const list = await adm('GET', '');
    const entry = (list.json?.services ?? list.json ?? []).find?.(
      s => (s.serviceName ?? s.ServiceName ?? s.name ?? s.Name) === 'AiConcierge');
    check('L3 AiConcierge có trong background-services list', !!entry, `entry=${!!entry}`);

    await adm('PUT', 'AiConcierge', { isEnabled: false });
    await new Promise(r => setTimeout(r, 35000)); // 30s cache
    const off = await call('GET', '/widget-config');
    check('L3 toggle OFF → widget-config aiEnabled:false ≤35s', off.json?.aiEnabled === false,
      `aiEnabled=${off.json?.aiEnabled}`);
    const offChat = await call('POST', '/chat', {
      body: { sessionId: `${SID}-off`, messageId: MID(), text: 'test' },
    });
    check('L3 toggle OFF → chat aiEnabled:false', offChat.json?.aiEnabled === false,
      `aiEnabled=${offChat.json?.aiEnabled}`);

    await adm('PUT', 'AiConcierge', { isEnabled: true });
    await new Promise(r => setTimeout(r, 35000));
    const on = await call('GET', '/widget-config');
    check('L3 toggle ON restore → aiEnabled:true', on.json?.aiEnabled === true, `aiEnabled=${on.json?.aiEnabled}`);
  } else {
    info('RV_ADMIN_JWT không set — skip L3 kill-switch checks');
  }

  // ── Report ───────────────────────────────────────────────────────────────
  const fails = results.filter(r => !r.pass);
  const file = fileURLToPath(new URL('./concierge-platform-rv-report.json', import.meta.url));
  fs.writeFileSync(file, JSON.stringify({ at: new Date().toISOString(), base: BASE, results }, null, 2));
  console.log(`\n=== ${results.length - fails.length}/${results.length} PASS — report → ${file}`);
  process.exit(fails.length ? 1 : 0);
}

main().catch(e => { console.error('SWEEP CRASH:', e); process.exit(2); });
