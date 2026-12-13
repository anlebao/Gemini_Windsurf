# TASK CARD — NAV-UX: Menu + Sitemap nâng cấp theo luồng nghiệp vụ

> Created: 2026-12-13 · Status: ĐỢT 1 DONE + RV PROD VERIFIED (2026-12-13) — build 0 errors, 19/19 targeted tests PASS, CD deploy SUCCESS, RV sweep `nav-ux-d1-rv-sweep.mjs` **33/33 PASS** (report json + screenshots cùng thư mục). Đợt 2/3 chưa làm.
>
> Hotfix (2026-12-13, PO bug report): SystemAdmin chưa impersonate không được thấy/truy xuất link tenant-level. Bỏ `SystemAdmin` khỏi 11 tenant gates trong `Sitemap.razor` + `KitchenAccess` policy (`Program.cs`); `sitemap-filter.js` giờ chỉ search link đang hiển thị (marker `data-sf-hidden`). Lưu ý: menu `ShopErpMenuService` vẫn cho SystemAdmin thấy nhóm HĐĐT/Tài chính/Cấu hình (directive 2026-10-09/19 — cố tình, chưa đụng); các tenant policy khác (StaffOrAbove/OwnerOnly/...) vẫn còn SystemAdmin — cần PO quyết nếu muốn siết toàn bộ.
> Nguồn: review Nav Menu + Sitemap 2026-12-13 (user request "tìm đúng tính năng theo luồng nghiệp vụ và nhanh chóng")
> Files chính: `5_WebApps/ShopERP/Services/ShopErpMenuService.cs` (menu SSOT) · `5_WebApps/ShopERP/Components/Pages/Sitemap.razor` · `UI.Platform/Models/NavigationItem.cs` · `UI.Platform/Components/VanANavigation.razor`

---

## 0. VERIFIED FACTS

| Fact | Evidence |
|---|---|
| Menu là model C# `List<NavigationItem>` (Title/Url/Icon/Children nested) | `ShopErpMenuService.BuildAsync` — SSOT cho MainLayout/AdminLayout/AccountingLayout/EInvoiceLayout |
| `VanANavigation` render đệ quy `Children` → nested groups đã được hỗ trợ sẵn (details/summary) | `VanANavigation.razor` `RenderNavItem` |
| "Kế Toán" đã có nested sub-groups (Sổ Sách, Báo Cáo Quản Trị, BCTC/Sổ HKD) — phần phiếu chứng từ vẫn phẳng ~20 items | `ShopErpMenuService.cs:170-294` |
| "Hệ thống" (SystemAdmin) = ~20 items phẳng: HTX 9 items + tenant mgmt + infra trộn | `ShopErpMenuService.cs:445-478` |
| Sitemap = InteractiveServer, cards theo `AuthorizeView` role-gate, ~25 cards | `Sitemap.razor` |
| Sitemap đã bổ sung card HTX admin (9 links) + 5 infra links | commits `029634ee`, `a9de516a` |
| Không có search/palette/recents ở menu hay sitemap | grep xác nhận |
| IJSRuntime có sẵn pattern (`vanAn.downloadFile`...); wwwroot/js/ chứa các js module | `App.razor` scripts |
| Sitemap không có test file nào (fd Sitemap 6_Tests = 0) | đã kiểm tra |
| Doclib PR #202 rename menu "Văn bản mẫu HTX"→"Kho văn bản mẫu" + URL `/admin/documents` (alias `/admin/htx/documents` giữ nguyên) | branch `feature/doclib-d1-legal-form-scope` |

## 1. ĐỢT 1 (đã duyệt — làm ngay)

**P1 — Sitemap search**
- Input search đầu `.sitemap-page`: lọc `.sitemap-link` theo text (case-insensitive, diacritics-tolerant nếu rẻ) → ẩn link không match + ẩn card rỗng + hiện "không tìm thấy".
- Cách làm: InteractiveServer → `oninput` set `_query` + JS nhỏ `window.vanAn.filterSitemap(q)` qua `IJSRuntime` gắn `display:none` (không re-render DOM lớn); hoặc render-time filter nếu refactor link→data (đắt hơn — KHÔNG chọn).
- testid: `sitemap-search`, `sitemap-no-results`.

**P2 — Kế Toán sub-groups** (trong `accountingChildren`, `ShopErpMenuService.cs:170-294`)
- Gom ~13 item phẳng thành sub-group `Phiếu chứng từ` (Doanh thu/Chi phí/Chuyển tiền/Tạm ứng/Xuất kho/Thanh lý/Vay/Trả nợ/Khấu hao/Ký quỹ/CTGS/Nhập mua) — giữ nguyên thứ tự hiện tại + gating `fullAccounting` y hệt.
- Sub-group `Kỳ & Cấu hình` (Số dư đầu kỳ, Import Excel, Rà soát tiền mặt, Số dư TK, Đóng kỳ, Quy tắc định khoản).
- Giữ top-level: `Kế Toán` (/accounting), `Lịch Sử Giao Dịch`; các group con Sổ Sách/Báo Cáo Quản Trị/BCTC/Sổ HKD giữ nguyên.
- Lưu ý: DebtAccountant subset — gating flag phải map đúng vào từng sub-group (xem comment line 165-166).
- Verify: nested details/summary render đúng (VanANavigation hỗ trợ sẵn — chỉ cần build + eyeball/bUnit).

