# ARCHITECTURE_DECISION_RECORD.md

> Ngày: 2026-12-04 · Trạng thái: **PROPOSAL — chờ chủ dự án phê duyệt** · Tổng hợp toàn bộ Phase 0 audit

## 1. Executive Summary

**Khuyến nghị: Phương án B — Hybrid Cloud.** GCP giữ toàn bộ production (đúng định hướng hiện tại và cell doc §16.7); Private Cloud (nếu mua) đóng vai trò **backup repository + restore-drill + dev/staging + DR cold standby**, và là candidate host cho accounting-VN ở Phase 4. Không đề xuất dời production workload nào sang Private Cloud ở thời điểm này. Đồng thời: **rủi ro lớn nhất hiện tại không phải "ở đâu" mà là backup/ops hygiene** — Phase 0.5 cần làm ngay độc lập quyết định.

## 2. Current State (tóm tắt evidence)

- 9 VPS RUNNING + 1 terminated trên `vanan-prod` (asia-southeast1 a/b/c); stack Docker Compose thuần, **zero managed-service lock-in** `[VF]`
- PG 15.20 container trên gateway, DB 24MB, `archive_mode=off` → **không PITR** `[VF]`
- Backup = disk snapshot ~14d trên **4/10 disk**; metering/accounting/ai/voice/live/atrs **0 bảo vệ** `[VF]`
- vanan-gateway = mega-SPOF + disk 96% + lab containers trên prod `[VF]`
- Security: SSH/RDP world-open default rules; NATS no auth; PG internal-only ✓ `[VF]`

## 3. Option A Assessment (Private Cloud production)

**Điểm mạnh:** kiểm soát tuyệt đối, residency VN tự nhiên, không egress fee, stack Compose portable sẵn.
**Điểm yếu:** để đạt HA tối thiểu cần ≥2 host (~70–120tr CAPEX) + ISP business + UPS + người vận hành 24/7 — **chưa có bằng chứng team đủ năng lực vận hành**; 1 host = SPOF không chấp nhận được cho production (SRS §4.1); WAN/CGNAT/SLA chưa verify (SRS §8).
**Rủi ro:** R11, R12, R16 — labor là bottleneck.
**Chi phí:** 3yr TCO ~120–200tr chưa gồm labor vs GCP ~135–150tr — **không rẻ hơn đáng kể** khi đã tính HA. `[ASM]`

## 4. Option B Assessment (Hybrid)

**Điểm mạnh:** giữ HA/edge/public-IP của GCP cho prod; on-prem giải đúng 3 vấn đề audit phát hiện — backup offsite+immutable, restore drill, dev/staging rẻ; mở đường cho accounting-VN residency; rủi ro WAN không chạm prod vì rule "không sync-dependency qua WAN".
**Điểm yếu:** +1 môi trường phải vận hành; CAPEX nhỏ (~12–18tr); drift risk (R14).
**Rủi ro:** kiểm soát được nếu giới hạn vai trò on-prem (R11 rule).
**Chi phí:** +15–20tr một lần trên nền GCP hiện tại.

## 5. Recommended Target Architecture

```
GCP vanan-prod (PRODUCTION — giữ nguyên, fix hygiene P0.5)
  ├─ vanan-gateway (PG+NATS+Redis+GW) ← resize disk, dọn lab
  ├─ vanan-accounting (T3) ← bật backup
  ├─ service VPSs…
  └─ pg_dump/sqlite .backup ──restic──▶
                     │ WireGuard
                     ▼
PRIVATE CLOUD (1 mini host — DEV/STAGING + BACKUP + DRILL + DR-cold)
  ├─ restic repo (append-only, immutable, delete-right tách)
  ├─ Proxmox VMs: staging mirror + CI runner
  ├─ restore-drill hàng tháng (isolated)
  └─ (Phase 4) candidate: accounting-VN PG
```

## 6. Service Placement Matrix → xem `HYBRID_CLOUD_ARCHITECTURE.md` §1

## 7. PostgreSQL Decision

