#!/usr/bin/env node
/**
 * Xuất bộ hồ sơ PDF chuẩn thể thức Nghị định 30/2020/NĐ-CP và HTML đăng web
 * từ thư mục templates/ theo tệp cấu hình tmdt-profile.json.
 *
 * Usage:
 *   node build-dossier-pdfs.cjs --config tmdt-profile.json --out ho-so-tmdt [--chrome "/duong/dan/Google Chrome"]
 *
 * Gốc: vbc-official/vn-tmdt-compliance (MIT). Thêm tuỳ chọn --chrome.
 */
const fs = require("fs");
const path = require("path");

const args = Object.fromEntries(
  process.argv.slice(2).reduce(
    (acc, v, i, a) => (v.startsWith("--") ? [...acc, [v.slice(2), a[i + 1] && !a[i + 1].startsWith("--") ? a[i + 1] : true]] : acc),
    []
  )
);

const { chromium } = require(require.resolve("playwright", { paths: [process.cwd()] }));
const { PDFDocument, StandardFonts, rgb } = require(require.resolve("pdf-lib", { paths: [process.cwd()] }));

const TPL_DIR = path.resolve(__dirname, "..", "assets", "templates");
const cfg = JSON.parse(fs.readFileSync(path.resolve(args.config || "tmdt-profile.json"), "utf8"));
const OUT = path.resolve(args.out || "ho-so-tmdt");
const WEB_OUT = path.join(OUT, "web-html");

const issueNo = cfg.issueNo || `01/QĐ-${cfg.abbr || "DN"}`;
const [dd, mm, yyyy] = (cfg.issueDate || "01/07/2026").split("/");
const dateLong = `ngày ${dd} tháng ${mm} năm ${yyyy}`;
const city = (cfg.address || "").split(",").map((s) => s.trim()).filter(Boolean).slice(-2, -1)[0]?.replace(/^(Tỉnh|Thành phố|TP\.?)\s*/i, "") || "Việt Nam";
const banHanhLine = `(Ban hành kèm theo Quyết định số ${issueNo} ${dateLong} của ${cfg.representativeTitle || "Giám đốc"} ${cfg.legalName})`;

const R = cfg.policyRoutes || {};
const DOCS = [
  { key: "privacy", src: "01-bao-mat-du-lieu-ca-nhan.html", pdf: "01-Chinh-sach-bao-mat.pdf", title: "Chính sách bảo mật thông tin cá nhân", route: R.privacy || "/chinh-sach-bao-mat" },
  { key: "complaint", src: "02-tiep-nhan-giai-quyet-khieu-nai.html", pdf: "02-Phuong-thuc-tiep-nhan-giai-quyet-khieu-nai.pdf", title: "Phương thức tiếp nhận và giải quyết phản ánh, yêu cầu, khiếu nại", route: R.complaint || "/co-che-giai-quyet-khieu-nai" },
  { key: "price", src: "03-chinh-sach-gia-va-thue.html", pdf: "03-Chinh-sach-gia.pdf", title: "Chính sách giá", route: R.price || "/chinh-sach-gia" },
  { key: "payment", src: "04-chinh-sach-thanh-toan.html", pdf: "04-Chinh-sach-thanh-toan.pdf", title: "Chính sách thanh toán", route: R.payment || "/chinh-sach-thanh-toan" },
  { key: "conditions", src: "05-dieu-kien-han-che-cung-cap.html", pdf: "05-Dieu-kien-han-che.pdf", title: "Điều kiện, hạn chế trong việc cung cấp hàng hóa, dịch vụ", route: R.conditions || "/dieu-kien-cung-cap-dich-vu" },
  { key: "returnService", src: "06-giao-nhan-doi-tra-cham-dut-hoan-tien.html", pdf: "06-Chinh-sach-giao-hang-cung-cap-dich-vu-cham-dut-hoan-tien.pdf", title: "Phương thức cung cấp, giao nhận, chấm dứt dịch vụ và hoàn tiền", route: R.returnService || "/chinh-sach-hoan-tien-cham-dut-dich-vu" },
  { key: "support", src: "07-ho-tro-truc-tuyen.html", pdf: "07-Hinh-thuc-ho-tro-truc-tuyen.pdf", title: "Hình thức hỗ trợ trực tuyến", route: R.support || "/ho-tro-truc-tuyen" },
  { key: "terms", src: "08-dieu-khoan-giao-dich-chung.html", pdf: "08-Dieu-khoan-giao-dich-chung.pdf", title: "Điều khoản sử dụng và điều kiện giao dịch chung", route: R.terms || "/dieu-khoan" },
  { key: "rights", src: "09-quyen-va-nghia-vu-cac-ben.html", pdf: "09-Quyen-va-nghia-vu-cua-cac-ben.pdf", title: "Quyền và nghĩa vụ của các bên khi giao dịch", route: R.rights || "/quyen-va-nghia-vu-cua-cac-ben" },
];

