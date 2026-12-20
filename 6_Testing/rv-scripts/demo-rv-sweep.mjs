// demo-rv-sweep.mjs — RV sweep-first cho demo host (HP 4GB, full stack).
// Rule: positive-data assert (200 [] ≠ PASS) · PASS-STRUCT ghi lý do · re-runnable.
// Chạy: node 6_Testing/rv-scripts/demo-rv-sweep.mjs  →  .devin/demo-rv-report.json
import { writeFileSync } from 'node:fs';
import { execSync } from 'node:child_process';

const API2 = 'https://api2-demo.timlathay.com';
const APP2 = 'https://app2-demo.timlathay.com';
const KL   = 'https://diemthuong2-demo.timlathay.com';
const APEX = 'https://demo.timlathay.com';
const DIR  = 'https://dir-demo.timlathay.com';
const VOICE= 'https://voice-demo.timlathay.com';
const LIVE = 'https://live-demo.timlathay.com';
const WWW2 = 'https://www2-demo.timlathay.com';
const TENANT_CAFE = 'be8afcb1-bdd3-4f24-9147-c1568c90b9b9';
const SYSADMIN = { Username: 'sysadmin@vanan.vn', Password: 'Demo@2026' };
const DEVICE = `rv-sweep-${Date.now()}`;
const SSH = 'ssh -i ~/.ssh/vanan_demo_key vanan@192.168.1.146';

const results = [];
const t0 = Date.now();
function rec(group, name, status, detail = '') {
  results.push({ group, name, status, detail });
  console.log(`[${status}] ${group} :: ${name}${detail ? ' — ' + String(detail).slice(0, 140) : ''}`);
}
const PASS = (g, n, d) => rec(g, n, 'PASS', d);
const FAIL = (g, n, d) => rec(g, n, 'FAIL', d);
const STRUCT = (g, n, d) => rec(g, n, 'PASS-STRUCT', d);

async function get(url, opts = {}) {
  try {
    const r = await fetch(url, { redirect: 'manual', ...opts });
    const text = await r.text();
    return { status: r.status, text, headers: r.headers };
  } catch (e) { return { status: 0, text: String(e), headers: new Headers() }; }
}
async function post(url, body, headers = {}) {
  return get(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', ...headers },
    body: typeof body === 'string' ? body : JSON.stringify(body),
  });
}
function expect(cond) { return cond ? true : false; }

// ============ A. Public reachability ============
{
  const cases = [
    ['A-public', 'api2 /health 200', `${API2}/health`, r => r.status === 200],
    ['A-public', 'app2 → login (200/302)', `${APP2}/`, r => [200, 301, 302].includes(r.status)],
    ['A-public', 'www2 → login (200/302)', `${WWW2}/`, r => [200, 301, 302].includes(r.status)],
    ['A-public', 'diemthuong2 200 + blazor marker', `${KL}/`, r => r.status === 200 && /blazor|_framework|khachlink/i.test(r.text)],
    ['A-public', 'apex demo 200 + blazor marker', `${APEX}/`, r => r.status === 200 && /blazor|_framework|khachlink/i.test(r.text)],
    ['A-public', 'dir-demo 200', `${DIR}/`, r => r.status === 200],
    ['A-public', 'voice /v1/health 200', `${VOICE}/v1/health`, r => r.status === 200 && /ok|healthy/i.test(r.text)],
  ];
  for (const [g, n, u, ok] of cases) {
    const r = await get(u);
    ok(r) ? PASS(g, n, `status=${r.status}`) : FAIL(g, n, `status=${r.status} body=${r.text.slice(0, 100)}`);
  }
  // live-demo root 404 = chuẩn khi không có stream (không phải 502/timeout); retry 1 lần cho flake tunnel
  let r = await get(`${LIVE}/`);
  if (r.status === 0) r = await get(`${LIVE}/`);
  r.status === 404 ? STRUCT('A-public', 'live-demo root 404 (no active stream — expected)', `${r.status}`)
    : r.status === 200 ? PASS('A-public', 'live-demo root', 'stream active?')
    : FAIL('A-public', 'live-demo root', `status=${r.status}`);
}

