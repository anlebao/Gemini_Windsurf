# CRM-5 — Integration: CustomerList.razor (sole owner) + E2E

**Batch:** 2 (LAST — after CRM-1..4 all merged) · **Mode:** IMPLEMENT
**Master plan:** `docs/AI/plans/customer-crm-master-plan.md` (D2-D7)

## Scope (ONLY `CustomerList.razor` + E2E spec + its tests)

- N+1 fix: replace per-customer `GetCustomerRewardsAsync` loop (line ~250) with one `GetAllRewardsAsync()` → `Dictionary<Guid,int>` lookup.
- "Thao tác" column: add `Chi tiết` link → `/admin/customers/{c.Id}` (keep "Gửi").
- Retention strip (top of page, stat cards): Sắp mất / Ngủ đông / Sinh nhật tháng này / VIP / Mới — each card = count (from `ICrmSegmentService.GetAutoTagCountsAsync`) + click → applies corresponding `CustomerSegmentCriteria` filter. Win-back preset button → opens composer prefilled "Ưu đãi quay lại dành riêng cho anh/chị!" + reward section visible.
- Auto-tag chips row under filter bar: chip per tag w/ count, toggle = apply filter.
- Saved segments dropdown: load `GetSavedSegmentsAsync`, "Lưu bộ lọc hiện tại" (name prompt), "Xóa segment".
- Composer submit: pass `payload.RewardType/RewardPoints/RewardCatalogItemId` → new `CreateCampaignAsync` signature (CRM-4).
- Inject new services: `ICrmSegmentService` (+ catalog for composer handled inside composer).
- E2E (Gate 4): `6_Testing/e2e-tests/customer-crm.spec.ts` — list→detail nav, detail sections visible, chip filter, recipient→customer link. Self-gated e2e tier, pattern = `priority-privacy-tenant-matrix.spec.ts`.
- bUnit: update `CustomerList` tests for new columns/cards/composer contract + mock `ICrmSegmentService` in `ComponentTestBase` if it globally mocks services (T2 rule).

## DoD
- Master-plan DoD items 1-6 all satisfied; build + tests + guard-check pass.
