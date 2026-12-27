#!/usr/bin/env node
/**
 * Render bộ trang legal cho storefront từ template skill thong-bao-website-bct
 * + profile JSON của tenant, rồi upsert qua admin endpoint Gateway.
 *
 * Cách dùng (trong tools/bct):
 *   node generate-pages.mjs --tenant <tenantGuid> --slug <slug> --profile ./tmdt-profile.json \
 *     --api https://api2-demo.timlathay.com --token <SystemAdmin JWT> [--dry-run] [--out out/<slug>]
 *
 *   --dry-run  chỉ ghi HTML ra --out, KHÔNG gọi API (dùng để review trước).
 *   --token    SystemAdmin Bearer JWT (hoặc env BCT_ADMIN_TOKEN — không hardcode).
 *   --base     public host storefront (default https://app2.khachvip.online) — chỉ để build link trong nội dung.
 *
 * Admin contract (G1): PUT {api}/api/v1/admin/tenants/{tenantId}/legal-pages/{key}
 *   body: { "renderedHtml": "<html>", "isPublished": true }
 *
 * Profile: dùng format tmdt-profile.json của skill (xem assets/tmdt-profile.*.sample.json).
 * KHÔNG commit profile thật — .gitignore của tools/bct đã chặn.
 */
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const SKILL_TPL = path.resolve(__dirname, "../../.devin/skills/thong-bao-website-bct/assets/templates");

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
const cfg = args.profile ? JSON.parse(fs.readFileSync(path.resolve(args.profile), "utf8")) : null;
if (!cfg) {
  console.error("Thiếu --profile <tmdt-profile.json>");
  process.exit(1);
}
const slug = args.slug || cfg.slug;
const tenantId = args.tenant || cfg.tenantId;
const api = String(args.api || "https://api2.khachvip.online").replace(/\/$/, "");
const base = String(args.base || "https://app2.khachvip.online").replace(/\/$/, "");
const token = args.token === true ? null : (args.token || process.env.BCT_ADMIN_TOKEN);
const dryRun = !!args["dry-run"];
const OUT = path.resolve(args.out || `out/${slug || "pages"}`);

if (!slug) { console.error("Thiếu --slug"); process.exit(1); }
if (!dryRun && (!tenantId || !token)) {
  console.error("Upsert cần --tenant <guid> và --token <jwt> (hoặc env BCT_ADMIN_TOKEN). Dùng --dry-run để render offline.");
  process.exit(1);
}

// ---- route của từng trang trên storefront (baseUrl + route = link công khai) ----
const webBase = `${base}/store/${slug}`;
const DOCS = [
  { key: "privacy",       src: "01-bao-mat-du-lieu-ca-nhan.html",                 title: "Chính sách bảo mật thông tin cá nhân" },
  { key: "complaint",     src: "02-tiep-nhan-giai-quyet-khieu-nai.html",          title: "Phương thức tiếp nhận và giải quyết phản ánh, yêu cầu, khiếu nại" },
  { key: "price",         src: "03-chinh-sach-gia-va-thue.html",                  title: "Chính sách giá" },
  { key: "payment",       src: "04-chinh-sach-thanh-toan.html",                   title: "Chính sách thanh toán" },
  { key: "conditions",    src: "05-dieu-kien-han-che-cung-cap.html",              title: "Điều kiện, hạn chế trong việc cung cấp hàng hóa, dịch vụ" },
  { key: "returnService", src: "06-giao-nhan-doi-tra-cham-dut-hoan-tien.html",    title: "Phương thức cung cấp, giao nhận, chấm dứt dịch vụ và hoàn tiền" },
  { key: "support",       src: "07-ho-tro-truc-tuyen.html",                       title: "Hình thức hỗ trợ trực tuyến" },
  { key: "terms",         src: "08-dieu-khoan-giao-dich-chung.html",              title: "Điều khoản sử dụng và điều kiện giao dịch chung" },
  { key: "rights",        src: "09-quyen-va-nghia-vu-cua-cac-ben.html",           title: "Quyền và nghĩa vụ của các bên khi giao dịch" },
];
const legalRoute = (key) => `/legal/${key}`;

const [dd, mm, yyyy] = (cfg.issueDate || cfg.launchDate || "01/01/2026").split("/");
const dateLong = `ngày ${dd} tháng ${mm} năm ${yyyy}`;
const issueNo = cfg.issueNo || `01/QĐ-${cfg.abbr || "DN"}`;
const isDN = cfg.sellerType === "doanh-nghiep";
const banHanhLine = isDN
  ? `(Ban hành kèm theo Quyết định số ${issueNo} ${dateLong} của ${cfg.representativeTitle || "Giám đốc"} ${cfg.legalName})`
  : "";

