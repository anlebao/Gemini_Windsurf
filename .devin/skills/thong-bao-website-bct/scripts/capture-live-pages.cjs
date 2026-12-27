#!/usr/bin/env node
/**
 * Chụp các trang chính sách đang chạy trên website thành PDF A4, mỗi dòng hồ sơ một
 * file, để tải lên 8 dòng đính kèm trên online.gov.vn (lộ trình gọn).
 *
 * Cách dùng (chạy trong thư mục đã cài: npm i -D playwright pdf-lib):
 *   node capture-live-pages.cjs --base https://example.vn --map dossier-map.json --out ho-so-pdf
 *   thêm --chrome "/duong/dan/Google Chrome" nếu Playwright chưa tải trình duyệt
 *
 * dossier-map.json: { "1-chinh-sach-bao-mat.pdf": ["/chinh-sach-bao-mat"], ... }
 * Một dòng có nhiều trang thì các trang được gộp theo thứ tự (cần pdf-lib); thiếu
 * pdf-lib thì ghi từng trang ra file riêng và báo lại.
 */
const fs = require("fs");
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
if (!base || !args.map) {
  console.error("Cách dùng: node capture-live-pages.cjs --base https://ten-mien.vn --map dossier-map.json --out ho-so-pdf");
  process.exit(1);
}
const map = JSON.parse(fs.readFileSync(path.resolve(args.map), "utf8"));
const OUT = path.resolve(args.out || "ho-so-pdf");

const load = (name) => require(require.resolve(name, { paths: [process.cwd()] }));
let chromium, PDFDocument = null;
try { ({ chromium } = load("playwright")); } catch {
  console.error("Chưa có playwright trong thư mục này. Chạy: npm i -D playwright pdf-lib");
  process.exit(1);
}
try { ({ PDFDocument } = load("pdf-lib")); } catch {}

// Hiện hết nội dung ẩn sau hiệu ứng cuộn và bỏ animation để bản in đầy đủ.
const PRINT_CSS = `*{animation:none!important;transition:none!important}
[class*=reveal],[class*=Reveal],[data-aos]{opacity:1!important;transform:none!important;filter:none!important}`;

async function launch() {
  if (args.chrome) return chromium.launch({ executablePath: args.chrome });
  for (const channel of [undefined, "chrome", "msedge"]) {
    try { return await chromium.launch(channel ? { channel } : {}); } catch {}
  }
  throw new Error("Không mở được trình duyệt. Chạy 'npx playwright install chromium' hoặc truyền --chrome");
}

async function capture(ctx, route) {
  const page = await ctx.newPage();
  const res = await page.goto(base + route, { waitUntil: "networkidle", timeout: 60000 });
  const status = res ? res.status() : 0;
  await page.evaluate(async () => {
    for (let y = 0; y < document.body.scrollHeight; y += 600) {
      window.scrollTo(0, y);
      await new Promise((r) => setTimeout(r, 120));
    }
    window.scrollTo(0, 0);
  });
  await page.addStyleTag({ content: PRINT_CSS });
  await page.waitForTimeout(800);
  await page.emulateMedia({ media: "screen" });
  const pdf = await page.pdf({ format: "A4", printBackground: true, margin: { top: "10mm", bottom: "10mm", left: "8mm", right: "8mm" } });
  await page.close();
  return { pdf, status };
}

async function merge(buffers) {
  const out = await PDFDocument.create();
  for (const b of buffers) {
    const doc = await PDFDocument.load(b);
    (await out.copyPages(doc, doc.getPageIndices())).forEach((p) => out.addPage(p));
  }
  return out.save();
}

(async () => {
  fs.mkdirSync(OUT, { recursive: true });
  const browser = await launch();
  const ctx = await browser.newContext({ reducedMotion: "reduce", viewport: { width: 1280, height: 900 } });
  let problems = 0;

  for (const [file, routes] of Object.entries(map)) {
    if (file.startsWith("_") || !Array.isArray(routes)) continue;
    const parts = [];
    for (const r of routes) {
      const { pdf, status } = await capture(ctx, r);
      if (status !== 200) { problems++; console.log(`FAIL ${r} trả về ${status}`); }
      parts.push({ r, pdf });
    }
    const kb = (b) => `${Math.round(b.length / 1024)} KB`;
    if (parts.length === 1 || PDFDocument) {
      const bytes = parts.length === 1 ? parts[0].pdf : await merge(parts.map((p) => p.pdf));
      fs.writeFileSync(path.join(OUT, file), bytes);
      console.log(`OK   ${file} <- ${routes.join(" + ")} (${kb(bytes)})`);
    } else {
      problems++;
      parts.forEach((p, i) => fs.writeFileSync(path.join(OUT, file.replace(/\.pdf$/, `-${i + 1}.pdf`)), p.pdf));
      console.log(`NOTE ${file}: chưa có pdf-lib nên ghi ${parts.length} file rời (${file.replace(/\.pdf$/, "-1.pdf")}...), cần gộp thành một file trước khi tải lên`);
    }
  }

  await browser.close();
  console.log(`\nĐã ghi vào ${OUT}. Mở từng file kiểm tra trước khi tải lên.${problems ? ` Có ${problems} vấn đề ở trên.` : ""}`);
  process.exit(problems ? 1 : 0);
})().catch((e) => { console.error("LỖI:", e.message); process.exit(1); });
