# TASK CARD — AM-S24: Test assert sai tầng trên Blazor route `/admin/tenants` (Issue #103 follow-up)

> Status: ✅ IMPLEMENTED 2026-12-26 — option A: AM-S24/AM-S25 rewrite assert `GET /api/tenants` (SystemAdmin-protected API) với `allowAutoRedirect:false`; factory `CreateSystemAdminClientAsync(bool)`. Local: 25/25 AccessMatrix PASS. RV browser check (§2.3) pending lần deploy sau. Phát hiện trong CI fail điều tra 2026-12-26 (session Vạn An Priority PR1D). **KHÔNG phải security regression** — kiểm soát #103 hoạt động đúng; test assert HTTP status trên route mà kiến trúc luôn trả 200.
> Severity: **CI-blocking test defect** (deterministic). Security control cần re-verify ở tầng đúng.

## 1. ROOT CAUSE (đã xác minh, không phỏng đoán)

| # | Evidence | File |
|---|---|---|
| 1 | Impersonation **strip đúng** `ClaimTypes.Role == "SystemAdmin"` khỏi cookie claims; thêm `Owner` + `impersonating` marker | `5_WebApps/ShopERP/Pages/Impersonate.cshtml.cs:90-102` |
| 2 | `.VanAn.Jwt` re-mint với `role: Owner` + tenantId | `Impersonate.cshtml.cs:122-137` |
| 3 | `/admin/tenants` là **Blazor component route**, không phải API endpoint — server trả 200 host shell; `[Authorize(Policy="SystemAdmin")]` chỉ đánh giá lúc render component | `5_WebApps/ShopERP/Components/Pages/Admin/TenantManagement.razor:35` |
| 4 | `AuthorizeRouteView` → `<NotAuthorized>` → `RedirectToAccessDenied` — đây là **client-side render**, HTTP status vẫn 200 | `5_WebApps/ShopERP/Components/Routes.razor:5-12` |
| 5 | Test assert `403/302/404` trên URL luôn trả 200 → **fail deterministic ngay từ khi viết** trong commit `73f77f14` | `6_Tests/VanAn.Integration.Tests/PlatformSystemAdminAccessMatrixTests.cs:304-321` |

**Kết luận:** AM-S24 assert tầng sai. Status code của Blazor component route không thể phản ánh component-level authorization. Fail y hệt trên `d110b510`/`c0a73899`/local → deterministic từ khi test được thêm, không phải regression do code mới.

## 2. NỘI DUNG FIX

### 2.1. Viết lại AM-S24 — assert tầng auth thật

Chọn **một trong hai** (đề xuất A vì assert đúng control):

- **A. JWT-level assert (recommended):** sau `GET /Impersonate/{tenantId}`, đọc `.VanAn.Jwt` cookie từ test client, gọi API endpoint yêu cầu SystemAdmin (vd Gateway `/api/v1/tenants` hoặc ShopERP API policy SystemAdmin) với Bearer token đó → assert `403`/`401`. Đây là signal security thật: JWT role=Owner bị deny.
- **B. Claims-level assert:** sau impersonation, gọi endpoint trả claims hiện tại (hoặc decode cookie) → assert KHÔNG có claim `role=SystemAdmin`, CÓ `role=Owner` + `impersonating=true`. Sau đó giữ check `/admin/tenants` nhưng assert **content** (marker access-denied/redirect đã render) nếu harness cho phép — KHÔNG assert status code.

Yêu cầu chung:
- Giữ nguyên DisplayName ghi Issue #103 để trace.
- Xóa expectation `403/302/404` trên Blazor route — ghi comment rõ "component route → 200 shell by design".
- Nếu test cần endpoint API mới chỉ để test → KHÔNG tạo; dùng endpoint SystemAdmin-protected đang tồn tại.

### 2.2. Audit các test cùng pattern (bắt buộc cùng commit)

Scan `PlatformSystemAdminAccessMatrixTests.cs` + mọi integration test khác assert `403/404/Redirect` trên **Blazor component routes** — cùng lỗi nếu có. AM-S4/AM-S18 expect 200 (pass ngẫu nhiên đúng nhưng cũng assert tầng sai — có thể giữ nếu chỉ là smoke "page reachable", ghi comment).

### 2.3. Verify kiểm soát thật còn nguyên (RV đính kèm)

Trên prod hoặc staging: impersonate → mở `/admin/tenants` trong browser → xác nhận UI hiển thị access-denied (không phải danh sách tenant) → exit impersonation → truy cập lại bình thường. Ghi evidence vào card.

## 3. TESTS

| # | Test |
|---|---|
| T1 | AM-S24 rewritten: impersonated JWT/claims → API SystemAdmin-protected → denied; cookie không còn role SystemAdmin |
| T2 | AM-S25 regression: sau ExitImpersonate → JWT/claims có SystemAdmin trở lại → API allowed |
| T3 | Không test nào trong access-matrix assert status-code denial trên Blazor component route (scan checklist) |

## 4. ROLLBACK

Test-only change → revert commit. Không đụng production code trừ khi bước 2.3 phát hiện control thật sự sai (khi đó mở card security riêng, severity cao).

## 5. DEPENDENCIES / NOTES

- Không block Vạn An Priority rollout; nhưng CI sẽ đỏ trên mọi push có chạy integration-tests cho tới khi fix → nên làm sớm để CI gate của các card sau không bị nhiễu.
- Rule T3: fail deterministic ≥2 CI runs → đã xử lý đúng quy trình (điều tra → card → fix), không bình thường hóa.
- Prod Smoke `platform login 401` là issue riêng (credential/ops) — không nằm trong card này.