function applyVars(tpl, route = "") {
  const vatHtml = cfg.vatIncludedInPrice
    ? "Giá niêm yết trên website là giá đã bao gồm thuế GTGT; không phát sinh phí ẩn."
    : "Toàn bộ giá niêm yết trên trang danh mục là giá chưa bao gồm thuế GTGT (10%); tại màn hình đặt mua trước khi khách hàng xác nhận thanh toán, hệ thống tự động hiển thị tách riêng giá trị tạm tính, tiền thuế GTGT 10% và tổng số tiền thanh toán.";
  const linksRows = DOCS.map((d, i) => `<tr><td style="text-align:center">${i + 1}</td><td>${d.title}</td><td>${webBase}${legalRoute(d.key)}</td></tr>`).join("");
  const policyTable = `<table><thead><tr><th style="width:8%">STT</th><th style="width:46%">Tên văn bản quy định</th><th style="width:46%">Đường dẫn công khai trên website</th></tr></thead><tbody>${linksRows}</tbody></table>`;
  const map = {
    legalName: cfg.legalName || "", legalNameEn: cfg.legalNameEn || "", brandName: cfg.brandName || cfg.legalName || "",
    domainName: cfg.domainName || "", baseUrl: webBase, issueNo, dateLong,
    city: (cfg.address || "").split(",").map((s) => s.trim()).filter(Boolean).slice(-2, -1)[0]?.replace(/^(Tỉnh|Thành phố|TP\.?)\s*/i, "") || "Việt Nam",
    abbr: cfg.abbr || "DN", businessLicenseNo: cfg.businessLicenseNo || cfg.taxCode || "",
    licenseIssueDate: cfg.licenseIssueDate || "", licenseIssuePlace: cfg.licenseIssuePlace || "",
    address: cfg.address || "", representativeName: cfg.representativeName || "",
    representativeTitle: cfg.representativeTitle || "Chủ sở hữu",
    representativeTitleUpper: (cfg.representativeTitle || "Chủ sở hữu").toUpperCase(),
    representerCCCD: cfg.representerCCCD || "", ispName: cfg.ispName || "",
    contactPhone: cfg.contactPhone || "", contactEmail: cfg.contactEmail || "",
    registeredPhone: cfg.registeredPhone || cfg.contactPhone || "",
    registeredEmail: cfg.registeredEmail || cfg.contactEmail || "",
    workingHours: cfg.workingHours || "", goodsDescription: cfg.goodsDescription || "",
    conditionalBusinessNote: cfg.conditionalBusinessNote || "Không kinh doanh hàng hóa thuộc danh mục cấm",
    bankName: cfg.bankAccount?.bank || "", bankNumber: cfg.bankAccount?.number || "", bankHolder: cfg.bankAccount?.holder || cfg.legalName || "",
    vatStatementHtml: vatHtml, route, rightsRoute: legalRoute("rights"),
    launchDate: cfg.launchDate || "",
    POLICY_LINKS_TABLE: policyTable,
  };
  return tpl.replace(/\{\{([A-Za-z0-9_]+)\}\}/g, (_, k) => (map[k] !== undefined ? map[k] : `{{${k}}}`));
}

// ---- Trang do Vạn An sinh thêm (skill không có template riêng) ----
const sellerBlock = `
<h3>Thông tin người bán</h3>
<ul>
  <li>${isDN ? "Doanh nghiệp" : "Cá nhân kinh doanh"}: <b>${cfg.legalName || ""}</b></li>
  ${cfg.brandName ? `<li>Thương hiệu: ${cfg.brandName}</li>` : ""}
  <li>Mã số thuế: ${cfg.taxCode || ""}</li>
  <li>Địa chỉ: ${cfg.address || ""}</li>
  <li>Điện thoại: ${cfg.contactPhone || ""}</li>
  <li>Email: ${cfg.contactEmail || ""}</li>
  ${cfg.workingHours ? `<li>Giờ hỗ trợ: ${cfg.workingHours}</li>` : ""}
</ul>`;

