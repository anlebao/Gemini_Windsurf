# TASK CARD DIR-QR — QUÉT MÃ QR TRÊN DIRECTORY (timlathay.com)

> Status: ✅ IMPLEMENTED (2026-12-12) — resolver 8/8 + dialog 8/8 bUnit PASS, guard-check ALL PASSED · còn lại: deploy + RV prod + chạy E2E spec `directory-qr-scan.spec.ts`
> Phạm vi: `5_WebApps/Directory` (Blazor SSR InteractiveServer) — entry "Quét mã QR" trên StoreFinder + resolver điều hướng về storefront/combo/assistant/order-tracking.
> Liên quan: reuse tài sản QR của KhachLink (`5_WebApps/KhachLink/Components/QRScanner.razor`, `wwwroot/js/qr-scanner.js`, `wwwroot/js/lib/qr/*`).
>
> **⚠️ PERF CONTRACT (user chốt 2026-12-12 — không tranh luận lại):**
> - **Reuse `qr-scanner.js` + fallback chain** (BarcodeDetector native → jsQR → html5-qrcode) — KHÔNG viết decoder mới.
> - **Inject script on-demand trong component** — KHÔNG thêm `<script>` tag global vào `App.razor`/layout. Trang không dùng scanner = 0 byte tải thêm.
> - **Fallback UX bắt buộc:** ô nhập mã/dán link tay cho trường hợp từ chối camera permission hoặc browser không hỗ trợ.
>
> **Anti-duplication (capability-map):** QR decode infra ĐÃ TỒN TẠI ở KhachLink + ShopERP (`wwwroot/js/lib/qr/`). Cấm viết scanner thứ 3 khác pattern — chỉ port.

---

## 1. MỤC TIÊU

Khách đứng tại cửa hàng/quầy thấy QR dán trên tường/thẻ combo/poster → mở timlathay.com → bấm "Quét mã" → camera quét → hệ thống bóc URL và điều hướng đúng đích (gian hàng, thẻ combo, trợ lý AI, theo dõi đơn). Không quét được → nhập tay.

QR ecosystem hiện có (đều encode URL):
| QR | URL pattern | Đích |
|---|---|---|
| Storefront | `https://{domain}/store/{slug}` | Gian hàng KhachLink |
| Buy-QR combo | `https://{domain}/combo-buy/{templateId}` | Trang mua combo |
| Thẻ combo | `https://{domain}/combo/{accessCode}` | Trạng thái thẻ |
| Assistant link | `https://{domain}/a/{slug}` | Chat AI tenant |
| Order tracking | `https://{domain}/order-tracking/{orderId}` | Theo dõi đơn |
| Salesman/referral | bất kỳ + `?ref=` | Giữ param ref khi mở |

## 2. QUYẾT ĐỊNH ĐÃ CHỐT

- **D1 — Lazy-load chain:** `qr-scanner.js` (~8KB) inject khi user mở dialog. Lib decode inject **lười theo tầng**: `BarcodeDetector` có sẵn → tải 0 lib; thiếu → inject `jsQR.js` (267KB); vẫn fail → `html5-qrcode.min.js` (375KB). Phải vá `qr-scanner.js` (bản copy cho Directory) để `detectScanMode`/start **tự append script tag** khi cần — hiện tại lib giả định script đã load global.
- **D2 — Copy, không share RCL:** convention hiện tại = mỗi app giữ bản `wwwroot/js/lib/qr/` riêng (KhachLink, ShopERP đều vậy). Copy sang `5_WebApps/Directory/wwwroot/js/`. (Refactor về `_content/VanAn.UI.Platform/` = nợ kỹ thuật, KHÔNG làm trong card này.)
- **D3 — Resolver tách service C#** `DirectoryQrResolver` (test được, không phụ thuộc JS): input = decoded text → output = action `{Kind: Store|Combo|ComboBuy|Assistant|OrderTracking|ExternalUrl|SearchText|Invalid, Url/Keyword}`. JS chỉ decode → đẩy string về Blazor.
- **D4 — Mở tab mới** cho mọi URL hệ VanAn (giống `StoreFinder.NavigateToStore` L470-479 — directory giữ nguyên, storefront mở song song). URL ngoài hệ sinh thái → **confirm card trước khi mở** (anti-phishing, QR lạ không auto-open).
- **D5 — Entry point:** nút icon "Quét mã" cạnh `VanAnPublicSearchBar` trên `StoreFinder.razor` (dòng ~60, khu actions row) + slot tương tự trên `Home.razor` nếu có search bar — KHÔNG thêm page mới, scanner là dialog/component chồng lên.
- **D6 — Render mode:** component dùng `@rendermode InteractiveServer` hoặc nhét vào page đã interactive (StoreFinder đã có circuit — verified: OnClick handlers + IJSRuntime). Không thêm WASM.