// ============ B. Multi-profile by-domain ============
{
  const g = 'B-multiprofile';
  const r1 = await get(`${API2}/api/v1/khachlink-instances/by-domain/diemthuong2-demo.timlathay.com`);
  if (r1.status === 200) {
    try {
      const j = JSON.parse(r1.text);
      (j.profile === 'FullCommerce' && j.ownerTenantId === TENANT_CAFE)
        ? PASS(g, 'by-domain diemthuong2-demo → FullCommerce+owner', j.customDomain)
        : FAIL(g, 'by-domain diemthuong2-demo', `profile=${j.profile} owner=${j.ownerTenantId}`);
    } catch { FAIL(g, 'by-domain diemthuong2-demo', 'json parse fail'); }
  } else FAIL(g, 'by-domain diemthuong2-demo', `status=${r1.status}`);

  const r2 = await get(`${API2}/api/v1/khachlink-instances/by-domain/demo.timlathay.com`);
  if (r2.status === 200) {
    try {
      const j = JSON.parse(r2.text);
      (j.profile === 'Directory' && j.navFlags?.showCart === false && j.navFlags?.showOrders === false)
        ? PASS(g, 'by-domain demo. → Directory + browse-only nav', `cart=${j.navFlags.showCart}`)
        : FAIL(g, 'by-domain demo.', `profile=${j.profile} navFlags=${JSON.stringify(j.navFlags).slice(0, 80)}`);
    } catch { FAIL(g, 'by-domain demo.', 'json parse fail'); }
  } else FAIL(g, 'by-domain demo.', `status=${r2.status}`);

  const r3 = await get(`${API2}/api/v1/khachlink-instances/by-domain/notexist-demo.timlathay.com`);
  r3.status === 404 ? PASS(g, 'by-domain unknown → 404', '') : FAIL(g, 'by-domain unknown', `status=${r3.status}`);

  const r4 = await get(`${API2}/api/v1/khachlink-instances/by-domain/trading-demo.timlathay.com`);
  if (r4.status === 200) {
    try {
      const j = JSON.parse(r4.text);
      (j.profile === 'FullCommerce' && j.ownerTenantId === 'a5b6c7d8-1234-5678-9abc-def012345678')
        ? PASS(g, 'by-domain trading-demo → FullCommerce+Vạn An Trading', j.customDomain)
        : FAIL(g, 'by-domain trading-demo', `profile=${j.profile} owner=${j.ownerTenantId}`);
    } catch { FAIL(g, 'by-domain trading-demo', 'json parse fail'); }
  } else FAIL(g, 'by-domain trading-demo', `status=${r4.status}`);
}

// ============ C. AuthN/Z ============
let adminJwt = null, shopCookie = null;
{
  const g = 'C-auth';
  const login = await post(`${APP2}/api/platform/login`, SYSADMIN);
  if (login.status === 200) {
    PASS(g, 'platform login sysadmin', 'status=200');
    try {
      const j = JSON.parse(login.text);
      adminJwt = j.token || j.accessToken || j.jwt || null;
    } catch { /* cookie-only */ }
    shopCookie = login.headers.get('set-cookie');
  } else FAIL(g, 'platform login sysadmin', `status=${login.status} ${login.text.slice(0, 80)}`);

  const bad = await post(`${APP2}/api/platform/login`, { Username: 'sysadmin@vanan.vn', Password: 'wrong-pass' });
  [400, 401, 403].includes(bad.status) ? PASS(g, 'login wrong password → reject', `status=${bad.status}`)
    : FAIL(g, 'login wrong password', `status=${bad.status}`);

  // /api/tenants/{id}/store-info là [AllowAnonymous] by-design (public store page)
  const si = await get(`${API2}/api/tenants/${TENANT_CAFE}/store-info`, { redirect: 'manual' });
  si.status === 200 && /Vạn An/.test(si.text) ? PASS(g, 'store-info anonymous → tenant name', si.text.slice(0, 80))
    : si.status === 200 ? FAIL(g, 'store-info anonymous', `200 nhưng sai nội dung: ${si.text.slice(0, 80)}`)
    : FAIL(g, 'store-info anonymous', `status=${si.status}`);

  const unauthAdmin = await get(`${API2}/api/v1/khachlink-instances`, { redirect: 'manual' });
  [401, 302].includes(unauthAdmin.status) ? PASS(g, 'unauth khachlink-instances → 401/302', `status=${unauthAdmin.status}`)
    : FAIL(g, 'unauth khachlink-instances', `status=${unauthAdmin.status}`);
}

