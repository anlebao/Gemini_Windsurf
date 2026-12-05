# MIGRATION_ROADMAP.md

> Ngày: 2026-12-04 · Lộ trình đề xuất theo SRS §14 — **chưa phê duyệt**; mỗi phase có gate + điều kiện dừng/rollback

## Phase 0 — Audit ✅ (đợt này)

- Codebase audit ✅ · GCP inventory ✅ · PG verify ✅ · Dependency map ✅ · Option A/B ✅ · TCO/risk/ADR ✅ (docs này)
- **Gate P0:** PO review + approve ADR trước khi sang P1. Còn OQ: billing export, vanan_admin role, ATRS runtime, load test.

## Phase 0.5 — Ops hygiene NGAY (không phụ thuộc quyết định kiến trúc, ~1–2 ngày)

> Lý do tách: các finding là rủi ro đang chạy, không chờ ADR.

| # | Việc | Rollback | Trạng thái |
|---|---|---|---|
| 1 | Resize PD gateway 10→30GB + shop-a 10→20GB (online resize) | không rollback được — chi phí nhỏ, chấp nhận | ✅ DONE: gateway 96%→19% (12-04); shop-a 92%→45% (12-05) — cả hai sgdisk+resize2fs online, no reboot |
| 2 | Dọn lab containers + squid-temp + image prune trên gateway | containers lab có thể deploy lại | ✅ DONE 2026-12-04 (5 lab containers + ~2.9GB reclaimed; cleanup script += builder prune, threshold 70 — đã sync shop-a 12-05) |
| 3 | Gắn snapshot schedule cho 6 disk thiếu | gỡ schedule | ✅ DONE 2026-12-05: `default-schedule-1` gắn metering, accounting, ai, voice, live, atrs → 9/9 disk covered |
| 4 | Cron pg_dump + sqlite .backup → /backup volume | xóa cron | ✅ DONE 2026-12-05: `scripts/vps-backup.sh` → `/usr/local/bin/` + root cron 04:00 trên gateway/accounting/shop-a/metering; auto-detect PG via POSTGRES_* env + auto-scan sqlite volumes, retention 14d. Bonus: phát hiện `acc_backup.sh` đã chạy sẵn (accounting db → GCS daily+monthly) |
| 5 | Disable default-allow-ssh + default-allow-rdp | re-enable rule | ✅ DONE 2026-12-05 — SSH giờ chỉ IAP + admin-IP; xác nhận IAP tunnel hoạt động cho mọi VPS |
| 6 | Xóa/định danh terminated khachlink-202 + snapshot job | không — confirm trước với PO | ✅ DONE 2026-12-05 — VM + 14 snapshots deleted |
| **Gate P0.5: ✅ PASS 2026-12-05** — disk <85% mọi VPS (gateway 19%, shop-a 45%); mọi stateful VPS ≥1 backup path (snapshot + pg_dump/sqlite, accounting thêm GCS offsite); SSH/RDP world rules disabled |

## Phase 1 — Private Cloud Lab (sau approve)

- Dựng Proxmox trên mini host (~15tr) — KHÔNG chứa prod data
- WireGuard GCP↔lab, subnet 192.168.100.0/24
- Deploy staging compose mirror (clone compose + env giả)
- Chạy load test k6 → đo capacity thật (biến ASM → VF)
- **Gate P1:** staging deploy/rollback chạy được, restore drill #1 pass

## Phase 2 — Backup repository + restore drills (vai trò đầu tiên của Private Cloud)

- restic repo append-only trên lab host
- Cron: prod → restic → lab (pg_dump + sqlite + volumes + compose/env backup)
- Restore drill hàng tháng trên isolated VLAN
- **Gate P2:** 2 drill liên tiếp pass, RTO đo được, alert backup-age hoạt động

## Phase 3 — Dev/staging migration

- CI runner + staging envs chuyển sang lab → giảm/loại staging trên GCP nếu có
- **Gate P3:** CD vẫn green, không leak prod secret vào lab

## Phase 4 — Candidate: accounting-VN placement (chỉ nếu PO duyệt)

- Sau Track A T3 cutover hoàn tất + ổn định ≥1 tháng
- So VPS VN (~$6–12/tháng) vs host trên Private Cloud cho accounting PG
- Điều kiện bắt buộc: WireGuard ổn định ≥30 ngày, backup/restic trên host đó, runbook failover về GCP
- **Gate P4:** PO ký văn bản + drill failover pass

## Điều kiện DỪNG toàn chương trình

- Private Cloud không đạt uptime ISP/power cần thiết cho vai trò được giao → giữ vai trò backup-only hoặc bỏ
- Không có người vận hành → mọi workload production ở lại GCP
- Billing GCP thực tế >> estimate → mở lại phân tích với số thật

## Mối quan hệ với cell doc

- Roadmap này KHÔNG đụng cell timeline (cell doc P0–P4 độc lập)
- Cell data-plane giữ GCP theo §16.7; Private Cloud không làm cell host trừ khi pass WAN+provision gates (reconciliation C2/C5)
- Accounting-VN (Track A §16.9) là điểm giao duy nhất → Phase 4
