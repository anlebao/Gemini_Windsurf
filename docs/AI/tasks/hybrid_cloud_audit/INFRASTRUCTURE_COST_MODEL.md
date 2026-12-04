# INFRASTRUCTURE_COST_MODEL.md

> Ngày: 2026-12-04 · **Toàn bộ số liệu là ESTIMATE [ASM]** — chưa có billing export GCP và chưa có báo giá phần cứng. Đơn vị USD list price on-demand asia-southeast1, 1 USD ≈ 25.000 VND giả định.

## 1. GCP hiện tại — danh nghĩa (chưa verify billing)

| Hạng mục | Sl | ~$/tháng | Ghi chú |
|---|---|---|---|
| e2-small ×7 (metering/ai/voice/atrs/live/khachlink/accounting) | 7 | ~$13.4 ×7 = $94 | 2vCPU/2GB shared |
| e2-custom-medium-2048 (gateway) | 1 | ~$33 | |
| e2-micro (shop-a) | 1 | ~$7 | |
| PD ~150GB mixed std/balanced | | ~$8–10 | |
| Static IP ×3 | 3 | ~$7.3 | $2.4/ip + unused? |
| Snapshots ~40 × ~10-20GB | | ~$5–15 | incremental, rẻ |
| Egress | ? | Unknown | **[OQ — billing]** |
| **Tổng danh nghĩa** | | **~$150–170/tháng** | ~45–50 triệu VND/năm |

## 2. Option A — Private Cloud production

| Cost | Conservative (1 host) | Expected (2 host HA tối thiểu) | Ghi chú |
|---|---|---|---|
| CAPEX server(s) | 30–50tr | 70–120tr | 8C/64G, NVMe mirror, UPS, switch |
| CAPEX backup NAS | 10–15tr | 15–25tr | |
| OPEX điện (~300W×24h) | ~0,5tr/tháng | ~1tr/tháng | |
| OPEX internet business + IP tĩnh | 1–3tr/tháng | 1–3tr/tháng | **[OQ — ISP thật]** |
| OPEX bảo trì/thay linh kiện | ~5% CAPEX/năm | | |
| Ops labor | **không giá** | **không giá** | bottleneck thật — chưa tính được |
| 3-yr TCO | ~50–90tr | ~120–200tr | chưa gồm downtime risk |
| 5-yr TCO | ~70–130tr | ~160–280tr | |

So với GCP (~$150/tháng ≈ 45tr/năm ≈ 135tr/3yr): **Option A production ~ tương đương hoặc đắt hơn** khi tính HA tối thiểu + labor — chưa kể rủi ro SPOF. `[INF]`

## 3. Option B — Hybrid (khuyến nghị)

| Cost | Expected | Ghi chú |
|---|---|---|
| GCP production (giữ nguyên) | ~$150–170/tháng | +resize disk gateway/shop-a (+~$2) |
| Private Cloud — 1 mini host (N100/Ryzen mini PC 32GB + 2×2TB) | ~12–18tr CAPEX 1 lần | đủ cho backup repo + dev/staging + restore drill |
| OPEX điện (~30W) + ISP hiện có | ~0,2tr/tháng | dùng ISP hiện tại, không cần inbound |
| WireGuard | $0 | |
| Optional: accounting VPS VN thay thế (Viettel/IDC nhỏ) nếu không mua phần cứng | ~150–300K/tháng (~$6–12) | thay mua host nếu không muốn CAPEX |
| 3-yr TCO | ~GCP 135–150tr + 15–20tr = **~150–170tr** | |
| 5-yr TCO | ~225–250tr + ~20tr = **~245–270tr** | |

## 4. Bảng TCO so sánh (SRS §12.4)

| Cost Category | Option A — Private Cloud | Option B — Hybrid | Notes |
|---|---|---|---|
| Initial CAPEX | 40–140tr | 12–18tr | A cần ≥2 host cho HA |
| Monthly OPEX | 1,5–4tr + labor | ~0,2tr | |
| GCP monthly | $0 (nếu dời hết) — nhưng mất HA/edge | ~$150–170 | |
| Backup/offsite | tự xây | restic on-prem = offsite cho GCP | B giải luôn bài toán backup |
| Network/egress | ISP business | ~0 (WireGuard) | |
| Maintenance | cao — phần cứng | thấp | |
| Operations labor | **≥1 người 24/7-oncall** | ~0 gia tăng | yếu tố quyết định |
| 3-year TCO | ~120–200tr + rủi ro | ~150–170tr | |
| 5-year TCO | ~160–280tr + rủi ro | ~245–270tr | |

## 5. Kịch bản growth

| Scenario | Hybrid cost path |
|---|---|
| 100→1.000 shops | GCP +$20–40 (nâng shop-a, +disk); on-prem không đổi |
| 10.000 shops | GCP +$80–150 (backplane, replica, bigger PG); on-prem backup volume +disk |
| Cell phase (cell doc) | ~$500–800 GCP — Private Cloud vẫn chỉ là backup/dev; cell cần elastic provision → on-prem không hợp vai trò cell |

**Độ tin cậy số liệu:** THẤP-TRUNG (chưa billing thật, chưa báo giá) — mọi con số phải re-validate trước khi PO ký ADR. Kết luận định hướng (B) **không phụ thuộc độ chính xác** vì quyết bởi ops-capability + HA, không bởi tiền. `[INF]`