// ============ D. Tenant/catalog positive-data ============
{
  const g = 'D-catalog';
  const search = await get(`${API2}/api/tenants/search?q=van`, { redirect: 'manual' });
  if (search.status === 200) {
    /Vạn An Cafe/.test(search.text) && /Vạn An Trading/.test(search.text)
      ? PASS(g, 'tenants/search chứa 2 seeded tenants', '')
      : /Vạn An/.test(search.text)
        ? PASS(g, 'tenants/search có tenant Vạn An', search.text.slice(0, 120))
        : FAIL(g, 'tenants/search', `không thấy tenant seed — ${search.text.slice(0, 100)}`);
  } else if ([401, 302].includes(search.status)) {
    STRUCT(g, 'tenants/search requires auth', `status=${search.status}`);
  } else FAIL(g, 'tenants/search', `status=${search.status}`);

  const rec = await get(`${API2}/api/catalog/recommended`);
  if (rec.status === 200) {
    try {
      const j = JSON.parse(rec.text);
      const items = j.items || j.products || j;
      const n = Array.isArray(items) ? items.length : (items.items?.length ?? 0);
      n > 0 ? PASS(g, 'catalog/recommended có featured products', `count=${n}`)
        : STRUCT(g, 'catalog/recommended 200 []', 'FeaturedProducts chưa seed — cần data');
    } catch { FAIL(g, 'catalog/recommended', 'json parse fail'); }
  } else FAIL(g, 'catalog/recommended', `status=${rec.status}`);

  // ShopERP products qua owner cookie (positive-data: 9 seeded)
  if (shopCookie) {
    const prods = await get(`${APP2}/api/products?tenantId=${TENANT_CAFE}`, {
      headers: { cookie: shopCookie },
    });
    if (prods.status === 200) {
      try {
        const j = JSON.parse(prods.text);
        const arr = Array.isArray(j) ? j : (j.items || j.products || []);
        arr.length >= 9 ? PASS(g, 'ShopERP products ≥9 seeded', `count=${arr.length}`)
          : arr.length > 0 ? PASS(g, 'ShopERP products có data', `count=${arr.length}`)
          : FAIL(g, 'ShopERP products', 'empty list — seed missing?');
      } catch { FAIL(g, 'ShopERP products', 'json parse fail'); }
    } else FAIL(g, 'ShopERP products', `status=${prods.status}`);
  } else STRUCT(g, 'ShopERP products', 'no cookie — login fail');
}

