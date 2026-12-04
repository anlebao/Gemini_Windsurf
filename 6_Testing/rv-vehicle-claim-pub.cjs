/**
 * RV helper: publish a synthetic `vanan.cloud.vehicle.claimed.{tenantId}` NATS event.
 * Requires an SSH tunnel to the NATS host: gcloud compute ssh vanan-gateway -- -L 4222:localhost:4222
 *
 * Usage:
 *   node rv-vehicle-claim-pub.cjs --tenant <guid> --session <guid> --customer <guid> [--plate 59X112345]
 * Env: NATS_URL (default nats://localhost:4222)
 */
'use strict';
const net = require('net');

function arg(name, def) {
  const i = process.argv.indexOf(`--${name}`);
  return i >= 0 ? process.argv[i + 1] : def;
}

const tenantId = arg('tenant');
const vehicleSessionId = arg('session');
const customerId = arg('customer');
const plateNumber = arg('plate', null);

if (!tenantId || !vehicleSessionId || !customerId) {
  console.error('Missing --tenant/--session/--customer');
  process.exit(1);
}

const natsUrl = process.env.NATS_URL || 'nats://localhost:4222';
const m = natsUrl.match(/^nats:\/\/([^:/]+)(?::(\d+))?/);
if (!m) { console.error('Bad NATS_URL'); process.exit(1); }
const host = m[1], port = parseInt(m[2] || '4222', 10);

const now = new Date();
const issuedMinAgo = parseInt(arg('issued-min-ago', '30'), 10);
const issued = new Date(now.getTime() - issuedMinAgo * 60 * 1000);
const payload = JSON.stringify({
  tenantId,
  vehicleSessionId,
  customerId,
  plateNumber,
  issuedAtUtc: issued.toISOString(),
  claimedAtUtc: now.toISOString(),
});
const subject = `vanan.cloud.vehicle.claimed.${tenantId}`;
const bytes = Buffer.byteLength(payload, 'utf8');

const sock = net.connect(port, host);
sock.setTimeout(8000);
let buf = '';
let infoSeen = false;
let pongSeen = false;

sock.on('connect', () => {
  // Wait for INFO, then CONNECT+SUB-less PUB
});
sock.on('data', (d) => {
  buf += d.toString('utf8');
  if (!infoSeen && buf.startsWith('INFO')) {
    infoSeen = true;
    buf = '';
    sock.write('CONNECT {"verbose":false,"pedantic":false,"name":"rv-claim-pub","lang":"node"}\r\n');
    sock.write(`PUB ${subject} ${bytes}\r\n${payload}\r\n`);
    sock.write('PING\r\n');
  }
  if (!pongSeen && buf.includes('PONG')) {
    pongSeen = true;
    console.log(`PUBLISHED ${subject} (${bytes} bytes)`);
    sock.end();
    process.exit(0);
  }
});
sock.on('timeout', () => { console.error('TIMEOUT waiting PONG — NATS may have rejected the frame'); process.exit(2); });
sock.on('error', (e) => { console.error('SOCKET_ERROR', e.message); process.exit(2); });
sock.on('close', () => { if (!pongSeen) { console.error('CLOSED before PONG'); process.exit(2); } });
