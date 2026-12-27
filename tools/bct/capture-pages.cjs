#!/usr/bin/env node
/**
 * Chụp các trang legal trên storefront thành 8 file PDF đính kèm hồ sơ
 * (lộ trình gọn). Port từ .devin/skills/thong-bao-website-bct/scripts/capture-live-pages.cjs.
 *
 * Cách dùng (trong tools/bct, đã npm i -D playwright pdf-lib):
 *   node capture-pages.cjs --base https://app2-demo.timlathay.com --slug <slug> --out out/<tenant>
 *   hoặc --map dossier-map.json (giá trị route chứa {slug} được thay bằng --slug)
 *   thêm --chrome "/path/to/Google Chrome" nếu chưa npx playwright install chromium
 *
 * dossier-map.json: { "1-chinh-sach-bao-mat.pdf": ["/store/{slug}/legal/privacy"], ... }
 * Một dòng nhiều trang thì gộp theo thứ tự (cần pdf-lib).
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
const mapPath = args.map || path.resolve(__dirname, "dossier-map.json");
if (!base || !fs.existsSync(mapPath)) {
  console.error("Cách dùng: node capture-pages.cjs --base <host> --slug <slug> [--map dossier-map.json] [--out out/x]");
  process.exit(1);
}
const slug = args.slug || "";
const rawMap = JSON.parse(fs.readFileSync(mapPath, "utf8"));
const map = {};
for (const [k, v] of Object.entries(rawMap)) {
  if (k.startsWith("_")) continue;
  map[k] = v.map((r) => r.replaceAll("{slug}", slug));
}
const OUT = path.resolve(args.out || `out/${slug || "dossier"}`);

const load = (name) => require(require.resolve(name, { paths: [process.cwd()] }));
let chromium, PDFDocument = null;
try { ({ chromium } = load("playwright")); } catch {
  console.error("Chưa có playwright. Chạy: npm i -D playwright pdf-lib");
  process.exit(1);
}
try { ({ PDFDocument } = load("pdf-lib")); } catch {
  console.error("Thiếu pdf-lib — các dòng nhiều trang sẽ xuất file riêng.");
}

// Hiện hết nội dung ẩn sau hiệu ứng cuộn + bỏ animation để bản in đầy đủ.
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
    await new Promise((r) => {
      let y = 0;
      const t = setInterval(() => { window.scrollBy(0, 800); y += 800; if (y >= document.body.scrollHeight) { clearInterval(t); r(); } }, 120);
    });
    window.scrollTo(0, 0);
  });
  await page.emulateMedia({ media: "print" });
  await page.addStyleTag({ content: PRINT_CSS });
  const pdf = await page.pdf({ format: "A4", printBackground: true, margin: { top: "15mm", bottom: "15mm", left: "18mm", right: "18mm" } });
  await page.close();
  return { pdf, status };
}

async function mergeBuffers(list) {
  const merged = await PDFDocument.create();
  for (const buf of list) {
    const d = await PDFDocument.load(buf);
    (await merged.copyPages(d, d.getPageIndices())).forEach((p) => merged.addPage(p));
  }
  return merged.save();
}

(async () => {
  fs.mkdirSync(OUT, { recursive: true });
  const browser = await launch();
  const ctx = await browser.newContext({ viewport: { width: 1366, height: 900 } });

  for (const [fileName, routeList] of Object.entries(map)) {
    const parts = [];
    let bad = false;
    for (const r of routeList) {
      try {
        const { pdf, status } = await capture(ctx, r);
        if (status !== 200) { console.error(`WARN ${r} -> HTTP ${status}`); bad = true; }
        parts.push(pdf);
      } catch (e) {
        console.error(`WARN ${r} -> ${e.message.split("\n")[0]}`); bad = true;
      }
    }
    if (!parts.length) { console.error(`FAIL ${fileName}: không chụp được trang nào`); continue; }
    if (parts.length > 1 && PDFDocument) {
      fs.writeFileSync(path.join(OUT, fileName), await mergeBuffers(parts));
    } else if (parts.length > 1) {
      parts.forEach((p, i) => fs.writeFileSync(path.join(OUT, fileName.replace(".pdf", `-part${i + 1}.pdf`)), p));
    } else {
      fs.writeFileSync(path.join(OUT, fileName), parts[0]);
    }
    console.log(`${bad ? "WARN" : "OK  "} ${fileName} (${routeList.length} trang)`);
  }

  await browser.close();
  console.log(`\nXong → ${OUT}. Mở vài file kiểm tra đủ trang, không bị cắt, có thông tin người bán.`);
})().catch((e) => { console.error("LỖI:", e.message); process.exit(1); });