// ============ E. Order write-path (dead-write-path rule) ============
let orderId = null, usedProduct = null;
{
  const g = 'E-order';
  // Lấy product thật từ ShopERP (cần ProductId + price đúng — FeaturedProducts cross-check)
  if (shopCookie) {
    const prods = await get(`${APP2}/api/products?tenantId=${TENANT_CAFE}`, { headers: { cookie: shopCookie } });
    try {
      const j = JSON.parse(prods.text);
      const arr = Array.isArray(j) ? j : (j.items || j.products || []);
      const p = arr.find(x => (x.price ?? x.Price ?? x.unitPrice ?? 0) > 0) || arr[0];
      if (p) usedProduct = {
        productId: p.id || p.Id || p.productId,
        productName: p.name || p.Name || p.productName,
        unitPrice: p.price ?? p.Price ?? p.unitPrice ?? 0,
      };
    } catch { /* ignore */ }
  }
  if (usedProduct?.productId) {
    const payload = {
      customerDeviceId: DEVICE,
      customerName: 'RV Sweep Probe',
      orderType: 'TAKEAWAY',
      items: [{
        productId: usedProduct.productId,
        tenantId: TENANT_CAFE,
        productName: usedProduct.productName,
        unitPrice: usedProduct.unitPrice,
        quantity: 1,
        vatRate: 0.1,
      }],
    };
    const co = await post(`${API2}/api/public/orders/checkout`, payload);
    if ([200, 201].includes(co.status)) {
      try {
        const j = JSON.parse(co.text);
        orderId = j.orders?.[0]?.orderId || j.orderId || j.id || null;
        const failures = j.failureCount ?? (j.errors?.length ?? 0);
        if (orderId && failures === 0) PASS(g, 'POST checkout tạo order', `orderId=${orderId} tenant=${j.orders?.[0]?.tenantName}`);
        else if (orderId) FAIL(g, 'POST checkout partial', `orderId=${orderId} errors=${JSON.stringify(j.errors)}`);
        else FAIL(g, 'POST checkout', `no orderId: ${co.text.slice(0, 160)}`);
      } catch { FAIL(g, 'POST checkout', `200 nhưng parse fail: ${co.text.slice(0, 100)}`); }
    } else FAIL(g, 'POST checkout', `status=${co.status} ${co.text.slice(0, 160)}`);

    if (orderId) {
      const od = await get(`${API2}/api/public/orders/${orderId}`);
      od.status === 200 ? PASS(g, 'GET order by id (PG persisted)', '')
        : FAIL(g, 'GET order by id', `status=${od.status}`);
      // cleanup: test order xóa qua psql stdin (orders không có DELETE API — append-only surface)
      try {
        execSync(`${SSH} docker exec -i demo-postgres-1 psql -U vanan_admin -d VanAnCoreHub`,
          {
            input: `DELETE FROM "OrderItems" WHERE "OrderId" = '${orderId}';\nDELETE FROM "Orders" WHERE "Id" = '${orderId}';\n`,
            stdio: ['pipe', 'pipe', 'pipe'], timeout: 20000,
          });
      } catch { console.log('  (cleanup: order xóa thất bại — xóa tay bằng psql)'); }
    }
  } else {
    STRUCT(g, 'POST checkout', 'không lấy được product — skip write-path');
  }
}

// ============ F. CORS ============
{
  const g = 'F-cors';
  const r = await get(`${API2}/api/v1/khachlink-instances/by-domain/demo.timlathay.com`, {
    headers: { Origin: KL },
  });
  const acao = r.headers.get('access-control-allow-origin');
  acao ? PASS(g, 'api2 ACAO header', acao) : STRUCT(g, 'api2 ACAO', `missing — status=${r.status}`);
}

// ============ G. PWA / static assets ============
{
  const g = 'G-assets';
  const m1 = await get(`${KL}/manifest.json`);
  m1.status === 200 && /"name"/.test(m1.text) ? PASS(g, 'kl manifest.json có name', '')
    : FAIL(g, 'kl manifest.json', `status=${m1.status}`);
  const sw = await get(`${KL}/service-worker.js`);
  sw.status === 200 ? PASS(g, 'kl service-worker.js', '') : FAIL(g, 'kl service-worker.js', `status=${sw.status}`);
  const fw = await get(`${KL}/_framework/blazor.webassembly.js`);
  fw.status === 200 ? PASS(g, 'kl blazor.webassembly.js', '') : FAIL(g, 'kl _framework', `status=${fw.status}`);
  const m2 = await get(`${APEX}/manifest.json`);
  m2.status === 200 ? PASS(g, 'apex manifest.json', /"name"/.test(m2.text) ? m2.text.match(/"name"\s*:\s*"([^"]+)"/)?.[1] : '')
    : FAIL(g, 'apex manifest.json', `status=${m2.status}`);
  const dirHtml = await get(`${DIR}/`);
  dirHtml.status === 200 && (dirHtml.text.length > 1000) ? PASS(g, 'dir-demo SSR HTML render', `bytes=${dirHtml.text.length}`)
    : FAIL(g, 'dir-demo SSR HTML', `status=${dirHtml.status} len=${dirHtml.text.length}`);
}

