# GCP_INFRASTRUCTURE_AUDIT.md

> Ngày: 2026-12-04 · Nguồn: `gcloud` read-only (account `lebaoan81@gmail.com`, project `vanan-prod`) + SSH spot-check · Toàn bộ output gcloud đã verify tại phiên

## 1. Compute instances (VERIFIED)

| Name | Zone | Machine | Status | External IP | Internal IP | Disk |
|---|---|---|---|---|---|---|
| vanan-gateway | asia-southeast1-a | e2-custom-medium-2048 | RUNNING | 136.85.94.119 (static) | 10.148.0.2 | 10GB pd-std — **96% full** |
| vanan-accounting | asia-southeast1-a | e2-small | RUNNING | — (IAP only) | 10.148.0.11 | 30GB pd-balanced — 11% |
| vanan-shop-a | asia-southeast1-b | **e2-micro** | RUNNING | 34.177.89.248 (static) | 10.148.0.3 | 10GB pd-balanced — **92%** |
| vanan-metering | asia-southeast1-b | e2-small | RUNNING | 34.21.219.211 (ephemeral) | 10.148.0.6 | 20GB pd-std — 30% |
| vanan-ai | asia-southeast1-b | e2-small | RUNNING | 34.21.228.114 (ephemeral) | 10.148.0.7 | 20GB pd-std |
| vanan-voice | asia-southeast1-b | e2-small | RUNNING | 34.87.116.62 (ephemeral) | 10.148.0.8 | 20GB pd-std |
| vanan-atrs | asia-southeast1-b | e2-small | RUNNING | 34.126.90.228 (ephemeral) | 10.148.0.9 | 10GB pd-std |
| vanan-live | asia-southeast1-b | e2-small | RUNNING | 34.142.181.60 (ephemeral) | 10.148.0.10 | 20GB pd-std |
| vanan-khachlink | asia-southeast1-c | e2-small | RUNNING | 136.85.111.51 (static) | 10.148.0.4 | 10GB pd-balanced |
| vanan-khachlink-20260815 | asia-southeast1-c | e2-small | **TERMINATED** | — | 10.148.0.5 | 10GB pd-balanced |

Nhận xét: 8/9 VPS cùng loại e2-small (2GB) — đồng nhất dễ nhân bản nhưng mỏng. `vanan-shop-a` chỉ **e2-micro** (1GB). `[VF]`

## 2. Snapshots & backup (VERIFIED — điểm yếu lớn nhất)

| Disk | Daily snapshot? | Retention quan sát | DB-aware? | Offsite? |
|---|---|---|---|---|
| vanan-gateway | ✅ (14 bản gần nhất 11-20→12-03) | ~14 ngày | ❌ crash-consistent | ❌ cùng project |
| vanan-shop-a | ✅ 14 | ~14 ngày | ❌ | ❌ |
| vanan-khachlink | ✅ 14 | ~14 ngày | ❌ | ❌ |
| vanan-khachlink-202 (terminated) | ✅ 14 — **vẫn chạy cho disk đã detached** | ~14 ngày | — | ❌ |
| metering · accounting · ai · voice · live · atrs | **❌ KHÔNG CÓ** | — | — | — |

- Snapshot schedule tồn tại (tên pattern `*-daily-*-u7kgwev9` chu kỳ 24h) nhưng chỉ gắn 4 resource policy → **6 workload stateful không có bảo vệ nào**. `[VF]`
- Snapshot = crash-consistent disk copy, không phải backup database-aware; restore test chưa có bằng chứng. `[VF]`

## 3. PostgreSQL audit (VERIFIED — SRS yêu cầu đặc biệt)

