# Task Card #5: OwnerTenantId null — fallback reseller + einvoice issuer verify

> **Status:** 🟡 PARTIAL — G5 fallback chain DONE (merged PR #232, Lane A) · G6 Phase V einvoice-issuer verify CHƯA làm → tách follow-up
> **Priority:** P1 — High (sai/thiếu sổ kế toán âm thầm cho đơn không-qua-domain)
> **Created:** 2026-10-30
> **Master plan:** `docs/AI/tasks/cod_risk_control/master_plan.md`
> **Prerequisite:** None
> **Effort:** 0.5–1 ngày (bao gồm verify G6)
> **Gap ref:** G5 + G6 (audit 2026-10-30)

## Problem

`SnapshotCommerceModeAsync` resolve `OwnerTenantId` (reseller tenant — bên xuất VAT cho customer) **chỉ qua** `sourceDomain → KhachLinkInstance.OwnerTenantId`:

- `sourceDomain` null (POS/legacy caller, admin tạo đơn) → null
- Domain chưa map `KhachLinkInstance.OwnerTenantId` → null
- → `GenerateResellerAccountingEntriesAsync` skip reseller bookset ("degraded mode", log warning) — chỉ còn supplier entries, **mất 2/3 sổ** và không ai biết ngoài log

**Evidence:**
- Resolution: `OrderService.cs:1700-1730` (warnings only)
- Skip: `GenerateResellerAccountingEntriesAsync` — `if (order.OwnerTenantId.HasValue ...)` else skip bookset #2 + #3 (`OrderService.cs:~760`)
- Fallback candidate đã có sẵn: `GetPlatformAccountingTenantIdAsync()` (`OrderService.cs:842`)

**G6 kèm theo (verify-only):** `EInvoiceOrchestrator`/`InvoiceObligationQueueProcessor` không tham chiếu `OwnerTenantId` — obligation chạy theo `order.TenantId` (supplier). Nếu einvoice phát hành danh nghĩa supplier trong khi reseller mới là merchant-of-record → **lệch vai trò pháp lý**. Cần xác nhận ai xuất HĐ cho buyer trong đơn Reseller.

## Solution

**Fallback chain** trong `SnapshotCommerceModeAsync` thay cho warn-and-null:

```
OwnerTenantId =
  1. sourceDomain → KhachLinkInstance.OwnerTenantId           (giữ nguyên)
  2. fallback: Reseller_FallbackOwnerTenantId (SystemSetting, Guid)
  3. fallback: GetPlatformAccountingTenantIdAsync()           (platform = reseller mặc định)
  4. vẫn null → LOG ERROR (không phải warning) + đánh dấu order cần review
```

Lý do: trong BOM Cấp 1, reseller mặc định **chính là platform** — khi không resolve được domain, fallback về platform đúng business hơn là để null.

**Strict option:** `Reseller_RequireOwnerTenant` (bool) — khi `true`, thiếu owner → block order (cho đơn bắt buộc đủ 3 sổ); default `false` = fallback chain.

## Scope Checklist

### Phase V — Verify G6 trước (Day 1 — nửa ngày)
- [ ] V1: Trace einvoice issuance cho đơn Reseller: obligation enqueue theo `TenantId` nào → provider nào phát hành → issuer identity là supplier hay reseller tenant? (`InvoiceObligationQueueProcessor`, `EInvoiceOrchestrator`, einvoice provider config per-tenant)
- [ ] V2: Kết luận: (a) đúng — reseller tenant phát hành → chỉ document; (b) sai — supplier phát hành → mở task card riêng (issuer routing theo OwnerTenantId) vì đụng provider credential/compliance
- [ ] V3: Ghi kết quả vào master_plan + BOM note

### Phase A — Fallback (Day 1)
- [ ] A1: Setting `Reseller_FallbackOwnerTenantId` + `Reseller_RequireOwnerTenant` trong `CommerceModeService`
- [ ] A2: Fallback chain trong `SnapshotCommerceModeAsync` — upgrade log: không-resolve-được = ERROR (không Warning), kèm orderId + sourceDomain
- [ ] A3: Strict mode: không resolve được (cả 3 tầng) + require → throw

### Phase B — Tests + docs (Day 2)
- [ ] B1: Unit tests: domain unmapped → fallback platform; setting riêng → dùng setting; strict → throw
- [ ] B2: RV: tạo đơn POS (sourceDomain null) trong Reseller mode → bookset đủ 3 sổ, owner = platform tenant
- [ ] B3: Update guide admin: bảng "khi nào OwnerTenantId resolve thế nào"

## Verification

1. Đơn checkout domain đã map → OwnerTenantId = instance owner (giữ nguyên)
2. Đơn POS/admin (null domain) → OwnerTenantId = fallback (setting hoặc platform), 3 booksets đầy đủ
3. Strict mode + không resolve → order không tạo
4. V1–V2: kết luận einvoice issuer được ghi nhận (đúng hoặc task mới)

## Files to modify

| File | Change | Lines |
|---|---|---|
| `3_CoreHub/Services/OrderService.cs` | Fallback chain + error-level log + strict throw | ~40 |
| `3_CoreHub/Services/CommerceModeService.cs` + `ICommerceModeService.cs` | 2 settings mới | ~25 |
| `6_Tests/*` | Coverage | ~100 |

## Risks

| # | Risk | Mitigation |
|---|---|---|
| R1 | Fallback platform làm đơn supplier-book ghi sai chủ thể | Platform là reseller mặc định đúng BOM Cấp 1; setting cho phép override |
| R2 | Đổi hành vi đơn cũ đã degrade | Snapshot per-order — chỉ đơn mới; đơn cũ giữ nguyên (đúng semantics) |
| R3 | G6 ra kết luận "sai issuer" → scope phình | Tách task card riêng, không gộp vào card này |
| R4 | Log ERROR nhiều → noise | Chỉ khi cả 3 tầng fail — hiếm |

## Related

- `SnapshotCommerceModeAsync` — `3_CoreHub/Services/OrderService.cs:1639-1740`
- `GenerateResellerAccountingEntriesAsync` — `3_CoreHub/Services/OrderService.cs:712-834`
- `GetPlatformAccountingTenantIdAsync` — `3_CoreHub/Services/OrderService.cs:842`
- `InvoiceObligationQueueProcessor` — `3_CoreHub/Services/InvoiceObligationQueueProcessor.cs`
- `KhachLinkInstance.OwnerTenantId` — `3_CoreHub/Infrastructure/Configurations/KhachLinkInstanceConfiguration.cs:42`