**P5 — Naming cleanup**
- Nhóm "Quản trị" (users+permission-groups, tenant-level) → rename `Người dùng & Phân quyền` (tránh nhầm "Hệ thống"/"Cấu hình & thiết lập").
- Nhóm "Sản phẩm" 1 con → giữ nhóm (sẽ mở rộng sau) HOẶC collapse thành link đơn — chọn collapse (ít click hơn), đổi Title "Sản phẩm" Url `/products`, bỏ Children.
- KHÔNG đổi "Văn bản mẫu HTX" — doclib branch đã rename (`/admin/documents`), chờ merge.

## 2. ĐỢT 2 (sau Đợt 1)

**P3 — Tách "Hệ thống"** (`ShopErpMenuService.cs:445-478`) thành 3 groups:
- `Hợp tác xã` (SystemAdmin): 9 mục htx/membership/patronage + Văn bản mẫu — khớp card sitemap `card-htx-admin`.
- `Nền tảng`: Tenants, Tenant Registrations, ShopERP Instances, Edge Cells, KhachLink Instances, Feature Visibility, Tenant Domains.
- `Vận hành nền tảng`: Người dùng, Nhóm quyền, Nhật Ký Audit, Background Services, Hàng đợi Claim, Kích hoạt Crawl.

**P4 — Sitemap reorder theo luồng**: section headers `Bán hàng & Vận hành` → `Kho & Đặt lịch` → `Tài chính & Kế toán` → `Khách hàng & Marketing` → `Hệ thống`. Chỉ đổi thứ tự render, giữ nguyên AuthorizeView role-gate.

## 3. ĐỢT 3 (component mới)

**P1' — Menu search/palette**: ô search đầu sidebar (hoặc Ctrl+K palette) filter `MenuItem` theo Title; bonus `Keywords` alias field ("hóa đơn"→HĐĐT, "kho"→Kiểm kê, "khách"→CRM). Cân nhắc đặt component trong UI.Platform.

**P6 — Recents**: "Gần đây" 3-5 trang vừa dùng (localStorage) đầu sitemap hoặc sidebar.

## 4. TESTS / VERIFY

- Build 0 errors mỗi đợt.
- Đợt 1: bUnit test Sitemap search (render → set input → link ẩn/hiện) nếu khả thi với JS interop mock; ít nhất test menu model: `BuildAsync` trả Kế Toán children có đúng 2 sub-group + số item.
- Đợt 2: test `BuildAsync` SystemAdmin có 3 group thay 1; role guard không đổi (DebtAccountant subset đúng).
- Convention: chỉ chạy targeted tests, không full suite (rule user).

## 5. RỦI RO / LƯU Ý

- `ShopErpMenuService` đang bị doclib branch đụng 1 dòng (menu rename) — Đợt 1 sửa vùng Kế Toán/Quản trị/Sản phẩm không trùng vùng đó → conflict nhỏ có thể có, resolve dễ.
- `NavigationItem` không có Separator type → sub-group dùng Children nested (đã hỗ trợ), không cần đổi model cho Đợt 1-2.
- Sitemap search bằng JS filter DOM: giữ markup SSR nguyên, không restructure → thấp rủi ro.
- Đợt 3 palette cần component mới → Gate 3 Playwright không trigger (không E2E diện rộng); nếu đổi layout lớn → Gate 4 E2E spec.

## 6. ACCEPTANCE

- [x] Đợt 1: sitemap có ô search lọc link+card realtime; Kế Toán ≤3 nhóm con rõ nghĩa; naming thống nhất
  - P1 `sitemap-filter.js` (`vanAn.filterSitemap`) + input `sitemap-search` + `sitemap-no-results` + CSS — JS DOM filter bỏ dấu TV, ẩn card rỗng
  - P2 `ShopErpMenuService` Kế Toán: top-level giữ `Kế Toán` + `Lịch Sử Giao Dịch`; 12 phiếu → `Phiếu chứng từ` (CTGS gate fullAccounting); 6 mục → `Kỳ & Cấu hình`; Sổ Sách/BCQT/BCTC|Sổ HKD giữ nguyên
  - P5 `Quản trị` → `Người dùng & Phân quyền`; `Sản phẩm` collapse thành link đơn `/products`
- [ ] Đợt 2: Hệ thống tách 3 nhóm; sitemap có section headers theo luồng
- [ ] Đợt 3: menu search/palette hoạt động; recents hiển thị
- [ ] Mọi role-gate giữ nguyên — không ai thấy thêm/mất quyền truy cập