const PDF_CSS = `*{box-sizing:border-box}body{font-family:"Times New Roman",Times,serif;font-size:14pt;line-height:1.35;color:#000;margin:0}
.hdr{width:100%;border-collapse:collapse;margin-bottom:5mm;border:none}.hdr td{border:none;padding:0;vertical-align:top;text-align:center}
.hdr-l{width:42%;font-size:12pt}.hdr-r{width:58%;font-size:12pt}.co-name{font-weight:bold;text-transform:uppercase;line-height:1.25}
.short-line{width:42%;height:0;border-top:1px solid #000;margin:2mm auto 2.5mm}.quoc-hieu{font-weight:bold;text-transform:uppercase;white-space:nowrap;font-size:12pt}
.tieu-ngu{font-weight:bold;font-size:13pt;display:inline-block;border-bottom:1px solid #000;padding-bottom:.5mm;margin-top:1mm}
.ngay-thang{font-style:italic;font-size:13pt;margin-top:3mm}.ten-loai{text-align:center;font-size:14pt;font-weight:bold;text-transform:uppercase;margin:3mm 0 1mm}
.trich-yeu{text-align:center;font-size:14pt;font-weight:bold;margin:0 0 2mm;line-height:1.3}.ban-hanh{text-align:center;font-style:italic;font-size:13pt;margin:0 0 2mm;line-height:1.3}
.title-line{width:38%;height:0;border-top:1px solid #000;margin:2mm auto 5mm}.chu-quyet-dinh{text-align:center;font-weight:bold;text-transform:uppercase;font-size:14pt;margin:3mm 0}
.can-cu{font-style:italic;text-align:justify;text-indent:1.27cm;margin:0 0 2mm}.quyet-dinh-label{text-align:center;font-weight:bold;text-transform:uppercase;font-size:14pt;margin:4mm 0 3mm}
p{margin:0 0 2.5mm;text-align:justify;text-indent:1.27cm}p.dieu{font-weight:bold;text-indent:1.27cm;margin:3.5mm 0 2mm}
table:not(.hdr):not(.sign-wrap){width:100%;border-collapse:collapse;margin:2.5mm 0 4mm;font-size:12.5pt}
table:not(.hdr):not(.sign-wrap) td,table:not(.hdr):not(.sign-wrap) th{border:1px solid #000;padding:1.8mm 2.5mm;vertical-align:top;text-align:left}
table:not(.hdr):not(.sign-wrap) th{font-weight:bold;text-align:center}
.sign-wrap{margin-top:8mm;width:100%;border-collapse:collapse;page-break-inside:avoid;border:none}.sign-wrap td{border:none;padding:0;vertical-align:top}
.noi-nhan{width:54%;font-size:11pt;line-height:1.3}.sign-col{width:46%;text-align:center;font-size:14pt}.sign-space{height:28mm}`;

const PDF_OPTS = { format: "A4", printBackground: true, displayHeaderFooter: false, margin: { top: "20mm", bottom: "20mm", left: "30mm", right: "15mm" } };