| Câu hỏi SRS | Trả lời | Evidence |
|---|---|---|
| Chạy đâu? | **Container `postgres:15-alpine` trên vanan-gateway** (`vanan-postgres-1`), volume `postgres_data`; PG thứ 2 `vanan-accounting-postgres` trên vanan-accounting (mới, T3) | docker ps |
| Version | PostgreSQL **15.20** Alpine | `SELECT version()` |
| Data size | `VanAnCoreHub` = **24 MB** | `pg_database_size` |
| WAL/archive | `wal_level=replica`, **`archive_mode=off`** → KHÔNG có WAL archive | `SHOW` |
| PITR | **KHÔNG** — không thể point-in-time với archive off + chỉ snapshot | suy ra |
| Backup | Disk snapshot daily (gateway only), ~14d, cùng project, **0 pg_dump/script trong repo** | snapshots list + repo scan |
| Restore test | `Unknown / Not verified` — không tìm thấy evidence | — |
| Internet access | **KHÔNG** — firewall `allow-postgres-internal` chỉ `10.128.0.0/9` tcp:5432 ✓ tốt | firewall rule |
| Owner/clients | `vanan_admin` (superuser? unverified); clients: gateway, shoperp-a | compose env |
| RPO/RTO hiện tại | **Chỉ là giả định** — snapshot daily ⇒ RPO ≤24h lý thuyết, restore test chưa chứng minh RTO | — |

## 4. Network & firewall (VERIFIED)

| Rule | Src | Allow | Đánh giá |
|---|---|---|---|
| allow-postgres-internal | 10.128.0.0/9 | tcp:5432 | ✅ đúng |
| allow-nats-internal | tag `shop-erp` → tag `http-server` | tcp:4222 | ✅ tag-gated (nhưng NATS no auth — ai có tag shop-erp đều pub được) |
| allow-gateway-to-khachlink | tag `http-server` → `vanan-khachlink` | tcp:80,5341 | ✅ |
| allow-iap-ssh | 35.235.240.0/20 (IAP) | tcp:22 | ✅ |
| allow-ssh-admin / allow-nats-monitor-admin | 1 IPv6 cụ thể | tcp:22 / 8222 | ✅ scoped |
| **default-allow-ssh** | **0.0.0.0/0** | **tcp:22** | ⚠️ world-open |
| **default-allow-rdp** | **0.0.0.0/0** | **tcp:3389** | ⚠️ vô dụng + world-open |
| default-allow-internal | 10.128.0.0/9 | all | OK (VPC) |
| allow-atrs-5080 | 0.0.0.0/0 | tcp:5080 | ⚠️ cần review — ATRS public? |
| allow-voice-* | 0.0.0.0/0 | 5070, 3478, 5349, udp 49152-65535 | cần thiết cho WebRTC |
| allow-livestream-rtmp/web | 0.0.0.0/0 | 1935, 80, 443 | cần thiết cho ingest/HLS |

- Networks: `default` + `vanan-prod` VPC. Static IP chỉ 3 (gateway/khachlink/shop-a) — còn lại ephemeral (đổi IP khi stop/start → DNS rủi ro). `[VF]`
- Không LB managed, không Cloud SQL, không GCS trong phạm vi audit. `[VF]`

## 5. Chi phí

`Unknown / Not verified` — chưa có billing export. Ước lượng danh nghĩa (INF): 8×e2-small + 1×e2-custom-2048 + 1×e2-micro + ~150GB disk + 3 static IP + egress → **~$120–180/tháng** ở asia-southeast1 (cần billing để confirm — OQ).

## 6. Phát hiện cần hành động ngay (không chờ quyết định kiến trúc)

1. ~~**vanan-gateway disk 96%**~~ — **RESOLVED 2026-12-04**: gỡ 5 lab containers + prune 1.98GB images + 944MB build cache → resize PD 10→30GB online (sgdisk+resize2fs, no reboot) → **19%**; cleanup script += `builder prune`, threshold 80→70 `[VF]`
2. **Bật snapshot schedule cho metering + accounting** (2 ledger quan trọng nhất đang 0 backup) `[VF]`
3. **Xóa/disable default-allow-ssh + default-allow-rdp** (SSH qua IAP/admin-IP đã có rule riêng) `[VF]`
4. ~~**Dọn lab containers + squid-temp** khỏi prod gateway~~ — **DONE 2026-12-04** (lab-edge, lab-rtsp-src, lab-snap, lab-mediamtx, squid-temp removed) `[VF]`
5. Xem xét xóa disk/VM terminated `vanan-khachlink-20260815` + snapshot job của nó `[VF]`
