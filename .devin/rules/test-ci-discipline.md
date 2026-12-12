# TEST & CI DISCIPLINE RULES (v1.0 — 2026-12-12)

> Kỷ luật test/CI/RV rút từ 5 sự cố thật trong tuần 2026-12-06→12. Mỗi rule gắn evidence.
> Mục tiêu: không bỏ sót yêu cầu, không để bug nằm im trên main, không bình thường hóa lỗi.

---

## T1 — Test suite PHẢI vào CI trong cùng commit tạo ra nó

**Evidence:** `6_Tests/VanAn.ShopERP.Tests` (426 bUnit tests) tồn tại nhưng `ci.yml` không có step chạy nó → ít nhất 3 nhóm DI failures nằm im trên main qua nhiều sprint (`IComboService`, `IJwtTokenService`, `ComboHttpService`). CI "xanh" trong khi ~10 tests đỏ local.

**Rule:**
- Mọi `*.csproj` mới trong `6_Tests/` → **bắt buộc** có step `dotnet test` tương ứng trong `.github/workflows/` trong CÙNG PR.
- Khi review hoặc khi thấy test chỉ pass local mà CI không bắt được: đối chiếu `ls 6_Tests/*.csproj` vs các step test trong workflows — drift nào thì vá ngay.
- Test suite nào không chạy được trên CI (e.g. cần GPU, thiết bị thật) → ghi rõ lý do + skip có chủ đích trong workflow comment, KHÔNG âm thầm thiếu.

**Enforcement (2026-12-13):** `guard-check.ps1` check 0.7 — mọi `*.csproj` trong `6_Tests/` được liệt kê trong `VanAn.sln` PHẢI xuất hiện trong workflow trigger-on-push/PR, hoặc nằm trong `.devin/test-ci-exclusions.txt` kèm lý do → FAIL commit nếu vi phạm.

---

## T2 — Thêm `[Inject]` vào component được nhiều nơi render = blast radius

**Evidence:** 3 lần trong 1 tuần cùng pattern: `StoreComboSection` inject `ComboHttpService` → 4 test cũ đỏ; `Orders/Detail` inject `IComboService` → 5 DeliveryEvidence tests đỏ; `UserHeader` inject `IJwtTokenService` → 5 AccountingLayout tests đỏ. Tất cả âm thầm trên main vì T1.

**Rule:**
- Component (đặc biệt shared: `UserHeader`, `Orders/Detail`, layout, section mount vào trang lớn) thêm `[Inject]` mới → **cùng commit** đăng ký mock mặc định trong `ComponentTestBase` (hoặc base class tương ứng) — không để từng test file tự lo.
- Trước khi commit: grep test files render component đó → chạy chúng local.
- Service phổ biến → mock mặc định ở base class; test file chỉ override khi assert behavior riêng của service đó.

---

## T3 — "Flake" fail ≥2 lần liên tiếp trên CI = BUG, cấm bình thường hóa

**Evidence:** `RealtimeChatPanelKnowledgeSuggestTests.SuggestButton_Click` được ghi "known flake" trong project_state → trôi qua 3 session. Thực chất deterministic race (`btn.Click()` → async callback continuation, assert không `WaitForAssertion`) + debug `File.WriteAllText(@"C:\...")` sót từ hotfix — fail 3/3 CI attempts liên tiếp.

**Rule:**
- Test fail **lần 2** trên CI (bất kể pass local) → đọc exception đầy đủ từ `gh run view --log-failed`, điều tra root cause — KHÔNG rerun mù trước.
- Cấm ghi chữ "flake"/"known flake" vào `project_state.md` hoặc task card khi chưa có root cause. Ghi đúng: "fail CI, chưa điều tra".
- bUnit: click/change vào handler async → assert bằng `WaitForAssertion`, không assert ngay dòng kế tiếp.
- Assert trên formatted output (`ToString("P1"/"N0"/"d")`, currency, date) → assert giá trị/structure thay vì chuỗi format (vi-VN dev vs en-US CI khác nhau: `75.0%` ≠ `75.0 %`).

---

## T4 — RV check phải có POSITIVE-DATA assertion — `200 []` KHÔNG phải PASS

**Evidence:** L1 RV sau deploy BC2 log `GET combo-templates → 200 []` là PASS; `[]` chính là triệu chứng bug `EnsureTenantScope` (anonymous → tenant Empty → trả rỗng). User manual test mới phát hiện "Hết combo" + storefront section trống.

**Rule:**
- Mọi API check trong RV sweep PHẢI có ≥1 assert nội dung dữ liệu kỳ vọng (seed có sẵn → thấy trong response), hoặc đánh nhãn rõ **`structure-only`** — và structure-only KHÔNG tính vào PASS.
- Response rỗng (`[]`, `0 items`, null) trên endpoint đáng lẽ có data → coi là **FAIL / cần điều tra**, không phải pass.
- Sweep script: check xanh phải kèm giá trị assert cụ thể trong output (ví dụ `combo-templates count=1 ✓`, không phải `200 ✓`).

**Enforcement (2026-12-13):** đã viết thành rule "Positive-Data Assertion" trong `.devin/rules/runtime-verification.md` — file được trỏ trực tiếp từ governance §RUNTIME VERIFICATION.

---

## T5 — Format/payload mới → task card PHẢI có mục "Consumers affected"

**Evidence:** BC2 emit combo-buy QR dạng URL mới (`{origin}/combo-buy/{guid}`) nhưng `/scan` chỉ parse `/qr/claim` + `?ref=` + `QRCodePayload` JSON → quét trong app báo "Mã QR không hợp lệ" — manual test fail ngay sau deploy.

**Rule:**
- Feature tạo emitter format mới (QR payload, file export, event contract, deep-link, NFC, barcode) → task card liệt kê **mọi consumer/parser/reader** cần cập nhật trong cùng work item.
- Checklist tối thiểu khi thêm QR/URL scheme: `Scan.razor` handler · deep-link/router · các app instance khác (KhachLink/GuardApp/PWA) · docs.
- Verify giả định bằng ground truth (public API/DB) trước khi kết luận root cause — vd. "mất tính năng" dễ đoán flag bug; `by-domain` 30s chứng minh flags giống hệt → root cause discoverability (entry chỉ trong new-user hero).

**Enforcement (2026-12-13):** `Template_phase_task_card.md` §8 thêm field bắt buộc **"Consumers affected"** — card thiếu mục này = card thiếu chuẩn.

---

## Appendix — automation status

- **D2 debug-leftover scan — ĐÃ ENFORCE (2026-12-13):** `guard-check.ps1` check 0.8 block commit khi `6_Tests/**.cs` chứa drive-letter path literal (`@"C:\...`) hoặc `Debugger.Break()`. `Console.WriteLine`/`File.WriteAllText(temp)` là use legit → không block.
- **T1 CI coverage — ĐÃ ENFORCE (2026-12-13):** `guard-check.ps1` check 0.7 + `.devin/test-ci-exclusions.txt`.
- **D1 workflow audit (vẫn manual):** `gh run list --workflow=<w> --limit 10` — workflow có ≥3 cancel/fail liên tiếp trên main → audit timeout (phải ≥ build-time thật ×2) hoặc disable tường minh có lý do. (Đã fix `test-accounting.yml` 10/15→40min — `unit-tests` xanh lần đầu sau 15 push.)