- PG source-of-truth **giữ GCP cùng site với Gateway** (sync path, không qua WAN)
- Bật `archive_mode` + WAL archive + pg_dump daily + restic offsite → đạt PITR
- Accounting PG: Track A T3 đã có `vanan-accounting` (GCP) — Phase 4 cân nhắc VPS VN/on-prem theo residency cost-check (cell doc §16.7: ưu tiên VN **nếu cost hợp lý**, không hard-block)
- KHÔNG sync-replication qua WAN

## 8. Security & Operations Model

- Controls P0.5: đóng default SSH/RDP, NATS auth, verify `vanan_admin` role, dọn lab
- On-prem: WireGuard single-ingress, Proxmox MFA, backup delete-right tách
- Ops owner: **[OQ — PO chỉ định]**; nếu không có người → on-prem chỉ vai trò backup-only, thậm chí bỏ

## 9. TCO → xem `INFRASTRUCTURE_COST_MODEL.md` (estimate, cần billing export)

## 10. Roadmap → xem `MIGRATION_ROADMAP.md` (P0.5 hygiene → P1 lab → P2 backup/DR → P3 dev/staging → P4 accounting-VN candidate)

## 11. Trả lời 12 câu hỏi SRS §17

| # | Trả lời ngắn |
|---|---|
| 1 | Cần Proxmox Private Cloud **ngay không?** — Không cho production; CÓ GIÁ TRỊ cho backup/DR/dev ngay |
| 2 | Option A SPOF không chấp nhận được? — Có: 1 host. Tối thiểu 2 host + ops 24/7 cho prod |
| 3 | Hybrid: GCP = tất cả prod; on-prem = backup/dev/staging/DR + candidate accounting |
| 4 | PG ở đâu? — GCP cùng site Gateway; accounting PG là candidate duy nhất cho VN/on-prem (Phase 4) |
| 5 | Backup PG hiện tại đạt PITR? — **KHÔNG** (archive off, chỉ crash-consistent snapshot) |
| 6 | GCP/on-prem sập thì sao? — Prod chịu được mất on-prem hoàn toàn; mất GCP → restore từ on-prem (RTO giờ, chưa drill) |
| 7 | Private Cloud mất điện/mạng → prod có ảnh hưởng? — **KHÔNG** (design rule) |
| 8 | Chống ransomware? — restic append-only + immutable + quyền xóa tách (P2) |
| 9 | TCO 3/5 năm? — xem §9 doc + bảng TCO (estimate, chờ billing) |
| 10 | Team đủ năng lực? — **Chưa chứng minh** (R16) — thiết kế B giảm yêu cầu ops tối đa |
| 11 | Lock-in GCP? — **Thấp** — Compose thuần, không managed service; migrate effort nhỏ `[VF]` |
| 12 | Khuyến nghị đổi khi nào? — ① billing thật >> estimate ② có người vận hành FT ③ residency thành hard-block ④ scale đến mức on-prem rẻ hơn rõ rệt |

## 12. Rejected Alternatives

| Phương án | Vì sao loại |
|---|---|
| A — Private Cloud production | SPOF + labor + TCO không rẻ hơn + WAN chưa verify |
| All-in GCP managed (Cloud SQL/GKE) | Cost/ops tăng, lock-in tăng — không cần ở quy mô hiện tại |
| Active-active GCP↔on-prem | Split-brain + độ phức tạp vượt team |
| Multi-cell ngay (cell doc P1+) | Chưa tới trigger (tỉnh thứ 2) — đúng roadmap cell doc |

## 13. Open Decisions cho chủ dự án

1. Approve Option B + Phase 0.5 ngay?
2. Ai là ops owner cho Private Cloud (R16)?
3. Ngân sách ~15tr cho mini host lab/backup — duyệt hay thuê VPS VN nhỏ thay thế?
4. Cung cấp billing export để verify TCO (OQ)
5. Xóa terminated VM `vanan-khachlink-20260815` + snapshot job?
6. Accounting-VN: ưu tiên VPS VN thuê hay chờ Private Cloud (Phase 4)?

---
**Quyết định cuối cùng thuộc về chủ dự án Vạn An.**
