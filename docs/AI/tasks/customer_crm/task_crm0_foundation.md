# CRM-0 — Foundation: Domain + Contracts + Migration

**Batch:** 0 (MUST land first — all WS depend on it) · **Mode:** IMPLEMENT · **Gate 5:** PRE-APPROVED (voucher-attach scope approved by user 2027-01-01)
**Master plan:** `docs/AI/plans/customer-crm-master-plan.md` (facts F1-F16, decisions D1-D7)

## Scope (ONLY these files)

- `1_Shared/Domain.cs` — 3 entity edits:
  - `PromoCampaign` (~line 1833): add `RewardType` (string?, null/"Points"/"Voucher"), `RewardPoints` (int?), `RewardCatalogItemId` (Guid?) + `ConfigureReward(string type, int? points, Guid? catalogItemId)` method.
  - `RedemptionRecord` (~line 1704): add `Source` (string, default "Customer"), `PromoCampaignId` (Guid?); NEW static factory `CreateCampaignGrant(TenantId, Guid customerId, Guid catalogItemId, Guid campaignId)` → PointsSpent=0, Source="Campaign", Status="Fulfilled", FulfilledAt=now. Keep existing ctor strict (pointsSpent>0).
  - `PromoCampaignRecipient` (~line 1885): add `VoucherId` (Guid?) + `AttachVoucher(Guid voucherId)`.
- EF configs `3_CoreHub/Infrastructure/Configurations/PromoCampaignConfiguration.cs`, `PromoCampaignRecipientConfiguration.cs`, RedemptionRecord config — map new columns (nullable). Verify if ShopERP SQLite uses same configs (check `ShopERPDbContext.OnModelCreating` ApplyConfigurationsFromAssembly) — apply migration to the context holding the tables (ShopERP SQLite confirmed; check PG too).
- NEW migration `AddCampaignRewardFields` (ShopERP/Migrations; + CoreHub if mapped there).
- `3_CoreHub/Repositories/IOrderRepository.cs` + impl: `Task<IEnumerable<Order>> GetByCustomerIdAsync(Guid customerId, int take = 20, CancellationToken ct = default)` — tenant-scoped, OrderByDescending CreatedAt/CreatedAtUtc.
- `1_Shared/Services/IPromoCampaignService.cs` + `3_CoreHub/Services/PromoCampaignService.cs`:
  - `Task<IReadOnlyList<PromoCampaign>> GetCampaignsForCustomerAsync(Guid customerId, int take = 20)` — campaigns where a PromoCampaignRecipient row exists for customerId (join recipients→campaign, newest first).
  - `Task<CampaignPerformance> GetCampaignPerformanceAsync(Guid campaignId)` — record `CampaignPerformance(int Total, int Sent, int Failed, int ReturnedWithin7d)` — ReturnedWithin7d = distinct recipients Status=Sent who have ≥1 Order.CreatedAt within [SentAt, SentAt+7d].

## Rules
- Domain purity: no EF/DbContext in Domain.cs. Single-identity pattern: new props are plain columns (not VOs) — no Ignore needed.
- Migration via `dotnet ef migrations add` on ShopERP (and CoreHub context if entities mapped there).
- Tests: unit test `CreateCampaignGrant` factory (0 points, Fulfilled, Source=Campaign) + `AttachVoucher` + repository GetByCustomerIdAsync ordering/tenant-scope. Target: `6_Tests/VanAn.Core.Tests`.

## DoD
- `dotnet build` Release on changed projects = 0 errors; new tests pass; migration file committed.
