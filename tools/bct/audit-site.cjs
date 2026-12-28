#!/usr/bin/env node
/**
 * Audit storefront KhachLink trước khi nộp hồ sơ Thông báo BCT.
 * Port từ .devin/skills/thong-bao-website-bct/scripts/audit-live-site.cjs,
 * điều chỉnh cho route /store/{slug}/legal/{key} của Vạn An.
 *
 *  - Mỗi trang legal trả 200 + có nội dung thật (bắt SPA 404-giả-200).
 *  - Footer storefront có MST, SĐT, email, địa chỉ, link legal pages.
 *  - Checkout có checkbox đồng ý chưa tích sẵn (khi tenant bật legal profile).
 *  - Báo có/không badge online.gov.vn (chỉ đúng sau khi hồ sơ được xác nhận).
 *
 * Cách dùng (trong tools/bct, đã npm i):
 *   node audit-site.cjs --base https://app2-demo.timlathay.com --slug <slug>
 *   node audit-site.cjs --base https://app2-demo.timlathay.com --slug <slug> --checkout /checkout
 *   thêm --chrome "/path/to/Google Chrome" nếu chưa npx playwright install chromium
 *
 * Mã thoát: 0 khi không FAIL, 1 khi có.
 */
const path = require("path");

function parseArgs(argv) {
  const out = {};
  for (let i = 0; i < argv.length; i++) {
    if (!argv[i].startsWith("--")) continue;
    const next = argv[i + 1];
    out[argv[i].slice(2)] = next && !next.startsWith("--") ? (i++, next) : true;
  }
  return out;
}

const args = parseArgs(process.argv.slice(2));
const base = String(args.base || "").replace(/\/$/, "");
if (!base) {
  console.error("Thiếu --base https://app2-demo.timlathay.com");
  process.exit(1);
}

const LEGAL_KEYS = (args.keys ? String(args.keys).split(",") : [
  "privacy", "complaint", "price", "payment", "conditions", "delivery",
  "returnService", "warranty", "support", "terms", "rights", "about",
]).map((s) => s.trim()).filter(Boolean);

let routes;
if (args.routes) {
  routes = String(args.routes).split(",").map((s) => s.trim()).filter(Boolean);
} else if (args.slug) {
  routes = LEGAL_KEYS.map((k) => `/store/${args.slug}/legal/${k}`);
} else {
  console.error("Thiếu --slug <tenant-slug> hoặc --routes /path1,/path2");
  process.exit(1);
}
const storePath = args.slug ? `/store/${args.slug}` : (args.store || "/");

let chromium;
try {
  ({ chromium } = require(require.resolve("playwright", { paths: [process.cwd()] })));
} catch {
  console.error("Chưa có playwright. Chạy: npm i -D playwright && npx playwright install chromium");
  process.exit(1);
}

const NOT_FOUND = /\b404\b|không tìm thấy trang|page not found|not found/i;
let fails = 0;
const log = (ok, msg) => { if (!ok) fails++; console.log(`${ok ? "OK  " : "FAIL"} ${msg}`); };
const note = (msg) => console.log(`NOTE ${msg}`);

async function launch() {
  if (args.chrome) return chromium.launch({ executablePath: args.chrome });
  for (const channel of [undefined, "chrome", "msedge"]) {
    try { return await chromium.launch(channel ? { channel } : {}); } catch {}
  }
  throw new Error("Không mở được trình duyệt. Chạy 'npx playwright install chromium' hoặc truyền --chrome");
}

