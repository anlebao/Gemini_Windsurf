# CRM-3 — Promo-campaigns page: links + performance card

**Batch:** 1 (parallel) · **Mode:** IMPLEMENT · **Depends on:** CRM-0 pushed
**Master plan:** D5

## Scope (ONLY `PromoCampaignList.razor` + its tests)

- Recipient name column → `<a href="/admin/customers/{CustomerId}">@r.CustomerName</a>`.
- New card per expanded campaign OR column: performance = `GetCampaignPerformanceAsync(campaignId)` → show `Đã gửi X/Y · Z quay lại trong 7 ngày (P%)` (ReturnedWithin7d). Render inside expanded detail row to keep table light.
- Campaign list gets back-link convention consistent (no change needed to "Tạo chiến dịch" button).
- Tests: bUnit update `PromoCampaignListTests` (mock GetCampaignPerformanceAsync, assert link href + perf text). `6_Tests/VanAn.ShopERP.Tests`.

## DoD
- Recipient names are links; expanded campaign shows performance line; tests pass.
