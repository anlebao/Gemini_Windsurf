// I2 Conversation Starters — production RV sweep (api2.khachvip.online)
// Checks:
//   1. T-I5 rate-limit 'realtime-public': burst 70 GET my/conversations same
//      device-id → first ~60 = 200, then 429 (window 60/min, queue 0).
//   2. Catalog /search trả tenantSlug (product card → tenant owner deep-link).
//   3. Storefront deep-link pages load: /store/{slug}?chat=open|ai&q= (200 HTML).
//   4. Shop inbox totalUnread contract (staff JWT từ VPS secret — reuse env).
// Usage: node conversation-starters-i2-rv.mjs
//   env: GATEWAY=https://api2.khachvip.online KL=https://khachvip.online
//        STAFF_JWT=<owner jwt> (optional — skip check 4 nếu thiếu)

const GW = process.env.GATEWAY ?? "https://api2.khachvip.online";
const KL = process.env.KL ?? "https://diemthuong2.khachvip.online";
const STAFF_JWT = process.env.STAFF_JWT ?? "";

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

console.log("== I2 RV sweep ==", GW, KL);

// ── 1. T-I5 rate-limit burst (read-only endpoint, no prod data pollution) ──
console.log("\n[1] rate-limit realtime-public — burst 70x GET my/conversations");
{
  let first429 = -1, count200 = 0;
  for (let i = 1; i <= 70; i++) {
    const r = await http("GET", `${GW}/api/realtime/my/conversations`, { headers: devHeaders });
    if (r.status === 200) count200++;
    else if (r.status === 429 && first429 < 0) first429 = i;
    else if (r.status !== 200 && r.status !== 429) { console.log(`  ! unexpected ${r.status} at req ${i}`); break; }
  }
  ok("burst reaches 429", first429 > 0, `(first 429 at req ${first429}, 200s=${count200})`);
  ok("~60 permits before 429", first429 >= 55 && first429 <= 66, `first429=${first429}`);

  // partition check: a DIFFERENT device-id must NOT be limited by the burst above
  const other = await http("GET", `${GW}/api/realtime/my/conversations`,
    { headers: { "X-Customer-Device-Id": crypto.randomUUID() } });
  ok("identity partition — other device unaffected", other.status === 200, `status=${other.status}`);
}

// ── 2. Catalog search trả tenantSlug field (value null cho tenant không slug) ──
console.log("\n[2] catalog search → tenantSlug field present");
{
  const r = await http("GET", `${GW}/api/catalog/search?q=com&pageSize=10`);
  const items = r.json?.products ?? [];
  const withField = items.filter(p => Object.hasOwn(p, "tenantSlug"));
  ok("search 200 + items", r.status === 200 && items.length > 0, `status=${r.status} items=${items.length}`);
  ok("items carry tenantSlug field", items.length > 0 && withField.length === items.length,
    `${withField.length}/${items.length}`);
}

// ── 3. Storefront deep-link pages 200 ────────────────────────────────────
console.log("\n[3] storefront deep-links load");
{
  // resolve một slug thật từ /api/tenants/search (FeaturedProducts có thể trống
  // / tenant giả không slug — tenant search là nguồn slug đáng tin trên prod).
  const r = await http("GET", `${GW}/api/tenants/search`);
  const items = r.json?.results ?? [];
  const slug = items.find(p => p.slug)?.slug;
  if (slug) {
    for (const q of ["?chat=ai", "?chat=open", `?chat=ai&q=${encodeURIComponent("Còn mở cửa không?")}`]) {
      const res = await fetch(`${KL}/store/${slug}${q}`);
      ok(`GET /store/${slug}${q} → 200`, res.status === 200, `status=${res.status}`);
    }
  } else {
    console.log("  SKIP — no slug found in catalog results");
  }
}

// ── 4. Shop inbox totalUnread (staff JWT optional) ───────────────────────
console.log("\n[4] shop inbox totalUnread contract");
{
  if (!STAFF_JWT) { console.log("  SKIP — STAFF_JWT not set"); }
  else {
    const r = await http("GET", `${GW}/api/realtime/shop/conversations`,
      { headers: { Authorization: `Bearer ${STAFF_JWT}` } });
    ok("shop conversations 200", r.status === 200, `status=${r.status}`);
    ok("totalUnread field present", typeof (r.json?.totalUnread) === "number",
      `totalUnread=${r.json?.totalUnread}`);
  }
}

console.log(`\n== RESULT: ${pass} pass / ${fail} fail ==`);
process.exit(fail === 0 ? 0 : 1);
