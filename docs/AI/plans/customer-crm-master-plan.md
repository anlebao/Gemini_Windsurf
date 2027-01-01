# Master Plan — Customer CRM Upgrade (/admin/customers ↔ /admin/promo-campaigns)

**Approved scope (user 2027-01-01):** FULL L1+L2+L3 including voucher-attach (Gate 5 pre-approved: PromoCampaign reward columns + RedemptionRecord.Source + PromoCampaignRecipient.VoucherId + migration).
**Store reality:** all CRM data lives in ShopERP per-tenant SQLite (PromoCampaign migration is under `5_WebApps/ShopERP/Migrations/`). Customer/Order/LoyaltyRewards/Voucher/RedemptionRecord/CustomerContext all in same DB → no Gateway call needed for any feature below.

## Verified facts (audit 2027-01-01)

| # | Fact | Evidence |
|---|---|---|
| F1 | `CustomerList.razor` = list + ephemeral filter + "Gửi" push only. No detail view, no links | `Components/Pages/Admin/CustomerList.razor` (456 lines) |
| F2 | N+1 bug: `GetCustomerRewardsAsync` per customer in loop | CustomerList.razor:250 |
| F3 | `Customer` has Tier, LoyaltyPoints, TotalSpent, LastOrderDate, Birthday, IdentityLevel, DeviceId | Domain.cs:940-1092 |
| F4 | `CustomerSegmentCriteria` = 12 fields (tier/spent/points/lastOrder/birthday/push…) | `1_Shared/Domain/CustomerSegmentCriteria.cs` |
| F5 | `CustomerContext` module: VisitCount, last visit, labels (Like/Constraint), plate, StaffNote, search, `GetContextAsync(tenantId, customerId, deviceId, plate)` | `Modules/CustomerContext/ICustomerContextService.cs` |
| F6 | `ILoyaltyRewardsService`: `GetAllRewardsAsync()` (batch — N+1 fix), `AddPointsAsync(custId, tenantId, pts, reason)` | `ILoyaltyRewardsService.cs` |
| F7 | `RedemptionService`: `GetCustomerVouchersAsync`, `GetCustomerRedemptionsAsync`, `RedeemAsync` (creates RedemptionRecord+Voucher) | `3_CoreHub/Services/RedemptionService.cs` |
| F8 | `Voucher` ctor requires `redemptionRecordId`; fields: code, QRData, Status, ExpiresAt | Domain.cs:~1779 |
| F9 | `RedemptionRecord` ctor requires `pointsSpent > 0`; Status Pending→Fulfilled | Domain.cs:1704 |
| F10 | `PromoCampaignJob`: poll Pending → per-recipient `SendPromoNotificationAsync` → MarkSent/Failed; hook point after send-success | `Services/PromoCampaignJob.cs:90-160` |
| F11 | `PromoCampaign` cols: Title/Message/Url/Status/counts/SegmentSnapshotJson; `PromoCampaignRecipient`: CampaignId+CustomerId+Status+SentAt+ErrorMessage | Domain.cs:1833-1890 |
| F12 | `IOrderRepository` has NO GetByCustomerId — new method needed | `3_CoreHub/Repositories/IOrderRepository.cs` |
| F13 | `SystemSetting` DbSet exists in ShopERPDbContext → saved-segment KV, no entity | ShopERPDbContext.cs:205 |
| F14 | EF configs: `3_CoreHub/Infrastructure/Configurations/PromoCampaign*Configuration.cs`; check both ShopERP SQLite + CoreHub PG contexts apply | F14 |
| F15 | `RedemptionCatalogItem`: ProductName, PointsRequired, VoucherExpiryDays(30), IsGlobal, StockCount | Domain.cs:1651 |
| F16 | Admin pages already exist: RedemptionCatalogAdmin, RedemptionHistory, PromoCampaignList, PushCampaignsAdmin | Components/Pages/Admin/ |

## Design decisions

