# Master Plan: COD Risk Control — Reseller Cấp 1 Readiness Gaps (G1–G5)

> **Status:** ✅ IMPLEMENTED — G1+G2 (PR #231), G4+G5 (PR #232), G3 bond (PR #233) đều merged main b4f5e847
> **Residual:** G6 einvoice-issuer verify (Phase V card #5) — follow-up riêng; G7 enhancements chưa lên lịch
> **Created:** 2026-10-30
> **Source:** BOM `docs/specs/BOM-community-commerce-v2.md` (Cấp 1 — Reseller-led) + Audit session 2026-10-30
> **Verdict audit:** Core money-flow + kế toán + commission + TNCN ✅ sẵn; **lớp kiểm soát rủi ro tiền mặt thiếu** → chưa đạt "sẵn sàng 100%" cho pilot COD thật.

## Audit Summary

Core đã có (verified code):
- `CommerceMode` Reseller toggle (global + per-tenant override) + snapshot per-order
- `ProductCostPrice` + `/api/admin/product-cost-price`
- `ConfirmCodAsync` 5-leg split + `RemitCodAsync` (atomic, idempotent, Reseller → PlatformWallet)
- 3-bookset reseller accounting (Supplier/Reseller/Platform), VAT đúng chiều
- `CoolingPeriodJob` (24h, RiskScore<60, chặn cancelled) + `HeldTimeoutJob` (48h auto-reject)
- `ITncnWithholdingService` + `/api/admin/tncn-withholding`
- `ConfirmExternalPaymentAsync` (non-COD path) + withdrawal min 500K / 1-request / cancel

Gaps (BOM mục 1.3 + 2 điểm degrade-im-lặng):

| # | Gap | Severity | Task card | Chạm Domain? |
|---|---|---|---|---|
| G1 | Không cap COD outstanding — shipper ôm tiền vô hạn vẫn nhận đơn | 🔴 Critical | `task_card_01_cod_outstanding_cap.md` | Không |
| G2 | Không remit SLA / auto-flag — không ai phát hiện shipper trễ nộp | 🔴 Critical | `task_card_02_remit_sla_job.md` | Có (option: FraudFlagType mới — Gate 5) |
| G3 | Không ký quỹ shipper (ShipperBond) | 🟡 High | `task_card_03_shipper_bond.md` | Có (WalletTransactionType=16 — Gate 5) |
| G4 | ProductCostPrice thiếu → CostPrice=0, margin phình, im lặng | 🟡 High | `task_card_04_costprice_missing_block.md` | Không |
| G5 | OwnerTenantId null → mất reseller bookset, degrade im lặng | 🟡 High | `task_card_05_ownertenantid_fallback.md` | Không |
| G6 | e-invoice issuer identity (reseller vs supplier) — cần verify | 🟠 Verify-only | gộp vào card 05 (step V1) | — |

## Sequencing

```
Sprint A (trước pilot — BẮT BUỘC):   G1 → G2          (risk control tối thiểu, ~1–1.5 ngày)
Sprint A (hardening):               G4 → G5          (chống sai sổ im lặng, ~1 ngày)
Sprint B (sau pilot):               G3               (bond = feature mới, ~2 ngày)
```

**Go/No-Go pilot COD thật:** G1 + G2 PASS RV. G4/G5 nên có nhưng có thể chấp nhận manual-review nếu scope pilot nhỏ (<10 shop, admin theo dõi đơn hàng ngày). G3 thay tạm bằng cap thấp (500K–1tr) + SLA ngắn (24h) trong giai đoạn đầu.

## Shared Decisions (áp cho mọi card)

- **SystemSetting keys mới** (pattern hiện có — xem `CommerceModeService` const keys):
  - `Community_MaxCodOutstanding` (decimal, default `3000000`)
  - `Community_RemitSlaHours` (int, default `48`)
  - `Community_RequireShipperBond` (bool, default `false` — rollout sau)
  - `Community_ShipperBondAmount` (decimal, default `1000000`)
  - `Reseller_RequireCostPrice` (bool, default `false` → warn; `true` → block)
  - `Reseller_FallbackOwnerTenantId` (Guid string, default empty → platform tenant)
- **Jobs mới** theo pattern `CoolingPeriodJob`: `BackgroundService` + `IBackgroundServiceToggleService` gate + hourly + `AddHostedService` trong `2_Gateway/Program.cs` (~line 2127).
- **Gate 5 / Domain approval:** G2 (nếu thêm `FraudFlagType.RemittanceOverdue`) và G3 (`WalletTransactionType.ShipperBond=16`) chạm `1_Shared/Domain.cs` enum — cần tech-lead approval trước khi implement. Option không-đổi-Domain được nêu trong từng card.
- **Rollback:** tất cả enforcement đặt sau setting toggle — tắt setting = hành vi cũ, rollback tức thì không cần revert code.

## Verification (tổng — sau khi hoàn thành)

1. Shipper có pending-remittance > cap → `accept-order` bị từ chối 409 kèm lý do
2. COD quá SLA chưa remit → FraudFlag + CommunityRole deactivated + admin thấy trong fraud-flags
3. Đơn Reseller thiếu cost price → warn log + margin<0 flag (hoặc block khi strict)
4. Đơn POS (không sourceDomain) trong Reseller mode → fallback owner + log đầy đủ, bookset đủ 3 sổ
5. `dotnet build` 0 errors + targeted tests pass + guard-check pass
