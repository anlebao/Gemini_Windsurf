#!/usr/bin/env node
// ─────────────────────────────────────────────────────────────────────────────
// RV SWEEP — LIVESTREAM INFRA (post-deploy 2026-11-30, CD run 46513693014)
// Sweep-first: thu TOÀN BỘ fail 1 lần — edge (TLS/HLS/RTMP) + gateway routes +
// platform regression (tất cả app sau khi gateway redeploy với code mới).
//
// Read-only: chỉ GET/POST deny-checks — KHÔNG tạo session, không publish.
//
// Env:
//   GATEWAY_BASE  — default https://api2.khachvip.online
//   LIVE_HOST     — default live.timlathay.com
// ─────────────────────────────────────────────────────────────────────────────
import net from 'node:net';

const GW = process.env.GATEWAY_BASE ?? 'https://api2.khachvip.online';
const LIVE = process.env.LIVE_HOST ?? 'live.timlathay.com';
const FAKE_ID = crypto.randomUUID();

const results = [];
const check = (name, pass, detail = '') => {
  results.push({ name, pass: !!pass });
  console.log(`[${pass ? 'PASS' : 'FAIL'}] ${name}${detail ? ` — ${detail}` : ''}`);
};

async function probe(name, url, opts = {}) {
  try {
    const r = await fetch(url, { signal: AbortSignal.timeout(15_000), redirect: 'manual', ...opts });
    let body = '';
    try { body = (await r.text()).slice(0, 160); } catch { /* empty */ }
    return { status: r.status, body };
  } catch (e) {
    return { status: 0, body: e.message.slice(0, 160) };
  }
}

const tcpOpen = (host, port) => new Promise((resolve) => {
  const s = net.createConnection({ host, port, timeout: 8000 });
  s.on('connect', () => { s.destroy(); resolve(true); });
  s.on('error', () => resolve(false));
  s.on('timeout', () => { s.destroy(); resolve(false); });
});

const JSON_POST = (body) => ({
  method: 'POST',
  headers: { 'Content-Type': 'application/json' },
  body: JSON.stringify(body),
});

async function main() {
  console.log(`LIVESTREAM INFRA SWEEP — gw=${GW} live=${LIVE}`);

  // ══ A. Platform regression (gateway redeployed — verify không regression) ══
  {
    const r = await probe('x', `${GW}/health`);
    check('A1 gateway /health', r.status === 200, `status=${r.status}`);
  }
  {
    const r = await probe('x', `${GW}/api/tenants/search?q=cafe`);
    check('A2 public tenant search', r.status === 200, `status=${r.status}`);
  }
  {
    const r = await probe('x', 'https://timlathay.com/');
    check('A3 khachlink root', r.status === 200, `status=${r.status}`);
  }

  // ══ B. Livestream edge (live.timlathay.com → vanan-live nginx) ═════════════
  {
    const r = await probe('x', `https://${LIVE}/`);
    check('B1 live TLS handshake', r.status !== 0, `status=${r.status} ${r.body}`);
  }
  {
    const r = await probe('x', `https://${LIVE}/hls/`);
    check('B2 /hls/ proxy → mediamtx (not 502/timeout)', r.status !== 0 && r.status !== 502, `status=${r.status}`);
  }
  {
    const r = await probe('x', `https://${LIVE}/hls/nonexistent/index.m3u8`);
    check('B3 /hls/{path} reach mediamtx (404 ok, not 502)', r.status !== 0 && r.status !== 502, `status=${r.status}`);
  }
  {
    const open = await tcpOpen(LIVE, 1935);
    check('B4 RTMP :1935 TCP open (seller ingest)', open);
  }
  {
    const r = await probe('x', `http://${LIVE}/.well-known/acme-challenge/x`);
    check('B5 :80 ACME webroot reachable (cert renew path)', r.status !== 0, `status=${r.status}`);
  }

  // ══ C. Gateway livestream routes (tồn tại sau deploy — trước đây 405) ══════
  {
    const r = await probe('x', `${GW}/api/livestreams/hooks/auth?hook_secret=WRONG`, JSON_POST({ action: 'publish', path: 'live/x', protocol: 'rtmp', query: '' }));
    check('C1 hooks/auth no-secret → 401 fail-closed (route exists)', r.status === 401, `status=${r.status}`);
  }
  {
    const r = await probe('x', `${GW}/api/livestreams/hooks/publish?hook_secret=WRONG`, JSON_POST({ path: 'live/x' }));
    check('C2 hooks/publish no-secret → 401', r.status === 401, `status=${r.status}`);
  }
  {
    const r = await probe('x', `${GW}/api/livestreams/hooks/unpublish?hook_secret=WRONG`, JSON_POST({ path: 'live/x' }));
    check('C3 hooks/unpublish no-secret → 401', r.status === 401, `status=${r.status}`);
  }
  {
    const r = await probe('x', `${GW}/api/livestreams/live`);
    // 200 list | 204 no content khi không có phiên live
    check('C4 GET /live (public badge list)', r.status === 200 || r.status === 204, `status=${r.status} ${r.body}`);
  }
  {
    const r = await probe('x', `${GW}/api/livestreams/${FAKE_ID}`);
    check('C5 GET /{fake-id} → 404 (route exists)', r.status === 404, `status=${r.status}`);
  }
  {
    const r = await probe('x', `${GW}/api/livestreams/${FAKE_ID}/viewers`);
    check('C6 GET /{id}/viewers → 200 {count:0} | 404', [200, 404].includes(r.status), `status=${r.status} ${r.body}`);
  }
  {
    const r = await probe('x', `${GW}/api/livestreams/${FAKE_ID}/chat`);
    check('C7 GET /{id}/chat → 200 empty | 404', [200, 404].includes(r.status), `status=${r.status}`);
  }
  {
    // Cookie-auth app: challenge = 302 redirect (không phải 401)
    const r = await probe('x', `${GW}/api/livestreams`, JSON_POST({ title: 'sweep', scheduledAt: null }));
    check('C8 POST / (no seller auth) → 302/401/403', [302, 401, 403].includes(r.status), `status=${r.status}`);
  }
  {
    const r = await probe('x', `${GW}/api/livestreams/${FAKE_ID}/chat`, JSON_POST({ message: 'x' }));
    check('C9 POST chat (no customer token) → deny (302/400/401/403)', [302, 400, 401, 403].includes(r.status), `status=${r.status}`);
  }
  {
    const r = await probe('x', `${GW}/api/livestreams/${FAKE_ID}/end`, JSON_POST({}));
    check('C10 POST /{id}/end (no seller auth) → 302/401/403', [302, 401, 403].includes(r.status), `status=${r.status}`);
  }

  const fails = results.filter(r => !r.pass);
  console.log(`\n══ SWEEP RESULT: ${results.length - fails.length}/${results.length} PASS, ${fails.length} FAIL ══`);
  if (fails.length) { fails.forEach(f => console.log(`  FAIL: ${f.name}`)); process.exit(1); }
}

main().catch(e => { console.error(e); process.exit(2); });
