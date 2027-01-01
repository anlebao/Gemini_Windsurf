# CRM-2 — Segmentation: auto-tags + saved segments (backend)

**Batch:** 1 (parallel) · **Mode:** IMPLEMENT · **Depends on:** CRM-0 pushed
**Master plan:** D2, D3

## Scope (ONLY these files — no .razor edits; UI wiring is CRM-5)

- NEW `5_WebApps/ShopERP/Modules/Crm/ICrmSegmentService.cs` + `CrmSegmentService.cs`:
  - `record AutoTagDef(string Key, string LabelVi, CustomerSegmentCriteria Criteria)`
  - `Task<IReadOnlyList<SegmentCount>> GetAutoTagCountsAsync()` → for each tag: key, label, count. Tags (D2): `new` (mới <30d), `vip` (Gold|Platinum — 2 queries or criteria CustomerTier), `loyal` (LastOrderWithinDays≤90 AND TotalSpent threshold — use criteria proxy: ≥3 lần? If criteria can't express visit count, count via TotalSpent>=threshold OR document proxy), `at_risk` (LastOrderBefore=now-30d AND LastOrderAfter=now-90d… careful: criteria has LastOrderAfter/Before = last order IN RANGE), `dormant` (LastOrderBefore=now-90d), `birthday` (BirthdayMonth=now.Month).
  - Map tag→CustomerSegmentCriteria so CRM-5 can apply chip → existing filter pipeline.
  - `Task<IReadOnlyList<SavedSegment>> GetSavedSegmentsAsync()` / `SaveSegmentAsync(name, criteria)` / `DeleteSegmentAsync(id)` — JSON list in `SystemSetting` key `crm.savedSegments` (ShopERPDbContext.SystemSettings — check entity shape first; if Key/Value columns, store serialized array; else simplest per-row `crm.segment.{guid}` keys).
- Extend `CustomerSegmentCriteria`? NO — use existing fields only. If `loyal` can't be expressed, drop it or approximate via TotalSpent — document choice.
- Tests: `CrmSegmentServiceTests` — tag criteria mapping, saved-segment roundtrip, counts vs seeded customers. `6_Tests/VanAn.ShopERP.Tests` (or Core.Tests if service lives in CoreHub — prefer ShopERP module per F-store).

## DoD
- Counts correct against seeded customers; save/list/delete segment roundtrip; build 0 errors.
