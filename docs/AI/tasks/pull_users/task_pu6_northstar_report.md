# TASK CARD PU6 — NORTH-STAR REPORT CHO OWNER

> Status: ⬜ TODO · SRS: FR-PU6 · Audit: M4 · Phụ thuộc: PU3+PU5 (cần data opt-in + ref) — làm cuối
> Bài toán: chiến lược chỉ đúng nếu đo được — owner cần thấy % đơn sân nhà, opt-in rate, đơn từ live/ref. Dữ liệu đã rải rác trong orders/subscriptions/customers — chỉ cần query view.
> Phạm vi: 1 trang read-only + query service. KHÔNG build pipeline BI/analytics mới.

---

## 1. MỤC TIÊU

Trang `/reports/platform-funnel` (hoặc section trong dashboard hiện có) cho owner thấy 4 số tuần này vs tuần trước:

| Chỉ số | Nguồn |
|---|---|
| % đơn sân nhà / tổng đơn | Orders qua KhachLink channel (check cách phân biệt nguồn đơn hiện có — `OrderChannel`/`Source`?) |
| Đơn từ live | `CustomerNotes LIKE '[Live:%'` hoặc `LiveSessionId` nếu có column |
| Opt-in rate | PushSubscriptions count + EmailOptIn count ÷ customers mới tuần |
| Repeat rate | % khách có ≥2 đơn |

**KHÔNG làm:** export, dashboard realtime, per-seller breakdown (v2).

## 2. THIẾT KẾ

- `IPullFunnelReportService` (CoreHub): `GetWeeklyAsync(tenantId, week)` → aggregate DTO; query thẳng DbContext (read-only, AsNoTracking) — không materialized table
- Page ShopERP: card metric đơn giản theo convention admin pages (VanACard + bảng)
- Gating: chỉ owner role thấy

## 3. FILES

- Tạo: `PullFunnelReportService.cs` + tests · `Reports/PlatformFunnel.razor` (hoặc tên theo convention menu)
- Sửa: sitemap/nav += link

## 4. TDD

- T1 aggregate đúng: seed orders kênh khác nhau → % sân nhà đúng
- T2 đơn `[Live: id]` đếm đúng
- T3 week rỗng → zeros, không throw
- T4 cross-tenant: tenant A không thấy số tenant B

## 5. ACCEPTANCE CRITERIA

- [ ] AC1 Owner mở trang → 4 số tuần này vs tuần trước
- [ ] AC2 Số khớp query tay trên DB
- [ ] AC3 Tenant khác không lộ (T4)
- [ ] AC4 T1-T4 pass

## 6. RV

- So sánh số trên trang với SQL tay trên DB production pilot tenant.