const deliveryPage = `
<h2>Chính sách giao nhận</h2>
<p>${cfg.goodsDescription || "Hàng hóa, dịch vụ"} trên ${cfg.domainName || "website"} được giao nhận/cung cấp theo phương thức công bố tại từng sản phẩm, dịch vụ.</p>
<ul>
  <li>Hình thức giao nhận: giao trực tiếp tại cửa hàng, giao qua đơn vị vận chuyển, hoặc bàn giao điện tử qua email/tài khoản khách hàng (với dịch vụ số).</li>
  <li>Thời gian giao nhận: theo xác nhận đơn hàng; với dịch vụ số, kích hoạt trong giờ hỗ trợ${cfg.workingHours ? ` (${cfg.workingHours})` : ""}.</li>
  <li>Phí giao nhận: theo công bố tại trang giá; dịch vụ bàn giao điện tử không tính phí vận chuyển.</li>
  <li>Khu vực phục vụ: toàn quốc.</li>
  <li>Trường hợp lỗi giao nhận: liên hệ ${cfg.contactPhone || ""} / ${cfg.contactEmail || ""} để được xử lý.</li>
</ul>`;

const warrantyPage = `
<h2>Chính sách bảo hành</h2>
<ul>
  <li>Sản phẩm/dịch vụ được bảo đảm chất lượng theo mô tả công bố tại thời điểm bán.</li>
  <li>Với dịch vụ số: cam kết dịch vụ hoạt động đúng mô tả trong thời hạn sử dụng; sự cố kỹ thuật được xử lý trong giờ hỗ trợ${cfg.workingHours ? ` (${cfg.workingHours})` : ""}.</li>
  <li>Trường hợp không áp dụng: lỗi do sử dụng sai hướng dẫn, tự ý thay đổi, hoặc bất khả kháng.</li>
  <li>Yêu cầu bảo hành: liên hệ ${cfg.contactPhone || ""} / ${cfg.contactEmail || ""}, cung cấp mã đơn hàng.</li>
</ul>`;

const aboutPage = `
<h2>Giới thiệu</h2>
<p><b>${cfg.brandName || cfg.legalName || ""}</b> (${cfg.domainName || ""}) — ${cfg.goodsDescription || ""}.</p>
<p>Website chính thức hoạt động từ ngày <b>${cfg.launchDate || ""}</b>.</p>
${cfg.brandStory ? `<p>${cfg.brandStory}</p>` : ""}
${sellerBlock}`;

const GENERATED = {
  delivery: { title: "Chính sách giao nhận", html: deliveryPage },
  warranty: { title: "Chính sách bảo hành", html: warrantyPage },
  about:    { title: "Giới thiệu", html: aboutPage },
};

// ---- render ----
const pages = {};
for (const d of DOCS) {
  const tplPath = path.join(SKILL_TPL, d.src);
  if (!fs.existsSync(tplPath)) { console.error(`Thiếu template ${d.src}`); process.exit(1); }
  const frag = applyVars(fs.readFileSync(tplPath, "utf8"), legalRoute(d.key));
  pages[d.key] = `<div class="policy-doc"><h2>${d.title}</h2>${banHanhLine ? `<p><i>${banHanhLine}</i></p>` : ""}${frag}${sellerBlock}</div>`;
}
for (const [key, g] of Object.entries(GENERATED)) {
  pages[key] = `<div class="policy-doc">${g.html}</div>`;
}

// ---- output ----
fs.mkdirSync(OUT, { recursive: true });
const only = args.keys ? String(args.keys).split(",").map((s) => s.trim()) : Object.keys(pages);
let done = 0;
for (const key of only) {
  const html = pages[key];
  if (!html) { console.error(`SKIP ${key}: không có nội dung`); continue; }
  fs.writeFileSync(path.join(OUT, `${key}.html`), html, "utf8");
  if (dryRun) { console.log(`DRY  ${key} -> ${path.join(OUT, key + ".html")}`); done++; continue; }
  const res = await fetch(`${api}/api/v1/admin/tenants/${tenantId}/legal-pages/${key}`, {
    method: "PUT",
    headers: { "Content-Type": "application/json", Authorization: `Bearer ${token}` },
    body: JSON.stringify({ renderedHtml: html, isPublished: true }),
  });
  if (!res.ok) { console.error(`FAIL ${key}: HTTP ${res.status} ${await res.text()}`); continue; }
  console.log(`OK   ${key} -> ${webBase}${legalRoute(key)}`);
  done++;
}
console.log(`\n${done}/${only.length} trang ${dryRun ? "rendered (dry-run)" : "upserted"}.`);
