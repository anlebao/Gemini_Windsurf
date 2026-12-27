#!/usr/bin/env node
/**
 * Kiểm tra website TMĐT đang chạy thật trước khi nộp hồ sơ Thông báo.
 *
 *  - Mỗi trang chính sách trả về HTTP 200 và có nội dung thật (bắt được trang 404
 *    của ứng dụng một trang, vốn vẫn trả 200).
 *  - Chân trang có mã số thuế, điện thoại, email, địa chỉ; doanh nghiệp thêm ngày cấp.
 *  - Chân trang có link tới các trang chính sách.
 *  - (Tuỳ chọn) trang thanh toán có ô tích đồng ý chưa được tích sẵn.
 *  - Báo có hay không logo online.gov.vn (chỉ gắn sau khi được xác nhận).
 *
 * Cách dùng (chạy trong thư mục đã cài playwright: npm i -D playwright):
 *   node audit-live-site.cjs --base https://example.vn --config tmdt-profile.json
 *   node audit-live-site.cjs --base https://example.vn --routes /bang-gia,/chinh-sach-bao-mat --seller ca-nhan
 *   thêm --checkout /thanh-toan để kiểm tra trang thanh toán
 *   thêm --chrome "/duong/dan/Google Chrome" nếu Playwright chưa tải trình duyệt
 *
 * Mã thoát: 0 khi không có FAIL, 1 khi có.
 */
const fs = require("fs");
const path = require("path");

function parseArgs(argv) {
  const out = {};
  for (let i = 0; i < argv.length; i++) {
    if (!argv[i].startsWith("--")) continue;
    const key = argv[i].slice(2);
    const next = argv[i + 1];
    out[key] = next && !next.startsWith("--") ? (i++, next) : true;
  }
  return out;
}

const args = parseArgs(process.argv.slice(2));
const cfg = args.config ? JSON.parse(fs.readFileSync(path.resolve(args.config), "utf8")) : {};
const base = String(args.base || cfg.baseUrl || "").replace(/\/$/, "");
if (!base) {
  console.error("Thiếu --base https://ten-mien.vn (hoặc baseUrl trong --config)");
  process.exit(1);
}
const seller = args.seller || cfg.sellerType || "ca-nhan";
const routes = args.routes
  ? String(args.routes).split(",").map((s) => s.trim()).filter(Boolean)
  : [...new Set(Object.values(cfg.policyRoutes || {}).filter(Boolean))];
if (!routes.length) {
  console.error("Không có trang nào để kiểm tra: truyền --routes hoặc policyRoutes trong --config");
  process.exit(1);
}

let chromium;
try {
  ({ chromium } = require(require.resolve("playwright", { paths: [process.cwd()] })));
} catch {
  console.error("Chưa có playwright trong thư mục này. Chạy: npm i -D playwright");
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

  // Ứng dụng một trang (SPA) thường trả 200 và hiện trang chủ/đăng nhập cho mọi đường
  // dẫn lạ. Lấy nội dung của một đường dẫn chắc chắn không tồn tại để so sánh.
  let fallback = "";
  try {
    await page.goto(`${base}/__khong-ton-tai-${Date.now()}`, { waitUntil: "networkidle", timeout: 45000 });
    fallback = await readMain();
  } catch {}
  const sameAsFallback = (t) => fallback.length > 0 && t.slice(0, 300) === fallback.slice(0, 300);

  console.log(`Kiểm tra ${base} (${seller}), ${routes.length} trang\n`);
  for (const r of routes) {
    let status = "ERR";
    let text = "";
    try {
      const res = await page.goto(base + r, { waitUntil: "networkidle", timeout: 45000 });
      status = res ? res.status() : "ERR";
      text = await readMain();
    } catch (e) {
      status = `ERR ${e.message.split("\n")[0]}`;
    }
    const looks404 = (text.length < 600 && NOT_FOUND.test(text)) || sameAsFallback(text);
    const thin = text.length < 300;
    log(status === 200 && !thin && !looks404,
      `${r} [${status}] ${text.length} ký tự${looks404 ? ", giống trang lỗi/không tồn tại" : ""}${thin ? ", quá ít nội dung" : ""}`);
  }

  await page.goto(base + "/", { waitUntil: "networkidle", timeout: 45000 });
  const f = await page.evaluate(() => {
    const el = document.querySelector("footer") || document.querySelector("[role=contentinfo]");
    const text = el ? el.innerText : "";
    const links = el ? [...el.querySelectorAll("a")].map((a) => a.getAttribute("href") || "") : [];
    return { found: !!el, text, links };
  });
  console.log("");
  log(f.found, "Có thẻ <footer> trên trang chủ");
  const flat = f.text.replace(/\s+/g, " ");
  const digits = f.text.replace(/[\s.]/g, "");
  log(/\b\d{10}(-\d{3})?\b|\b\d{12}\b/.test(flat) && /mã số thuế|mst|msdn|mã số doanh nghiệp/i.test(flat),
    "Chân trang có mã số thuế (kèm chữ 'Mã số thuế'/'MST')");
  log(/(\+84|0)\d{9,10}/.test(digits), "Chân trang có số điện thoại");
  log(/[^@\s]+@[^@\s]+\.[a-z]{2,}/i.test(flat), "Chân trang có email");
  log(/địa chỉ|trụ sở/i.test(flat), "Chân trang có địa chỉ");
  if (seller === "doanh-nghiep") {
    log(/ngày cấp|cấp ngày|đăng ký lần đầu|cấp lần đầu/i.test(flat), "Chân trang có ngày cấp ĐKDN (doanh nghiệp)");
  }
  const linked = routes.filter((r) => f.links.some((h) => h === r || h.endsWith(r) || h.startsWith(r + "#") || h.startsWith(r + "?")));
  const unlinked = routes.filter((r) => !linked.includes(r));
  log(unlinked.length === 0, `Chân trang link tới ${linked.length}/${routes.length} trang chính sách${unlinked.length ? ` (thiếu: ${unlinked.join(", ")})` : ""}`);
  const badge = f.links.some((h) => h.includes("online.gov.vn"));
  note(badge ? "Đã có link online.gov.vn ở chân trang (chỉ đúng khi hồ sơ đã được xác nhận)"
             : "Chưa có logo online.gov.vn (đúng nếu hồ sơ chưa được xác nhận)");

  if (args.checkout && args.checkout !== true) {
    await page.goto(base + args.checkout, { waitUntil: "networkidle", timeout: 45000 });
    const boxes = await page.$$eval("input[type=checkbox]", (els) => els.map((e) => e.checked));
    console.log("");
    log(boxes.length > 0, `Trang ${args.checkout} có ô tích đồng ý (${boxes.length} ô)`);
    if (boxes.length) log(boxes.some((c) => !c), "Ô tích mặc định chưa được tích");
  }

  await browser.close();
  console.log(`\n${fails ? `${fails} mục FAIL` : "Không có mục FAIL"}`);
  process.exit(fails ? 1 : 0);
})().catch((e) => { console.error("LỖI:", e.message); process.exit(1); });
