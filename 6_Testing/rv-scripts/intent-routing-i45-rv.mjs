// I4.5 Intent Routing — production RV sweep (api2.khachvip.online)
// Checks:
//   1. GET /api/public/search/offerings?q=massage → 200 + hits shape (prod has
//      real offerings: "Massage 60 phút" / "Massage Thường" booking-enabled)
//   2. offerings endpoint validation — empty q → 400
//   3. Concierge intent classify — "đặt lịch massage" → intent=booking + offerings[]>0
//   4. "mua trà sữa" → intent=order · "cửa hàng gần đây" → intent=ambiguous
//   5. stores[] capability flags — hasBooking present; bookingLink format when set
//   6. widget-config regression → 200
// Usage: node intent-routing-i45-rv.mjs
//   env: GATEWAY=https://api2.khachvip.online

const GW = process.env.GATEWAY ?? "https://api2.khachvip.online";

let pass = 0, fail = 0;
const ok = (name, cond, extra = "") => {
  if (cond) { pass++; console.log(`  PASS  ${name}`); }
  else { fail++; console.log(`  FAIL  ${name} ${extra}`); }
};

async function http(method, url, { headers = {}, body } = {}) {
  const res = await fetch(url, {
    method,
    headers: { "Content-Type": "application/json", ...headers },
    body: body ? JSON.stringify(body) : undefined,
  });
  let json = null;
  try { json = await res.json(); } catch { /* non-json */ }
  return { status: res.status, json };
}

const devId = crypto.randomUUID();
const devHeaders = { "X-Customer-Device-Id": devId };
const sid = () => crypto.randomUUID().replaceAll("-", "");

console.log("== I4.5 intent-routing RV ==", GW);

// ── 1. public offering search ────────────────────────────────────────────
console.log("\n[1] GET /api/public/search/offerings?q=massage");
let hitTenant = null;
{
  const r = await http("GET", `${GW}/api/public/search/offerings?q=massage`, { headers: devHeaders });
  ok("200", r.status === 200, `status=${r.status}`);
  const hits = r.json?.results ?? [];
  ok("hits > 0 (prod có offerings booking-enabled)", hits.length > 0, `count=${r.json?.count}`);
  if (hits.length > 0) {
    const h = hits[0];
    ok("hit shape (offeringId+tenantId+displayName+price)",
      !!h.offeringId && !!h.tenantId && typeof h.displayName === "string" && typeof h.price === "number",
      `first=${JSON.stringify(h)?.slice(0, 180)}`);
    hitTenant = h.tenantId;
  }
}

// ── 2. endpoint validation ───────────────────────────────────────────────
console.log("\n[2] offerings endpoint validation");
{
  const r = await http("GET", `${GW}/api/public/search/offerings?q=`, { headers: devHeaders });
  ok("empty q → 400", r.status === 400, `status=${r.status}`);
}

// ── 3. concierge booking-intent ──────────────────────────────────────────
console.log("\n[3] concierge booking-intent → offerings[] + flags");
{
  const r = await http("POST", `${GW}/api/public/concierge/chat`, {
    headers: devHeaders,
    body: { sessionId: sid(), messageId: crypto.randomUUID(), text: "tôi muốn đặt lịch massage", channel: "khachlink_home" },
  });
  ok("chat 200", r.status === 200, `status=${r.status} body=${JSON.stringify(r.json)?.slice(0, 200)}`);
  ok("intent=booking", r.json?.intent === "booking", `intent=${r.json?.intent}`);
  const offs = r.json?.offerings ?? [];
  ok("offerings[] > 0", offs.length > 0, `offerings=${offs.length}`);
  if (offs.length > 0) {
    const o = offs[0];
    ok("offering shape (displayName+price+tenantName)",
      typeof o.displayName === "string" && typeof o.price === "number" && typeof o.tenantName === "string",
      `first=${JSON.stringify(o)?.slice(0, 180)}`);
    if (o.bookingLink) {
      ok("offering bookingLink format", /\/booking\//.test(o.bookingLink), `link=${o.bookingLink}`);
    } else {
      console.log("  ! offering bookingLink null (tenant chưa có QR channel — acceptable)");
    }
  }
  const stores = r.json?.stores ?? [];
  const withFlag = stores.filter(s => s.hasBooking === true);
  ok("stores[] hasBooking flag present", stores.every(s => typeof s.hasBooking === "boolean"),
    `stores=${stores.length}`);
  if (withFlag.length > 0) {
    const s = withFlag[0];
    console.log(`  → ${withFlag.length} store(s) booking-enabled; first link=${s.bookingLink ?? "null"}`);
    if (s.bookingLink) ok("store bookingLink format", /\/booking\//.test(s.bookingLink), `link=${s.bookingLink}`);
  }
}

// ── 4. intent matrix ─────────────────────────────────────────────────────
console.log("\n[4] intent matrix (order / ambiguous)");
{
  const r1 = await http("POST", `${GW}/api/public/concierge/chat`, {
    headers: devHeaders,
    body: { sessionId: sid(), messageId: crypto.randomUUID(), text: "mua trà sữa", channel: "khachlink_home" },
  });
  ok("'mua trà sữa' → order", r1.status === 200 && r1.json?.intent === "order", `intent=${r1.json?.intent}`);

  const r2 = await http("POST", `${GW}/api/public/concierge/chat`, {
    headers: devHeaders,
    body: { sessionId: sid(), messageId: crypto.randomUUID(), text: "cửa hàng gần đây", channel: "khachlink_home" },
  });
  ok("'cửa hàng gần đây' → ambiguous", r2.status === 200 && r2.json?.intent === "ambiguous", `intent=${r2.json?.intent}`);
  ok("ambiguous vẫn chạy offering search", r2.status === 200 && Array.isArray(r2.json?.offerings));
}

// ── 5. widget-config regression ──────────────────────────────────────────
console.log("\n[5] widget-config regression");
{
  const r = await http("GET", `${GW}/api/public/concierge/widget-config`);
  ok("widget-config 200 + aiEnabled", r.status === 200 && typeof r.json?.aiEnabled === "boolean",
    `status=${r.status}`);
}

console.log(`\n== RESULT: ${pass} pass / ${fail} fail ==`);
process.exit(fail === 0 ? 0 : 1);