## 3. IMPLEMENTATION

### 3.1 Files mới/sửa

| File | Action |
|---|---|
| `5_WebApps/Directory/wwwroot/js/qr-scanner.js` | COPY từ KhachLink + vá: `ensureQrLibs()` inject `<script>` jsQR/html5 on-demand (D1) |
| `5_WebApps/Directory/wwwroot/js/lib/qr/jsQR.js` | COPY nguyên bản (267KB — chỉ tải khi fallback) |
| `5_WebApps/Directory/wwwroot/js/lib/qr/html5-qrcode.min.js` | COPY nguyên bản (375KB — fallback cuối) |
| `5_WebApps/Directory/Components/Shared/QrScanDialog.razor` | MỚI — dialog: video preview + nút bắt đầu/dừng + ô nhập tay + hiển thị resolved action + confirm external URL |
| `5_WebApps/Directory/Services/DirectoryQrResolver.cs` | MỚI — pure C# classifier (D3) |
| `5_WebApps/Directory/Components/Pages/StoreFinder.razor` | SỬA — thêm nút "Quét mã" + mount `<QrScanDialog>` |
| `5_WebApps/Directory/Program.cs` | SỬA — `builder.Services.AddScoped<DirectoryQrResolver>()` |

### 3.2 Lazy-load contract (D1 — chi tiết kỹ thuật)

`qr-scanner.js` bản Directory sửa `startQRScanner()`:

```js
async function ensureQrLibs() {
    if ('BarcodeDetector' in window) return;          // native — 0 byte
    if (typeof jsQR === 'undefined')
        await injectScript('./js/lib/qr/jsQR.js');    // 267KB chỉ khi cần
    if (typeof jsQR === 'undefined' && typeof Html5Qrcode === 'undefined')
        await injectScript('./js/lib/qr/html5-qrcode.min.js');
}
```

- `QrScanDialog` KHÔNG thêm `<script>` vào markup; gọi `JS.InvokeVoidAsync("vananQr.ensure", ...)` → loader inject `qr-scanner.js` rồi `startQRScanner`.
- Dispose: `stopQRScanner` + xóa video/canvas (đã có trong bản gốc L256).

### 3.3 Resolver spec (D3)

```csharp
public sealed record QrScanResult(QrTargetKind Kind, string? Url, string? Keyword);

public DirectoryQrResolver.Resolve(string raw) =>
    raw.Trim() switch
    {
        // URL hệ VanAn → mở tab mới ngay
        var s when TryVanAnUrl(s, out var url) => new(Kind, url, null),
        // http(s) ngoài → ExternalUrl (UI confirm trước khi mở)
        var s when Uri.TryCreate(s, UriKind.Absolute, out var u)
                  && (u.Scheme is "http" or "https") => new(ExternalUrl, s, null),
        // relative "/store/x" → ghép default KhachLink domain
        var s when s.StartsWith('/') => new(RelativeResolve(s), ...),
        // chữ thường → SearchText (feed vào StoreFinder keyword)
        _ => new(SearchText, null, raw.Trim())
    };
```

- VanAn host whitelist: `timlathay.com` + subdomains, `khachvip.online` + subdomains + `Configuration["KhachLink:DefaultDomain"]` + tenant domains (đọc từ config — KHÔNG hardcode thêm domain lạ).
- Path whitelist: `/store/`, `/combo/`, `/combo-buy/`, `/a/`, `/order-tracking/`, `/membership/` — path lạ trong domain VanAn vẫn mở (đã thuộc hệ), nhưng log.

### 3.4 UX flow

1. Bấm [Quét mã] → dialog mở → `getUserMedia` (user gesture — Chrome iOS bắt buộc gesture).
2. Permission denied / `detectScanMode='none'` → dialog chuyển **ô nhập mã/dán link** + hint "Dán link hoặc nhập mã trên thẻ" (D-fallback, bắt buộc theo perf contract).
3. Quét được → resolver → `Store/Combo/...` → `window.open(url, "_blank")` + toast đích; `ExternalUrl` → card confirm "Mở link ngoài: {host}?" [Mở] [Hủy]; `SearchText` → đổ vào `_keyword` + `SearchAsync()`; `Invalid` → toast lỗi.
4. Camera release ngay sau 1 lần decode (pattern single-shot — không continuous).