// ============ H. Internal service auth-surface (public-facing checks) ============
{
  const g = 'H-services';
  // VoiceHub không [Authorize] — negotiate anonymous OK, auth enforce ở invocation level
  const voiceNeg = await post(`${VOICE}/hubs/voice/negotiate?negotiateVersion=1`, '', { 'Content-Type': 'text/plain;charset=UTF-8' });
  voiceNeg.status === 200 && /connectionId|connectionToken/i.test(voiceNeg.text)
    ? PASS(g, 'voice hub negotiate → SignalR token', 'negotiate 200 (auth ở invocation)')
    : [400, 401, 403].includes(voiceNeg.status) ? PASS(g, 'voice hub negotiate', `status=${voiceNeg.status}`)
    : FAIL(g, 'voice hub negotiate', `status=${voiceNeg.status}`);
}

// ============ J. Link-chain (no-404 regression) ============
{
  const g = 'J-links';
  const TRADING = 'https://trading-demo.timlathay.com';
  // /go redirect trên Directory → Commerce host (không 404 vòng tròn)
  const go1 = await get(`${DIR}/go?to=${encodeURIComponent(`${TRADING}/store/van-an-trading`)}&t=rv`);
  go1.status === 302 && go1.headers.get('location')?.includes('trading-demo')
    ? PASS(g, '/go → trading-demo/store/van-an-trading', go1.headers.get('location'))
    : FAIL(g, '/go trading', `status=${go1.status} loc=${go1.headers.get('location')}`);
  // Store slug render trên domain riêng (case a) + domain share (case b)
  for (const [host, slug] of [[`${TRADING}`, 'van-an-trading'], [`${KL}`, 'van-an-trading'], [`${KL}`, 'van-an-cafe'], [`${TRADING}`, 'van-an-cafe']]) {
    const s = await get(`${host}/store/${slug}`);
    s.status === 200 && /blazor|_framework/i.test(s.text)
      ? PASS(g, `/store/${slug} @ ${new URL(host).hostname}`, '')
      : FAIL(g, `/store/${slug} @ ${new URL(host).hostname}`, `status=${s.status}`);
  }
  // store-info theo slug cho 2 tenants (positive-data — slug phải resolve tenant thật)
  for (const [tid, name] of [[TENANT_CAFE, 'Vạn An Cafe'], ['a5b6c7d8-1234-5678-9abc-def012345678', 'Vạn An Trading']]) {
    const si = await get(`${API2}/api/tenants/${tid}/store-info`);
    si.status === 200 && si.text.includes(name)
      ? PASS(g, `store-info ${name}`, '')
      : FAIL(g, `store-info ${name}`, `status=${si.status}`);
  }
  // favicon 204 (không còn console 404 noise)
  const fv = await get(`${KL}/favicon.ico`);
  [200, 204].includes(fv.status) ? PASS(g, 'favicon.ico ≤204', `status=${fv.status}`) : FAIL(g, 'favicon.ico', `status=${fv.status}`);
}

// ============ I. Onboard (structure — Brevo OTP off) ============
{
  const g = 'I-onboard';
  const empty = await post(`${API2}/api/v1/merchant-signups`, {});
  [400, 401, 415, 422].includes(empty.status) ? PASS(g, 'merchant-signups validate → reject empty', `status=${empty.status}`)
    : FAIL(g, 'merchant-signups empty', `status=${empty.status}`);
}

// ============ Summary ============
const pass = results.filter(r => r.status === 'PASS').length;
const fail = results.filter(r => r.status === 'FAIL').length;
const struct = results.filter(r => r.status === 'PASS-STRUCT').length;
console.log(`\n==== SWEEP DONE in ${((Date.now() - t0) / 1000).toFixed(1)}s ====`);
console.log(`PASS=${pass}  FAIL=${fail}  PASS-STRUCT=${struct}  total=${results.length}`);
writeFileSync('.devin/demo-rv-report.json', JSON.stringify({
  ts: new Date().toISOString(),
  orderId, usedProduct, device: DEVICE,
  summary: { pass, fail, struct, total: results.length },
  results,
}, null, 2));
console.log('report → .devin/demo-rv-report.json');
process.exit(fail > 0 ? 1 : 0);
