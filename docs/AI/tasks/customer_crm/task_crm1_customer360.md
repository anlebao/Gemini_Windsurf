# CRM-1 — Customer 360 detail page

**Batch:** 1 (parallel) · **Mode:** IMPLEMENT · **Depends on:** CRM-0 pushed
**Master plan:** `docs/AI/plans/customer-crm-master-plan.md` (D1)

## Scope (ONLY these files — do NOT touch CustomerList.razor; link is CRM-5's job)

- NEW `5_WebApps/ShopERP/Modules/Crm/ICrmCustomerService.cs` + `CrmCustomerService.cs` — aggregate per-customer:
  - `Task<CustomerDetailDto?> GetDetailAsync(Guid customerId)` → profile (Customer fields), context (`ICustomerContextService.GetContextAsync` — VisitCount, last visit, labels, plate, StaffNote), last 20 orders (`IOrderRepository.GetByCustomerIdAsync`), points (LoyaltyRewards for this tenant), vouchers (`RedemptionService.GetCustomerVouchersAsync`), redemptions (`GetCustomerRedemptionsAsync`), campaigns received (`IPromoCampaignService.GetCampaignsForCustomerAsync` + per-recipient status).
  - TenantId: resolve same way CustomerList services do (tenant-scoped repositories handle it).
- NEW `5_WebApps/ShopERP/Components/Pages/Admin/CustomerDetail.razor`:
  - `@page "/admin/customers/{Id:guid}"` · `@rendermode InteractiveServer` · `@layout AdminLayout` · `[Authorize(Policy = "OwnerOnly")]`
  - Sections (VanACard): ① Profile (tên/SĐT/email/hạng/điểm/identity/birthday/Tổng chi/Lần mua cuối/xe quen nếu có) ② Nhãn gu & ghi chú (labels + StaffNote, readonly — editing stays on counter) ③ Đơn hàng gần đây (table: ngày, mã, tổng tiền, trạng thái) ④ Voucher đang giữ (code, hạn, status) ⑤ Đổi quà (redemption history) ⑥ Chiến dịch đã nhận (title, ngày gửi, trạng thái + link → /admin/promo-campaigns).
  - Back link → `/admin/customers`. data-testid on each card (`customer360-profile`, `-orders`, `-vouchers`, `-campaigns`).
- DI: register `ICrmCustomerService` in ShopERP Program.cs module registration pattern.
- Tests: bUnit `CustomerDetailTests` (empty state, sections render, not-found) + service aggregation test. `6_Tests/VanAn.ShopERP.Tests`.

## DoD
- Page renders all 6 sections from a real customerId; 404-state for unknown id; tests pass; build 0 errors.