### 3.5 UI Platform compliance

- Dialog = `VanAnCard` + `VanAnButton` + `VanAnAlert`; KHÔNG custom modal HTML/CSS ngoài pattern.
- Mobile-first: dialog full-width ≤375px, video preview 16:9, nút đóng rõ.

## 4. TESTS — TDD: VIẾT TRƯỚC

Project: `VanAn.Core.Tests` (resolver pure C# — add `VanAn.Directory` ProjectReference, precedent L64-65) + bUnit `QrScanDialog` render/fallback-input path trong cùng project (Core.Tests đã có bunit). KHÔNG tạo test csproj mới.

| # | Test | Assert |
|---|---|---|
| T1 | URL `https://commienphi.timlathay.com/combo/ABC123` | Kind=Combo, Url giữ nguyên |
| T2 | `https://diemthuong2.khachvip.online/store/slug-x?ref=QR01` | Kind=Store, ref giữ nguyên |
| T3 | `https://evil.example.com/phish` | Kind=ExternalUrl (UI phải confirm) |
| T4 | `/store/slug-x` relative | Resolve = `https://{DefaultDomain}/store/slug-x` |
| T5 | `https://javascript:alert(1)` / `data:` / `ftp:` | Kind=Invalid — không bao giờ window.open |
| T6 | Text thường "cafe ngon" | Kind=SearchText, Keyword="cafe ngon" |
| T7 | Chuỗi rỗng/whitespace | Kind=Invalid |
| T8 | VanAn domain + path lạ `/xyz` | Vẫn mở (internal) — log warning |

E2E (Gate 4 — layout change): spec `6_Testing/e2e-tests/directory-qr-scan.spec.ts` — nút hiện trên /stores, dialog mở, fallback input path hoạt động (camera bị deny bằng permission mock), manual paste → navigate. Chạy sau deploy.

## 5. RV CHECKLIST (5-layer — sau deploy)

- L1: GET `timlathay.com/js/qr-scanner.js` → 404 trước khi mở dialog là OK; page HTML không chứa `<script src=...qr` global (grep SSR response).
- L2: DevTools network — mở /stores: **0 request js/qr\*** → bấm Quét mã → chỉ `qr-scanner.js` (+jsQR trên Safari) tải.
- L3: Chrome mobile thật: quét QR storefront in tại quầy → mở tab storefront đúng.
- L4: iOS Safari (jsQR path): quét → resolve đúng; deny permission → ô nhập tay hiện.
- L5: paste `https://evil.example.com` → confirm card hiện, KHÔNG auto-open.

## 6. NON-GOALS

- Không QR generate (đã có `IQrCodeService`/`qrcode.js` — card này chỉ scan).
- Không continuous scan / scan nhiều mã.
- Không refactor QR lib về shared RCL (debt — ghi task riêng nếu muốn).
- Không chạm KhachLink/ShopERP — chỉ Directory.
- Không notification/handoff khi quét — decode → navigate, hết.

## 7. OPEN QUESTIONS — ĐÃ TRẢ LỜI (verified 2026-12-12)

1. **Test project:** chưa có C# test project nào reference `VanAn.Directory` (chỉ có `directory-sw.test.mjs` JS + e2e specs). → **Resolver test đặt trong `VanAn.Core.Tests` + thêm `<ProjectReference Include="..\..\5_WebApps\Directory\VanAn.Directory.csproj">`** — precedent đã có: Core.Tests reference cả web app `KhachLink`/`ShopERP` (`VanAn.Core.Tests.csproj` L64-65). KHÔNG tạo test csproj mới.
2. **Config:** `KhachLink:DefaultDomain = "shopai.timlathay.com"` đã có trong `appsettings.json` — resolver dùng luôn. Tenant custom domains: thêm key `QrScan:ExtraHosts[]` (optional, default rỗng) nếu cần nới whitelist sau.
3. **Home.razor có `VanAnPublicSearchBar`** (tab toggle store/product, L26-43) — đặt nút "Quét mã" cạnh search bar ở **CẢ Home + StoreFinder** (2 entry points, cùng 1 `QrScanDialog`).