(async () => {
  const browser = await launch();
  const page = await browser.newPage({ viewport: { width: 1366, height: 900 } });

  const readMain = () => page.evaluate(() => {
    const el = document.querySelector("main") || document.body;
    return el ? el.innerText.replace(/\s+/g, " ").trim() : "";
  });

  // Blazor WASM hydrate sau networkidle — poll tới khi main có nội dung thật
  // (không còn "Đang tải..."), tối đa 45s mỗi trang.
  async function waitHydrated() {
    await page.waitForFunction(() => {
      const el = document.querySelector("main") || document.body;
      const t = (el?.innerText || "").replace(/\s+/g, " ").trim();
      return t.length > 0 && !/đang tải|loading/i.test(t);
    }, { timeout: 45000 }).catch(() => {});
  }

  // SPA baseline: route chắc chắn không tồn tại
  let fallback = "";
  try {
    await page.goto(`${base}/__khong-ton-tai-${Date.now()}`, { waitUntil: "networkidle", timeout: 45000 });
    await waitHydrated();
    fallback = await readMain();
  } catch {}
  const sameAsFallback = (t) => fallback.length > 0 && t.slice(0, 300) === fallback.slice(0, 300);

  console.log(`Audit ${base} storefront '${args.slug || storePath}' — ${routes.length} trang legal\n`);
  for (const r of routes) {
    let status = "ERR", text = "";
    try {
      const res = await page.goto(base + r, { waitUntil: "networkidle", timeout: 45000 });
      await waitHydrated();
      status = res ? res.status() : "ERR";
      text = await readMain();
    } catch (e) {
      status = `ERR ${e.message.split("\n")[0]}`;
    }
    const looks404 = (text.length < 600 && NOT_FOUND.test(text)) || sameAsFallback(text);
    const thin = text.length < 300;
    log(status === 200 && !thin && !looks404,
      `${r} [${status}] ${text.length} ký tự${looks404 ? ", giống trang lỗi" : ""}${thin ? ", quá ít nội dung" : ""}`);
  }

  // Footer trên trang store
  await page.goto(base + storePath, { waitUntil: "networkidle", timeout: 45000 });
  await waitHydrated();
  await page.waitForSelector(".store-legal-footer, [data-testid=store-legal-footer]", { timeout: 15000 }).catch(() => {});
  const f = await page.evaluate(() => {
    const el = document.querySelector(".store-legal-footer, [data-testid=store-legal-footer], .tmdt-footer, [class*=legal-footer]")
      || document.querySelector("footer") || document.querySelector("[role=contentinfo]");
    const text = el ? el.innerText : "";
    const links = el ? [...el.querySelectorAll("a")].map((a) => a.getAttribute("href") || "") : [];
    return { found: !!el, text, links };
  });
  console.log("");
  log(f.found, "Trang store có footer (store-legal-footer)");
  const flat = f.text.replace(/\s+/g, " ");
  const digits = f.text.replace(/[\s.]/g, "");
  log(/\b\d{10}(-\d{3})?\b|\b\d{12}\b/.test(flat) && /mã số thuế|mst|msdn|mã số doanh nghiệp/i.test(flat),
    "Footer có mã số thuế (kèm nhãn 'Mã số thuế'/'MST')");
  log(/(\+84|0)\d{9,10}/.test(digits), "Footer có số điện thoại");
  log(/[^@\s]+@[^@\s]+\.[a-z]{2,}/i.test(flat), "Footer có email");
  log(/địa chỉ|trụ sở/i.test(flat), "Footer có địa chỉ");
  const linked = routes.filter((r) => f.links.some((h) => h === r || h.endsWith(r) || h.startsWith(r + "#") || h.startsWith(r + "?")));
  const unlinked = routes.filter((r) => !linked.includes(r));
  log(unlinked.length === 0, `Footer link tới ${linked.length}/${routes.length} trang legal${unlinked.length ? ` (thiếu: ${unlinked.join(", ")})` : ""}`);
  const badge = f.links.some((h) => h.includes("online.gov.vn"));
  note(badge ? "Đã có link online.gov.vn ở footer (đúng khi hồ sơ đã xác nhận)"
             : "Chưa có badge online.gov.vn (đúng nếu hồ sơ chưa được xác nhận)");

  if (args.checkout && args.checkout !== true) {
    await page.goto(base + args.checkout, { waitUntil: "networkidle", timeout: 45000 });
    await waitHydrated();
    const boxes = await page.$$eval("input[type=checkbox]", (els) => els.map((e) => e.checked));
    console.log("");
    log(boxes.length > 0, `Trang ${args.checkout} có ô tích đồng ý (${boxes.length} ô)`);
    if (boxes.length) log(boxes.some((c) => !c), "Ô tích mặc định chưa được tích");
  }

  await browser.close();
  console.log(`\n${fails ? `${fails} mục FAIL` : "Không có mục FAIL"}`);
  process.exit(fails ? 1 : 0);
})().catch((e) => { console.error("LỖI:", e.message); process.exit(1); });
