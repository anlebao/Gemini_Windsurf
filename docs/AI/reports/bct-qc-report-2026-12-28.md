# BCT Compliance — QC Report (2026-12-28)

> Chạy nghiệp vụ đầy đủ theo `docs/guides/bct-tmdt-user-guide.md` trên demo (`*-demo.timlathay.com`), từng vai trò như người dùng thật. Methodology: `qc-lead-testing`.
> Tenant test: `van-an-trading` (`trading-demo.timlathay.com`) · negative tenant: `van-an-cafe` (`diemthuong2-demo.timlathay.com`)

## Go/No-Go

**Go về mặt kỹ thuật (2026-12-28 chiều):** toàn bộ K1–K6 đã fix + verify lại trên demo, `audit-site.cjs` = 0 FAIL — xem mục "Fix verification" cuối report. Còn lại là việc business G0 (đối chiếu luật, giá concierge, tuyển pilot).

~~No-Go cho pilot thật cho tới khi K1 (staff write) được chặn~~ — K1 đã chặn Owner-only, verify 403 trên demo.

## Test matrix

| Guide | Case | Kết quả | Evidence |
|---|---|---|---|
| §1 | B1 API smoke: disclosure + privacy + badge fields | PASS | `legal-disclosure` trả đủ field + `moitBadgeHtml`/`moitPublicUrl` |
| §3.1 | Footer render tên/MST/địa chỉ/SĐT/email/giờ/ngày | PASS | screenshot + a11y `region "Thông tin pháp lý cửa hàng"` |
| §3.2 | 10 trang legal render (browser) | PASS 10/10 (API 200); audit post-fix: 10/10 OK | audit-site output |
| §3.2 | Footer link đủ trang | **FAIL — chỉ 7/12** | K2 |
| §3.3 | Checkout consent gate (unchecked→disabled) | PASS | `Đặt hàng` disabled → enabled sau tick |
| §3.3 | Link consent → `/legal/terms` đúng tenant | PASS | href `.../store/van-an-trading/legal/terms` |
| §3.3 | Đặt hàng thật qua gate | PASS | Đơn `#01a2bb08` "Đang chờ xử lý" |
| §3.3 | Multi-tenant cart: chỉ shop có profile có checkbox | PASS | giỏ cafe+trading → đúng 1 checkbox |
| §3.4 | Badge sau Confirmed | PASS (img + link online.gov.vn; src seed giả → broken icon) | DOM eval |
| — | Combo-buy consent | **FAIL — không checkbox** | K4 |
| §2.1 | Menu Owner → Hồ sơ TMĐT | PASS (nhóm "Cấu hình & thiết lập" ≠ guide ghi "Cài đặt" → guide bug) | nav eval |
| §2.1 | Staff không thấy menu | PASS | 0 link tmdt trong sitemap staff |
| §2.1 | Staff mở URL trực tiếp | **FAIL — vào được + save được** | K1 |
| §2.2 | Owner thấy CCCD đầy đủ, staff thấy `********1122` | PASS | inspect fields |
| §2.2 | Đổi loại người bán → đổi field (CCCD ↔ ĐKDN) | PASS | screenshots |
| §2.2 | Validation CCCD sai chặn save | PASS (message lộ `sellerType` → K5) | live error text |
| §2.2 | Save round-trip → disclosure API cập nhật | PASS | `workingHours` 22:00 qua API |
| §2.3 | Status block chỉ đọc + link xác nhận | PASS | "Đã xác nhận (BCT)" + link + timestamp |
| §3+§5 | Tenant không profile: không footer, không checkbox | PASS | cafe: 0 legal links, checkout no checkbox, nút enabled |
| §4 | `audit-site.cjs` chạy thật | PASS sau fix (ban đầu 16 FAIL giả do WASM timing) | T2 |
| §4 | `generate-pages.mjs --dry-run` | PASS sau fix filename → 12/12 trang render sạch | out/qc-test |

## Findings

### Code bugs

| # | Mức | Mô tả | Repro |
|---|---|---|---|
| K1 | **P1** | `TenantLegalProfileController.AllowedRoles` = `Owner,StoreKeeper,Guard,Staff,Masterchef,ChiefAccountant,DebtAccountant` — staff vẫn đọc + **ghi** hồ sơ; menu ẩn nhưng trang/API không chặn. Mâu thuẫn với intent Owner-only của menu | login `trading-staff` → `/settings/tmdt-profile` → sửa Giờ làm việc → "Đã lưu thành công" → API xác nhận |
| K2 | P2 | `StoreLegalFooter.razor` hardcode 7 keys → 5 trang (`returnService`,`support`,`about`,`conditions`,`rights`) không link được | audit-site: "Footer link tới 7/12" |
| K3 | P2 | `StoreLegal.razor` title map thiếu `conditions` + `rights` (2 trang bắt buộc theo mẫu hồ sơ BCT); seed/demo cũng thiếu 2 key này | `/legal/conditions` tồn tại trong generator nhưng không có title map |
| K4 | P2 | `/combo-buy/{id}` chỉ hỏi tên + SĐT, không có checkbox đồng ý — bypass consent | mở combo-buy trên tenant có profile |
| K5 | P3 | Validation error lộ tên field kỹ thuật: `cccd phải gồm đúng 12 chữ số khi sellerType là ca-nhan` | nhập CCCD "123" → Lưu |

### Tooling bugs (đã fix trong đợt)