function applyVars(tpl, route = "") {
  const baseUrl = String(cfg.baseUrl || "").replace(/\/$/, "");
  const vatHtml = cfg.vatIncludedInPrice
    ? "Giá niêm yết trên website là giá đã bao gồm thuế GTGT; không phát sinh phí ẩn."
    : "Toàn bộ giá niêm yết trên trang danh mục là giá chưa bao gồm thuế GTGT (10%); tại màn hình đặt mua trước khi khách hàng xác nhận thanh toán, hệ thống tự động hiển thị tách riêng giá trị tạm tính, tiền thuế GTGT 10% và tổng số tiền thanh toán.";
  const linksRows = DOCS.map((d, i) => `<tr><td style="text-align:center">${i + 1}</td><td>${d.title}</td><td>${baseUrl}${d.route}</td></tr>`).join("");
  const policyTable = `<table><thead><tr><th style="width:8%">STT</th><th style="width:46%">Tên văn bản quy định</th><th style="width:46%">Đường dẫn công khai trên website</th></tr></thead><tbody>${linksRows}</tbody></table>`;

  const map = {
    legalName: cfg.legalName || "", legalNameEn: cfg.legalNameEn || "", brandName: cfg.brandName || cfg.legalName || "",
    domainName: cfg.domainName || "", baseUrl, issueNo, dateLong, city,
    abbr: cfg.abbr || "DN", businessLicenseNo: cfg.businessLicenseNo || cfg.taxCode || "",
    licenseIssueDate: cfg.licenseIssueDate || "", licenseIssuePlace: cfg.licenseIssuePlace || "",
    address: cfg.address || "", representativeName: cfg.representativeName || "",
    representativeTitle: cfg.representativeTitle || "Giám đốc",
    representativeTitleUpper: (cfg.representativeTitle || "Giám đốc").toUpperCase(),
    representerCCCD: cfg.representerCCCD || "", ispName: cfg.ispName || "",
    contactPhone: cfg.contactPhone || "", contactEmail: cfg.contactEmail || "",
    registeredPhone: cfg.registeredPhone || cfg.contactPhone || "",
    registeredEmail: cfg.registeredEmail || cfg.contactEmail || "",
    workingHours: cfg.workingHours || "", goodsDescription: cfg.goodsDescription || "",
    conditionalBusinessNote: cfg.conditionalBusinessNote || "Không kinh doanh hàng hóa thuộc danh mục cấm",
    bankName: cfg.bankAccount?.bank || "", bankNumber: cfg.bankAccount?.number || "", bankHolder: cfg.bankAccount?.holder || cfg.legalName || "",
    vatStatementHtml: vatHtml, route, rightsRoute: R.rights || "/quyen-va-nghia-vu-cua-cac-ben",
    POLICY_LINKS_TABLE: policyTable,
  };
  return tpl.replace(/\{\{([A-Za-z0-9_]+)\}\}/g, (_, k) => (map[k] !== undefined ? map[k] : `{{${k}}}`));
}

const buildHeader = (withNumDate, num) => `<table class="hdr"><tr>
  <td class="hdr-l"><div class="co-name">${cfg.legalName}</div><div class="short-line"></div>${withNumDate ? `<div>Số: ${num}</div>` : ""}</td>
  <td class="hdr-r"><div class="quoc-hieu">CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM</div><div><span class="tieu-ngu">Độc lập - Tự do - Hạnh phúc</span></div>${withNumDate ? `<div class="ngay-thang">${city}, ${dateLong}</div>` : ""}</td>
</tr></table>`;

const buildSign = (withNoiNhan, note = "") => `<table class="sign-wrap"><tr>
  <td class="noi-nhan">${withNoiNhan ? `<div><b><i>Nơi nhận:</i></b></div><div>- Như Điều 3;</div><div>- Sở Công Thương ${city} (để báo cáo);</div><div>- Website ${cfg.domainName} (để công khai);</div><div>- Lưu: VT.</div>` : ""}</td>
  <td class="sign-col"><div><b>${(cfg.representativeTitle || "Giám đốc").toUpperCase()}</b></div>${note ? `<div style="font-size:11pt;font-style:italic">${note}</div>` : ""}<div class="sign-space"></div><div><b>${cfg.representativeName}</b></div></td>
</tr></table>`;

