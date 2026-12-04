# BACKUP_DR_STRATEGY.md

> Ngày: 2026-12-04 · Nguồn: snapshot inventory + SSH PG verify + repo scan · Trạng thái: hiện trạng THẤT BẠI so với chuẩn SRS §7 — đây là finding lớn nhất của audit

## 1. Hiện trạng vs chuẩn 3-2-1-1-0

| Chuẩn | Hiện trạng | Đạt? |
|---|---|---|
| 3 bản sao | Prod + snapshot (cùng project) = 2 | ❌ |
| 2 loại media | Chỉ PD snapshot | ❌ |
| 1 offsite | ❌ (cùng project, cùng region) | ❌ |
| 1 offline/immutable | ❌ | ❌ |
| 0 lỗi (verify) | Không có restore test evidence | ❌ |
| DB-aware backup | Không pg_dump/WAL archive (`archive_mode=off`) | ❌ |
| Coverage | 4/10 disk có snapshot; **metering/accounting/ai/voice/live/atrs = 0** | ❌ |

**RPO/RTO hiện tại (đo được, không phải mục tiêu):** RPO ≤24h cho 4 disk có snapshot; RPO = ∞ cho 6 disk còn lại; RTO = `Unknown` (chưa restore test). `[VF]`

## 2. Chiến lược đề xuất

### Tier 1 — DB-aware backup (GCP-side, làm NGAY — không phụ thuộc quyết định private cloud)

| Data | Mechanism | Tần suất | Retention |
|---|---|---|---|
| PG `VanAnCoreHub` | `pg_dump` custom-format qua cron trên gateway + `pg_dumpall --globals` | Daily 02:00 | 14 ngày local |
| PG accounting | `pg_dump` (khi T3 cutover) | Daily | 14d |
| Metering SQLite | `sqlite3 .backup` (online-safe) + copy | Daily | 14d |
| ShopERP SQLite | `.backup` + `keys/` tar | Daily | 14d |
| NATS JetStream | volume tar (nội dung durable events) | Daily | 7d |
| WAL archive | Bật `archive_mode=on` → WAL-G/pgBackRest → GCS bucket hoặc NFS | continuous | → PITR 7 ngày |

### Tier 2 — Offsite/immutable (Private Cloud đóng vai trò ở đây)

```
GCP VPS ──pg_dump/WAL──▶ local /backup ──rsync/restic qua WireGuard──▶
  Private Cloud repo (restic repo, retention GFS: 7d/4w/12m)
       └─ immutable: append-only user hoặc object-lock tương đương
       └─ quyền DELETE tách khỏi quyền prod (SRS §7.2)
```

- `restic` (encrypted, dedupe, incremental) là engine đề xuất — 1 binary, chạy được cả 2 phía `[Recommendation]`
- Immutable: backup user chỉ append (restic REST server `--append-only`) — chống ransomware xóa cả backup `[Recommendation]`

### Tier 3 — DR

| Scenario | Recovery | RPO đạt | RTO ước |
|---|---|---|---|
| Mất 1 VPS (non-gateway) | Recreate từ compose+env bundle (GH secrets) + restore volume từ snapshot/restic | ≤24h→≤15ph khi có WAL | ~1–2h manual |
| Mất vanan-gateway | Provision VPS mới → restore PG từ restic → compose up → DNS trỏ | ≤15ph (với WAL) | ~2–4h manual — **cần drill** |
| Ransomware/mất cả project | Restore từ on-prem restic repo (immutable) | ≤24h | ~4–8h — chưa từng test |
| Mất Private Cloud | Chỉ mất backup target; prod không ảnh hưởng; rebuild repo | — | — |

### Restore drills (SRS §7.6)

- Backup job: log + alert khi fail (healthchecks.io hoặc Seq alert)
- Restore sample: **hàng tháng** — `pg_restore` vào container test trên Private Cloud, verify row counts + app boot
- Full DR exercise: **hàng quý** — mô phỏng mất gateway VPS
- Ghi lại: thời gian thực, RPO/RTO đo được, action items → cập nhật runbook

## 3. Không cam kết RPO/RTO SRS mục tiêu (§7.4) cho tới khi drill

SRS đặt mục tiêu RPO≤5ph/RTO≤1h cho PG — **chỉ đạt được với WAL archiving + streaming standby hoặc restic-WAL**; với 24MB DB hiện tại là khả thi rẻ, nhưng PHẢI chứng minh bằng drill trước khi ghi là "đạt". `[Recommendation — đúng tinh thần SRS §2.2: không cam kết khi chưa chứng minh]`

## 4. Việc làm ngay tuần này (độc lập Option A/B)

1. Cron `pg_dump` + `sqlite3 .backup` → volume `/backup` trên mỗi VPS stateful
2. Bật snapshot schedule cho 6 disk còn thiếu (stopgap chờ restic)
3. Script + cron chạy xong → report vào file log + Seq
4. PO quyết: thuê 1 VPS nhỏ VN (hoặc private cloud) làm restic target — C6