| # | Mô tả | Fix |
|---|---|---|
| T1 | `audit-site.cjs` đọc trang trước khi Blazor WASM hydrate → 16 FAIL giả; selector ưu tiên `footer` trước `.store-legal-footer` | thêm `waitHydrated()` (poll đến khi main ≠ "Đang tải", tối đa 45s) sau mọi `goto`; đảo thứ tự selector |
| T2 | `generate-pages.mjs` tham chiếu `09-quyen-va-nghia-vu-cua-cac-ben.html` — file thật `09-quyen-va-nghia-vu-cac-ben` | sửa tên trong DOCS |
| T3 | `tools/bct` không có `package-lock.json` → `npm ci` (theo SOP) fail | `npm install` → lockfile commit kèm |

### Guide bugs (đã patch trong đợt)

| # | Guide nói | Thực tế |
|---|---|---|
| G1 | "Menu Cài đặt → Hồ sơ TMĐT" | nhóm "Cấu hình & thiết lập" |
| G2 | §3.2 liệt kê 10 trang | canonical 12 trang (generator) |
| G3 | §3.3 không nói combo-buy | combo-buy bypass consent (K4) |
| G4 | Không có mục known-issues | thêm §6 liệt kê K1–K5 |

### Friction / ghi nhận (không phải bug)

- `Ví phí nền tảng đã hết credit` banner hiện với mọi trang ShopERP demo — noise cho demo nhưng đúng metering.
- Cùng sản phẩm hiển thị giá khác nhau giữa `trading-demo` (150,000đ gồm VAT) và `diemthuong2-demo` (138,889đ net) — commerce-mode display, kiểm tra lại config nếu pilot.
- Badge seed dùng URL giả → broken img; SOP cần nhắc ops paste `MoitBadgeHtml` thật từ cổng.
- Không tự insert row SQLite vào cột có EF encryption converter (Email) — login sẽ crash (`CryptographicException`). Đây là gotcha vận hành demo, không phải product bug.

## Data đã tạo trên demo (giữ lại làm fixture)

- `trading-owner` / `trading-staff` (ShopERP users, tenant A5B6C7D8, password `dev123`)
- Product `Áo thun QC BCT` (150,000đ) — tenant trading
- Đơn `#01a2bb08` — đơn thật qua consent gate
- `workingHours` đã restore `08:00-21:00` sau test staff-write

## Regression candidates (đáng automate)

1. Checkout consent gate: unchecked→disabled, checked→enabled, link→`/legal/terms` (Playwright spec)
2. Footer links = đúng bộ canonical keys (đếm 12 sau khi fix K2)
3. Staff GET/PUT legal-profile → 403 (sau khi fix K1)
4. Multi-tenant cart: checkbox per profile-tenant
5. `audit-site.cjs` trong CI nightly chống storefront demo

---

## Fix verification (2026-12-28 chiều — sau PR #229 + K6 re-seed)

Code fix K1–K5 merge `main` (`8edd47c1`), cherry-pick `develop` (`46e945b2`), deploy demo. K6: re-seed 12 trang legal nội dung chuẩn NĐ30 bằng `generate-pages.mjs` (profile `tmdt-profile.demo-van-an-trading.json`).

| Finding | Verify trên demo | Kết quả |
|---|---|---|
| K1 staff write | staff GET/PUT `api/v1/tenants/me/legal-profile` → **403**; owner GET → 200; anon → 401 | ✅ PASS |
| K2 footer links | `audit-site.cjs` → **"Footer link tới 12/12 trang legal"**, 0 FAIL | ✅ PASS |
| K3 canonical keys | disclosure `pageKeys` = đủ 12 keys (gồm `conditions`, `rights`) | ✅ PASS |
| K4 combo consent | `/combo-buy/{id}` (cafe combo) hiện checkbox "Tôi đồng ý với điều khoản và chính sách của Vạn An Cafe" + link terms; nút Mua **disabled** khi chưa tick, enabled sau tick | ✅ PASS |
| K5 friendly message | PUT CCCD `123` → `"cccd":"Số CCCD phải gồm đúng 12 chữ số."` — không còn `sellerType là ca-nhan` | ✅ PASS |
| K6 stub content | 12/12 trang upsert nội dung NĐ30 thật (privacy 3682 ký tự, rights 3068...); audit toàn bộ trang 200 + nội dung thật | ✅ PASS |
| Re-audit tổng | `audit-site.cjs --base trading-demo` → **Không có mục FAIL** | ✅ PASS |

**Ghi chú RV:**
- Cafe (negative tenant) được seed tạm profile để test K4 positive (combo thuộc tenant cafe — ShopERP demo scope 1 tenant `Seed:TenantId`); **đã xóa sạch** sau test — cafe disclosure về 404, storefront không footer.
- Combo test `cb0b0000-...` trên tenant trading đã xóa.
- Badge demo đặt lại `Confirmed` + `MoitBadgeHtml` dạng link (URL online.gov.vn giả) — footer hiện badge "Đã thông báo Bộ Công Thương".
- Gotcha mới: `docker compose up` trên demo host **bắt buộc** `--env-file .env.demo`, thiếu thì gateway crash-loop `Jwt:Secret missing`; admin PUT legal-profile cần body PascalCase (`DossierStatus`...).

**Kết luận:** toàn bộ findings đã đóng trên demo. Điều kiện vận hành "audit 0 FAIL" đạt → sẵn sàng bước G0 business (verify luật + pilot).