async function renderNumbered(page, html) {
  await page.setContent(`<!doctype html><html lang="vi"><head><meta charset="utf-8"/><style>${PDF_CSS}</style></head><body>${html}</body></html>`, { waitUntil: "load" });
  const raw = await page.pdf(PDF_OPTS);
  const doc = await PDFDocument.load(raw);
  const font = await doc.embedFont(StandardFonts.TimesRoman);
  const pages = doc.getPages();
  const topY = 297 * 2.83465 - 12 * 2.83465;
  for (let i = 1; i < pages.length; i++) {
    const p = pages[i];
    const lbl = String(i + 1);
    p.drawText(lbl, { x: (p.getSize().width - font.widthOfTextAtSize(lbl, 13)) / 2, y: topY, size: 13, font, color: rgb(0, 0, 0) });
  }
  return doc.save();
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
  fs.mkdirSync(WEB_OUT, { recursive: true });

  let browser;
  if (args.chrome) browser = await chromium.launch({ executablePath: args.chrome });
  for (const ch of browser ? [] : args.channel ? [args.channel] : [undefined, "msedge", "chrome"]) {
    try { browser = await chromium.launch(ch ? { channel: ch } : {}); break; } catch {}
  }
  if (!browser) throw new Error("Không khởi chạy được trình duyệt Playwright.");
  const page = await browser.newPage();

  const tkHtml = buildHeader(true, `01/TK-${cfg.abbr || "DN"}`) + applyVars(fs.readFileSync(path.join(TPL_DIR, "00-to-khai-mau-so-01.html"), "utf8")) + buildSign(false, "(Ký, ghi rõ họ tên, chức danh và đóng dấu)");
  const tkBytes = await renderNumbered(page, tkHtml);
  fs.writeFileSync(path.join(OUT, "00-To-khai-Mau-so-01-ND248-2026.pdf"), tkBytes);

  const qdHtml = buildHeader(true, issueNo) + `<div class="ten-loai">QUYẾT ĐỊNH</div><div class="trich-yeu">Về việc ban hành các quy định, chính sách giao dịch trên nền tảng thương mại điện tử ${cfg.domainName}</div><div class="title-line"></div>` + applyVars(fs.readFileSync(path.join(TPL_DIR, "00-quyet-dinh-ban-hanh.html"), "utf8")) + buildSign(true);
  const qdBytes = await renderNumbered(page, qdHtml);
  fs.writeFileSync(path.join(OUT, "00-Quyet-dinh-ban-hanh.pdf"), qdBytes);

  const pdfMap = {};
  for (const d of DOCS) {
    const frag = applyVars(fs.readFileSync(path.join(TPL_DIR, d.src), "utf8"), d.route);
    fs.writeFileSync(path.join(WEB_OUT, d.src), `<div class="policy-doc"><p><i>${banHanhLine}</i></p>\n${frag}\n</div>\n`, "utf8");
    const pdfHtml = buildHeader(false, "") + `<div class="ten-loai">QUY ĐỊNH</div><div class="trich-yeu">${d.title} trên nền tảng thương mại điện tử ${cfg.domainName}</div><div class="ban-hanh">${banHanhLine}</div><div class="title-line"></div>` + frag + buildSign(false);
    const bytes = await renderNumbered(page, pdfHtml);
    pdfMap[d.key] = bytes;
    if (d.key !== "conditions") fs.writeFileSync(path.join(OUT, d.pdf), bytes);
    console.log("OK", d.pdf);
  }

  fs.writeFileSync(path.join(OUT, "05-Dieu-kien-han-che-cung-cap-hang-hoa-dich-vu.pdf"), await mergeBuffers([pdfMap.conditions, pdfMap.terms, pdfMap.rights]));
  fs.writeFileSync(path.join(OUT, "08-To-khai-Mau-01-va-Dieu-khoan-giao-dich-chung.pdf"), await mergeBuffers([tkBytes, qdBytes, pdfMap.terms, pdfMap.rights]));
  console.log("OK merged slot 5 & slot 8 PDFs ->", OUT);
  await browser.close();
})().catch((e) => { console.error("LỖI:", e.message); process.exit(1); });
