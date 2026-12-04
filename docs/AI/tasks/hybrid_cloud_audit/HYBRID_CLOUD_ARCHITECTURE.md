# HYBRID_CLOUD_ARCHITECTURE.md — Phương án B

> Ngày: 2026-12-04 · Đánh giá Option B theo SRS §4.2 · Kết luận sớm: **KHUYẾN NGHỊ** — GCP giữ production, Private Cloud = dev/staging + backup/DR + candidate host accounting-VN

## 1. Service Placement Matrix (SRS §5)

| Service | Stateful? | Latency | Availability | GCP | Private Cloud | Lý do |
|---|---|---|---|---|---|---|
| Gateway | No (app) | High | Critical | ✅ **Production** | DR standby (cold) | Public ingress + source of truth |
| PG `VanAnCoreHub` | **Yes** | High | Critical | ✅ Primary | ⚠️ Async replica/backup target (không standby sync — WAN) | Sync qua WAN = rủi ro; backup/receive-WAL ok |
| PG Accounting | **Yes** | Medium | High | (đang ở GCP `vanan-accounting`) | ✅ **Candidate host VN** | Residency ưu tiên VN (cell doc §16.7) + low-QPS + async posting sẵn |
| Metering | Yes (SQLite) | Low | Medium (fail-open) | Giữ GCP | ✅ Candidate VN | Ledger append-only, ingest async được |
| ShopERP | Yes (SQLite) | Medium | High (tenant) | ✅ Production | DR | Edge VPS theo tenant — giữ cloud gần users |
| KhachLink | No | High | High | ✅ | CDN/static mirror | Public ingress |
| Directory | No | High | High | ✅ | — | SSR public |
| TenantAI | Yes | Medium | Medium | ✅ | Có thể | PG+pgvector portable; fail-open |
| Voice/TURN | Yes (nhẹ) | **Very High** | Medium | ✅ | ❌ | UDP relay + public IP ổn định bắt buộc |
| ATRS | ? | Low | Low | ✅ | Có thể | Op hiếm |
| Livestream | No | Medium | Medium | ✅ | ❌ | RTMP ingest + HLS edge bandwidth |
| **Dev/Staging/CI runner** | — | — | — | ❌ (đắt, dư) | ✅✅ | Tách hẳn prod, rẻ |
| **Backup repo / restore-drill / DR cold standby** | — | — | — | secondary | ✅✅ | 3-2-1-1-0: offsite+offline tier |
| Monitoring (external check) | — | — | — | cả hai | ✅ | Alert path độc lập (SRS §11) |

## 2. Connectivity design (SRS §4.2 yêu cầu)

| Vấn đề | Đề xuất | Ghi chú |
|---|---|---|
| Tunnel | **WireGuard** (site-to-site, 1 peer GCP-VPS ↔ Private Cloud) | Nhẹ hơn IPsec, easy audit; VPS GCP làm hub |
| Subnet | `10.148.0.0/20` (GCP) ↔ `192.168.100.0/24` (on-prem) — **không overlap** | Verify trước khi deploy |
| DNS | Zone nội bộ `*.vanan.internal` phân giải qua tunnel | |
| TLS/mTLS | TLS qua tunnel cũng bắt buộc (defense in depth); cert per service | đúng hướng NATS security §5.1 cell doc |
| Firewall | On-prem chỉ expose WireGuard UDP port; mọi service qua tunnel | |
| VPN down | Mọi sync-dependency qua tunnel phải là **fail-open/async** (metering ingest, backup pull) — KHÔNG đặt sync-dependency trên WAN | Dependency map §4 |

**Rule cứng:** traffic nào sync-blocking (PG write path của Gateway) TUYỆT ĐỐI không đi qua WAN → PG source-of-truth giữ cùng site với Gateway. `[Recommendation]`

## 3. Vai trò Private Cloud — đặt tên chính xác

1. `backup-repository` — nhận pg_dump/WAL base backup + volume archives từ GCP (immutable share, quyền xóa tách biệt)
2. `restore-drill` host — restore test hàng tháng trên isolated network (SRS §7.6)
3. `dev/staging` — Proxmox VMs mirror compose, CI runner tự host
4. `cold-standby` — config/images sẵn sàng, manual promote
5. `candidate-accounting-vn` — host PG accounting (legal data VN) SAU KHI pass gates §14 SRS

## 4. Kịch bản failure

| Sự cố | Hành vi |
|---|---|
| Private Cloud mất điện/Internet | Production GCP **không ảnh hưởng** (đúng câu hỏi SRS §17.7) — chỉ mất backup target tạm thời + dev |
| GCP sập | Restore từ on-prem backup vào private cloud (RTO cao — hours, chấp nhận cho quy mô hiện tại) hoặc chờ GCP |
| VPN sập | Backup jobs retry; không đứt prod |
| On-prem trở thành prod dependency | **Cấm** theo design — mọi thứ on-prem phải là "có thể mất mà prod không chết" |

## 5. Anti-patterns đã tránh

- ❌ Không chạy active-active GCP↔on-prem (split-brain, team nhỏ)
- ❌ Không sync-replicate PG qua WAN
- ❌ Không coi 1 host on-prem là "cloud region tương đương" (đúng cảnh báo SRS §4.2)
- ❌ Không kéo TURN/livestream về ISP nhà
