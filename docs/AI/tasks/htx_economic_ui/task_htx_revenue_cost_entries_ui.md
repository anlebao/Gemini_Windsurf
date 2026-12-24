# TASK CARD: HTX Revenue/Cost Entries UI — form ghi thu/chi nội bộ HTX

> **Nguồn:** RV audit `docs/guides/htx-user-guide.md` (2026-12-24) — Finding #3
> **Status:** ❌ INVALID — ĐÓNG 2026-12-24: tính năng đã tồn tại sẵn. Audit finding là FALSE POSITIVE do grep methodology sai (tìm URL string trong razor nhưng URL nằm trong API client — razor gọi method name).
>
> **Bằng chứng:** Revenue/cost entries UI ĐÃ CÓ SẴN trong HtxDistributions.razor: form "Ghi thu tay" (line ~232), "Ghi chi tay" (line ~248), nút collect gọi CollectCommissionsAsync (line ~469). Không có gì phải làm.
>
> *Giữ file này làm ký lục — bài học: audit phải grep cả method-name usages của API client, không chỉ URL strings.*

## 1. OBJECTIVE

Thêm UI ghi nhận revenue entries (phần doanh thu dịch vụ HTX giữ lại — UC-ECO-02) và cost entries (chi phí hoạt động chung) — hiện chỉ ghi được qua API trực tiếp. Đây là input nghiệp vụ bắt buộc để tính thặng dư kỳ trước khi phân phối.

## 2. HIỆN TRẠNG

- API đã đầy đủ: `POST /api/admin/htx/revenue-entries`, `POST /api/admin/htx/cost-entries`, `POST /api/admin/htx/revenue-entries/collect` (tập hợp hoa hồng tự động)
- API client đã có: `HtxAdminApiClient.RecordRevenueEntryAsync` / `RecordCostEntryAsync` / `CollectCommissionsAsync` (line ~324-363) — **không trang nào gọi**
- Màn `HtxDistributions.razor` có grid **read-only** `RevenueEntryApiDto` trong phần report (line ~192-200) nhưng không có form nhập
- Khi seeding demo (2026-12-24) phải POST entries bằng curl

## 3. CHANGES

| File | Change |
|---|---|
| `5_WebApps/ShopERP/Components/Pages/Admin/HtxDistributions.razor` *(hoặc tách page mới `/admin/htx/revenue-cost` — quyết định khi implement)* | Thêm 2 form: ① Ghi revenue entry (nguồn thu, số tiền, kỳ, ref chứng từ) ② Ghi cost entry (loại chi, số tiền, kỳ, ref) + nút "Tập hợp hoa hồng tự động" gọi collect + grid cost entries tương tự revenue grid hiện có |
| `6_Tests/VanAn.ShopERP.Tests/` | bUnit tests: submit form gọi đúng API client; collect button hiển thị số bản ghi đã tập hợp |

### Lựa chọn thiết kế cần quyết định khi implement

1. **Gộp vào HtxDistributions** (đang có report grid revenues) — ít màn hơn nhưng trang đã dài
2. **Tách page mới `/admin/htx/revenue-cost`** — sạch hơn, thêm menu item vào nhóm "Hệ thống" trong `ShopErpMenuService` (gần "Phân phối HTX")
3. Khuyến nghị: phương án 2 nếu form có nhiều trường; phương án 1 nếu chỉ 3-4 trường/entry

### Ràng buộc nghiệp vụ

- **KHÔNG ghi doanh số shop thành viên** — chỉ phần HTX giữ lại (UC-ECO-02); help text trên form phải nói rõ
- Revenue source enum đối chiếu `RevenueEntryApiDto` hiện có trước khi dựng form options
- Cost entries ảnh hưởng trực tiếp thặng dư → cần hiển thị kỳ (period) bắt buộc

## 4. UI PLATFORM

- VanAnCard/VanAnInput/VanAnDataGrid/VanAButton theo pattern sẵn có — KHÔNG custom HTML/CSS
- Tenant picker (`htx-picker`) theo HTX đang chọn — giống các màn economic khác

## 5. ACCEPTANCE

- [ ] Sysadmin ghi revenue entry qua UI → xuất hiện ngay trong grid report (round-trip)
- [ ] Sysadmin ghi cost entry qua UI → API GET trả đúng bản ghi
- [ ] Nút collect → hiển thị số entries đã tập hợp tự động, không duplicate khi bấm lại
- [ ] Grid cost entries hiển thị cùng revenues trong report section
- [ ] Tests pass trong CI cùng commit (T1 rule)

## 6. NOTES

- Liên quan task card `htx_distribution_config_ui` — cùng nhóm "economic engine UI gaps"; nên làm cùng batch vì chung màn hình/chung pattern
- Demo seed data (2026-12-24) đã có sẵn revenue/cost thật để RV đối chiếu
