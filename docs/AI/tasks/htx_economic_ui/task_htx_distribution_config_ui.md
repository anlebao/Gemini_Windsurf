# TASK CARD: HTX Distribution Config UI — màn cấu hình tỷ lệ phân phối

> **Nguồn:** RV audit `docs/guides/htx-user-guide.md` (2026-12-24) — Finding #2
> **Status:** ❌ INVALID — ĐÓNG 2026-12-24: tính năng đã tồn tại sẵn. Audit finding là FALSE POSITIVE do grep methodology sai (tìm URL string trong razor nhưng URL nằm trong API client — razor gọi method name).
>
> **Bằng chứng:** Config UI ĐÃ CÓ SẴN trong HtxResolutions.razor: nút "Config Điều lệ" + modal đủ 5 fields + display card + ConfirmConfig gọi SaveDistributionConfigAsync (line ~439). Không có gì phải làm.
>
> *Giữ file này làm ký lục — bài học: audit phải grep cả method-name usages của API client, không chỉ URL strings.*

## 1. OBJECTIVE

Thêm UI cấu hình tỷ lệ phân phối thặng dư (distribution config) vào màn `/admin/htx/resolutions` — hiện config chỉ set được qua API trực tiếp, sysadmin không thể vận hành qua màn hình.

## 2. HIỆN TRẠNG

- API đã đầy đủ: `GET/POST /api/admin/htx/resolutions/config?htxTenantId=...`
- API client đã có sẵn: `HtxAdminApiClient.GetDistributionConfigAsync` + `SaveDistributionConfigAsync` (line ~190-215) — **không trang nào gọi** (grep = 0 usages trong Components)
- Khi seeding demo (2026-12-24) phải POST config bằng curl: patronagePoolMinPct, fundMinPctExternal, usageWeight, laborWeight, effectiveFrom
- **Impact thật:** số "Quyền lợi dự kiến" trên member statement (`/coop/statement`) tính theo config này — không có config thì estimated benefit không phản ánh đúng chính sách HTX

## 3. CHANGES

| File | Change |
|---|---|
| `5_WebApps/ShopERP/Components/Pages/Admin/HtxResolutions.razor` | Thêm section "Cấu hình phân phối mặc định" đầu trang: form 5 fields (PatronagePoolMinPct %, FundMinPctExternal %, UsageWeight, LaborWeight, EffectiveFrom date) + nút Lưu → gọi `SaveDistributionConfigAsync`; hiển thị config hiện hành (load bằng `GetDistributionConfigAsync`) |
| `6_Tests/VanAn.ShopERP.Tests/` | bUnit test: render form với config hiện hữu, save gọi đúng API client với đúng tham số |

### Ràng buộc nghiệp vụ cần thể hiện trên UI

- UsageWeight + LaborWeight nên = 1.0 (hiển thị trợ giúp; không hard-block vì nghiệp vụ có thể cho phép lệch — kiểm tra validation phía server trước khi quyết định)
- EffectiveFrom: config có hiệu lực theo thời điểm (asOf query đã hỗ trợ) — hiển thị rõ "áp dụng từ ngày"
- Giải thích ngắn trên form: config này chi phối số **dự kiến** trên member statement; số **chính thức** theo nghị quyết từng kỳ bên dưới

## 4. UI PLATFORM

- Dùng VanAnCard/VanAnInput/VanAButton theo pattern sẵn có trong HtxResolutions — KHÔNG custom HTML/CSS
- Tenant picker (`htx-picker`) đã có sẵn trên trang — config load/save theo HTX đang chọn

## 5. ACCEPTANCE

- [ ] Sysadmin mở `/admin/htx/resolutions`, chọn HTX → thấy config hiện hành (hoặc form trống nếu chưa có)
- [ ] Lưu config mới → GET lại trả đúng giá trị vừa lưu (round-trip)
- [ ] Member statement "Quyền lợi dự kiến" thay đổi tương ứng sau khi đổi trọng số (verify qua API `/api/member/{id}/statement`)
- [ ] Tests pass trong CI cùng commit (T1 rule)

## 6. NOTES

- Auth: trang đã `SystemAdmin` policy — giữ nguyên; khi roadmap mở Owner-tenant tự vận hành, config này là một trong những thứ Owner HTX cần tự quản
- Demo seed data (2026-12-24): config đang là patronage pool 50%, fund 20%, usage weight 0.7 — có thể dùng làm giá trị mẫu khi RV
