# Task Card #3: Shipper Bond — ký quỹ trước khi nhận đơn COD

> **Status:** ✅ DONE — merged PR #233 (Lane C, commit b4f5e847)
>   ShipperBond=16/BondForfeit=17, toggles Community_RequireShipperBond (OFF default) + Community_ShipperBondAmount, forfeit-first trong RemittanceSlaJob, admin bond deposit/release endpoints
> **Priority:** P1 — High nhưng không block pilot nếu G1+G2 đã có
> **Created:** 2026-10-30
> **Master plan:** `docs/AI/tasks/cod_risk_control/master_plan.md`
> **Prerequisite:** Card #1 + #2 done (cap + SLA live trước; bond là lớp bảo vệ chủ động)
> **Effort:** 2 ngày
> **Gap ref:** G3 (audit 2026-10-30)
> **⚠ Gate 5:** thêm `WalletTransactionType.ShipperBond=16` + leg mới → Domain change, cần tech-lead approval

## Problem

Cap (G1) chỉ chặn nhận thêm khi outstanding vượt ngưỡng; SLA (G2) chỉ phạt SAU khi trễ hạn. Cả 2 đều **reactive** — nếu shipper ôm tiền bỏ trốn, platform vẫn lỗ toàn bộ (đã settle cho shop + ghi fee trên ledger). Cần **ký quỹ proactive**: shipper nạp tiền trước, default → trừ quỹ.

**Evidence:**
- `Deposit = 12` trong `WalletTransactionType` — nhưng comment rõ: "Collaborator nạp tiền vào ví (deposit for SMS OTP fees)" — **không phải** bond cho COD, semantics khác
- `WalletTransactionType` enum đã tới `TncnWithholding = 15` (Domain.cs:5410) — slot tiếp = 16
- Withdrawal flow + `confirm-advance-received` có sẵn khung payout/advance

## Solution

**Model:** bond = khoản nạp trước nằm trong shipper wallet, "earmarked" (không cho rút khi đang active). Quyết định modeling cần chốt:

- **Option A (khuyến nghị — ít thay đổi):** dùng `Deposit` leg + field `HeldBondAmount` trên `CommunityRole` (hoặc tính từ wallet tx type mới `ShipperBond=16`). Accept-order yêu cầu bond ≥ `Community_ShipperBondAmount`.
- **Option B (nặng):** entity `ShipperBond` riêng (amount, status, order coverage) — chính xác hơn nhưng thêm bảng + migration + admin UI.

**Flows:**
```
Nạp bond:   shipper chuyển khoản → admin confirm → ShipperBond(+amount, shipper wallet)
Accept:     AcceptOrderAsync + check bond active khi setting Community_RequireShipperBond=true
Default:    shipper overdue SLA → auto trừ bond (leg Remittance thay bằng bút toán
            BondForfeit → PlatformWallet) + outstanding giảm tương ứng
Rút bond:   chỉ khi IsActive=false hoặc outstanding=0 → withdrawal qua flow có sẵn
```

**Rollout an toàn:** `Community_RequireShipperBond=false` default → shipper cũ không bị block đột ngột; bật per-giai-đoạn.

## Scope Checklist

### Phase A — Domain + leg (Day 1, sau Gate 5 approval)
- [ ] A1: `WalletTransactionType.ShipperBond = 16` (+ `BondForfeit = 17` nếu tách) — tech-lead duyệt
- [ ] A2: `WalletService` methods: `DepositBondAsync`, `ForfeitBondAsync` (atomic, idempotent)
- [ ] A3: Bond-balance query: `Σ ShipperBond − Σ BondForfeit` per shipper

### Phase B — Gates + UI (Day 1–2)
- [ ] B1: Settings `Community_RequireShipperBond` (bool) + `Community_ShipperBondAmount` (decimal, default 1tr)
- [ ] B2: `AcceptOrderAsync` — đơn COD yêu cầu bond khi toggle ON (xếp SAU cap check card #1)
- [ ] B3: `RemittanceSlaJob` (card #2) — overdue → forfeit bond trước khi flag/suspend (giảm outstanding tương ứng)
- [ ] B4: Wallet UI — section "Ký quỹ COD" (balance + nạp + trạng thái)

### Phase C — Admin + tests (Day 2)
- [ ] C1: Admin confirm nạp bond (manual bank-ref — reuse withdrawal/pending pattern)
- [ ] C2: Tests — nạp/forfeit/rút, gate on/off, forfeit giảm outstanding
- [ ] C3: Guide update — shipper doc section ký quỹ

## Verification

1. Toggle ON + shipper chưa nạp bond → accept đơn COD bị từ chối; đơn non-COD OK
2. Nạp bond 1tr → accept OK; overdue → forfeit → outstanding giảm, bond về 0
3. Toggle OFF → hành vi như hiện tại (rollback tức thì)
4. Bond không rút được khi role active (verify withdrawal guard)

## Files to modify

| File | Change | Lines |
|---|---|---|
| `1_Shared/Domain.cs` | `ShipperBond=16` (+`BondForfeit=17`) trong WalletTransactionType | +4 — **Gate 5** |
| `3_CoreHub/Services/WalletService.cs` | Deposit/Forfeit/balance methods | ~150 |
| `3_CoreHub/Services/CommunityOrderService.cs` | Bond gate | ~15 |
| `3_CoreHub/Services/RemittanceSlaJob.cs` | Forfeit-first khi overdue | ~30 |
| `5_WebApps/KhachLink/Pages/Wallet.razor` | Bond section | ~60 |
| `6_Tests/*` | Coverage | ~200 |

## Risks

| # | Risk | Mitigation |
|---|---|---|
| R1 | Shipper không chịu nạp quỹ → thiếu shipper | Rollout toggle per-shipper/phase; pilot chạy cap+SLA trước |
| R2 | Trừ quỹ nhầm khi remit đang pending xử lý | Forfeit chỉ khi overdue SLA rõ ràng + idempotent per order |
| R3 | Bond ≈ rút được → ký quỹ ảo | Withdrawal guard: balance trừ bond-earmarked |
| R4 | Tăng phức tạp ledger | Chỉ 2 leg mới, reuse atomic + reversal pattern có sẵn |

## Related

- `WalletTransactionType` — `1_Shared/Domain.cs:5395-5411`
- `RemitCodAsync` — `3_CoreHub/Services/WalletService.cs:897`
- Withdrawal single-request — `3_CoreHub/Services/WalletService.cs:1324`
- Card #2 SLA job — `task_card_02_remit_sla_job.md`
