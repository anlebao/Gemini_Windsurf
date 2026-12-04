# RISK_REGISTER.md

> Ngày: 2026-12-04 · Likelihood/Impact: L/M/H · Severity = L×I

| ID | Risk | L | I | Severity | Detection | Mitigation | Owner | Residual |
|---|---|---|---|---|---|---|---|---|
| R1 | vanan-gateway disk đầy (96%) → PG/Docker crash | **H** | **H** | 🔴 Critical | df alert, container OOM | Resize PD + dọn lab (P0.5-1/2) | Devin/PO | Sau resize: Low |
| R2 | Mất vanan-gateway = mất API+PG+NATS+Redis | M | **H** | 🔴 | uptime check | Snapshot + restic + runbook recreate (P0.5/P2) | PO | Medium — SPOF còn đó, chỉ giảm data-loss |
| R3 | Metering ledger mất (no snapshot) | M | **H** | 🔴 | — | Bật snapshot + restic NGAY (P0.5-3) | Devin | Low |
| R4 | Accounting PG mất (no snapshot, VPS mới) | M | **H** | 🔴 | — | Như R3 | Devin | Low |
| R5 | Backup không restore được (chưa từng test) | **H** | **H** | 🔴 | drill | Restore drill hàng tháng (P2) | PO→Devin | Medium→Low sau drill |
| R6 | Snapshot ≠ DB-consistent cho PG under load | M | M | 🟡 | corruption khi restore | pg_dump/WAL thay vì chỉ snapshot (P0.5-4) | Devin | Low |
| R7 | SSH/RDP world-open → brute force | M | M | 🟡 | auth log | Disable default rules (P0.5-5) | Devin | Low |
| R8 | NATS no auth → lateral movement trong VPC | L | H | 🟡 | — | TLS+accounts (cell doc §5.1) | Devin | Medium |
| R9 | vanan_admin có thể là superuser app dùng | ? | M | 🟡 | `\du` audit | Tách role per-service | OQ→Devin | ? |
| R10 | Ephemeral IP đổi khi VPS stop → DNS sai | L | M | 🟡 | monitor | Reserve static IP cho metering/ai/voice/live | PO | Low |
| R11 | Private Cloud: 1 host = SPOF nếu lỡ giao production | M | H | 🟡→🔴 nếu vi phạm | — | **Design rule: on-prem chỉ backup/dev/DR/candidate — không prod** | Governance | Low nếu giữ rule |
| R12 | ISP/power tại on-prem mất → backup target chết | M | L | 🟢 | backup-age alert | Prod không phụ thuộc (đúng design B) | — | Low |
| R13 | WireGuard/split-brain nếu ai đó config 2 writers | L | H | 🟡 | — | Không sync-replicate qua WAN; single-writer giữ GCP | Design | Low |
| R14 | Drift config giữa GCP và staging on-prem | M | M | 🟡 | deploy parity check | Same compose + env bundle; CI deploy cả 2 | Devin | Medium |
| R15 | Lab/prod lẫn trên gateway (đã phát hiện) | — | M | 🟡 | docker ps audit | Dọn lab (P0.5-2) | Devin | Low |
| R16 | Ops labor: không ai oncall cho private infra | **H** | M | 🟡 | — | Giới hạn vai trò on-prem; giảm scope nếu thiếu người | **PO quyết** | High nếu không có người |
| R17 | GCP cost growth/egress chưa đo | ? | M | 🟡 | billing export | Lấy billing export (OQ) | PO | ? |
| R18 | Terminated VM + snapshot job rác | — | L | 🟢 | inventory | Dọn (P0.5-6) | Devin | 0 |
| R19 | Ransomware xóa cả prod + snapshot cùng project | L | **H** | 🟡 | — | Immutable restic on-prem + delete-right tách (P2) | PO | Low sau P2 |
| R20 | Cell doc §16.7 residency: accounting cần VN | — | M | 🟢 | — | Phase 4 candidate host (reconciliation C6) | PO | — |