- **D1 — Customer 360 route:** `/admin/customers/{id:guid}` new page `CustomerDetail.razor`, OwnerOnly. Data via new `Modules/Crm/ICrmCustomerService` aggregating: profile+context (`ICustomerContextService`), orders (new `GetByCustomerIdAsync`), points (`GetAllRewardsAsync` filtered), vouchers/redemptions (`RedemptionService`), campaigns-received (foundation `GetCampaignsForCustomerAsync`).
- **D2 — Auto-tags (computed, no storage):** New=first order <30d; VIP=Tier Gold|Platinum; Loyal=VisitCount>=5 OR orders>=5; AtRisk=30-90d no order; Dormant=>90d no order; Birthday=Birthday month=this month. `CrmSegmentService.GetSegmentCountsAsync` returns counts + criteria for chip→filter.
- **D3 — Saved segments:** JSON list in `SystemSetting` key `crm.savedSegments` (name+criteria). CRUD via `CrmSegmentService`. No new entity.
- **D4 — Reward model (Gate 5, approved):**
  - `PromoCampaign` += `RewardType` (string? : null/"Points"/"Voucher"), `RewardPoints` (int?), `RewardCatalogItemId` (Guid?)
  - `RedemptionRecord` += `Source` (string "Customer"/"Campaign"), `PromoCampaignId` (Guid?); new factory `CreateCampaignGrant(tenantId, customerId, catalogItemId, campaignId)` — PointsSpent=0, Status=Fulfilled immediately.
  - `PromoCampaignRecipient` += `VoucherId` (Guid?) + `AttachVoucher(id)`.
  - Points reward: `AddPointsAsync` per recipient. Voucher reward: CampaignGrant RedemptionRecord + `Voucher` (existing ctor, code `CMP-XXXXXXXX`, ExpiresAt=+item.VoucherExpiryDays) → `recipient.AttachVoucher`.
  - Issuance in `PromoCampaignJob` AFTER send-success (MarkSent), wrapped try/catch — reward failure must NOT mark recipient failed.
- **D5 — Campaign↔customer linkage (2 chiều):** recipient name → `/admin/customers/{id}`; Customer 360 → "Chiến dịch đã nhận" list; campaign row → performance card (sent/failed + returned-in-7d via recipients × orders).
- **D6 — Retention strip:** cards on `/admin/customers` top: Sắp mất count / Sinh nhật tháng / Ngủ đông / Top-10 chi tiêu / tier distribution → each = 1-click segment → composer preset message.
- **D7 — N+1 fix:** single `GetAllRewardsAsync()` → `Dictionary<customerId, balance>`; push subs already batch.

## Workstream map (parallel-safe file ownership)

| WS | Owns files | Depends on |
|---|---|---|
| CRM-0 Foundation | Domain.cs (3 entities), Configurations, migrations, IOrderRepository+impl, IPromoCampaignService+impl (+2 methods) | — |
| CRM-1 Customer 360 | NEW `CustomerDetail.razor`, NEW `Modules/Crm/CrmCustomerService.cs`+iface, tests | CRM-0 |
| CRM-2 Segments | NEW `Modules/Crm/CrmSegmentService.cs`+iface, `CustomerSegmentationService.cs` (if needed), tests | CRM-0 |
| CRM-3 Campaign page | `PromoCampaignList.razor` only + tests | CRM-0 |
| CRM-4 Rewards+retention backend | `PromoCampaignJob.cs`, `PromoCampaignService.cs`, `PromoPushComposer.razor`, NEW `Modules/Crm/CampaignRewardService.cs`, tests | CRM-0 |
| CRM-5 Integration | `CustomerList.razor` ONLY (all UI wiring: detail link, chips, saved segments, retention strip, composer reward params, N+1 fix) + E2E spec | CRM-1..4 |

**Sequence:** CRM-0 push first → CRM-1/2/3/4 in parallel sessions → CRM-5 last (single owner of CustomerList.razor = zero merge conflict) → build+tests+guard+deploy+RV.

## DoD "100%" (user-usable)

1. `/admin/customers` mở được detail từng khách: profile, hạng, điểm, đơn hàng, voucher, nhãn/ghi chú, chiến dịch đã nhận.
2. Phân loại: chip auto-tag + số lượng + lưu/tải segment có tên; lọc 1-click.
3. Campaign: recipients link về detail; customer detail hiện chiến dịch đã nhận; campaign có card hiệu quả (gửi + % quay lại 7d).
4. Retention: strip "Sắp mất/Ngủ đông/Sinh nhật/Top" → 1-click win-back campaign.
5. Composer có tùy chọn kèm thưởng: điểm hoặc voucher (chọn từ redemption catalog); job cấp thưởng tự động, voucher xuất hiện ở RedemptionHistory + customer 360.
6. N+1 đã fix (batch load); guard-check pass; E2E spec cho page mới (Gate 4); RV demo green.

## Risks

- R1: PG-side `PromoCampaign*` configs may also map these entities → migration must be generated for the context(s) that actually hold the tables (ShopERP SQLite confirmed; verify PG).
- R2: `RedemptionRecord.CreateCampaignGrant` bypasses pointsSpent>0 — keep ctor strict, factory is the ONLY campaign path.
- R3: Reward issuance per recipient inside job loop — must not break rate-limit cadence; voucher code uniqueness enforced by `CMP-{8 random}` + retry once.
- R4: Customer detail queries must be tenant-scoped (all repos already tenant-filtered — do NOT IgnoreQueryFilters).
- R5: Composer payload change → CustomerList submit signature — integration batch owns both sides of the contract.
