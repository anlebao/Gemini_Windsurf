# PRIVATE_CLOUD_ARCHITECTURE.md — Phương án A

> Ngày: 2026-12-04 · Đánh giá Option A theo SRS §4.1 · Kết luận sớm: **KHÔNG khuyến nghị làm production** ở quy mô/team hiện tại — phù hợp vai trò dev/staging/backup/DR

## 1. Phân tích workload → Private Cloud

Workload hiện tại (từ audit): PG 24MB, metering SQLite 1.5MB, ~10 service container, team vận hành rất nhỏ. `[VF]`

| Workload | Có thể on-prem? | Đánh giá |
|---|---|---|
| KhachLink/Directory (static+SSR) | Kỹ thuật được | ❌ Public ingress qua ISP nhà — CGNAT/SLA/IP động rủi ro (SRS §8) |
| Gateway + PG | Kỹ thuật được | ❌ Public API + source of truth — 1 host = SPOF không chấp nhận được; PG sang on-prem kéo latency + DR phức tạp |
| ShopERP | Được | ⚠️ Edge-like, nhưng phụ thuộc NATS/PG gateway — nếu ở on-prem cần VPN ổn định |
| Metering (ledger) | ✅ ứng viên tốt | Low-QPS, fail-open callers — chịu được on-prem; **phù hợp residency VN** (cell doc §16.7) |
| Accounting DB | ✅ ứng viên tốt nhất | Low-QPS, legal data (residency ưu tiên VN), async posting machinery sẵn — **đúng định hướng cell doc §16.9/C6** |
| TenantAI | Được | ⚠️ PG+pgvector — OK on-prem; gọi Gemini vẫn qua internet |
| Voice/TURN | ❌ | Latency + UDP relay + public IP ổn định — ISP nhà không đảm bảo |
| Livestream | ❌ | RTMP/HLS cần băng thông + public edge |
| Backup repository / DR standby | ✅✅ vai trò tự nhiên | Immutable copy + restore drills — on-prem rẻ hơn cloud storage |
| Dev/staging/CI runner | ✅✅ | Đúng đề xuất SRS Option B |

## 2. Sizing Option A (nếu vẫn muốn production on-prem)

Để đạt tương đương GCP hiện tại + HA tối thiểu (SRS đòi RPO≤5ph/RTO≤1h cho PG):

| Hạng mục | Tối thiểu chấp nhận được | Lý do |
|---|---|---|
| Hosts | **≥2 vật lý** (tốt hơn 3) | 1 host = SPOF tuyệt đối — SRS cấm coi là production-ready |
| Proxmox cluster | 2 node + qdevice (hoặc 3 node) | quorum cho failover |
| CPU/RAM per host | 8C/64GB ECC | gom 10 VPS × 2GB + headroom |
| Storage | 2×NVMe mirror per host + NAS/backup server riêng | RAID ≠ backup |
| Network | 2 ISP hoặc 1 ISP + 4G failover; static IP hoặc tunnel | SRS §8 |
| Power | UPS + (ideal) dual PSU | |
| Remote mgmt | IPMI/iDRAC | không có = vận hành mù khi OS chết |
| Địa điểm | Văn phòng có kiểm soát truy cập | physical security |

**Ước tính CAPEX: ~60–120 triệu VND** cho cấu hình 2-host tử tế (chưa gồm colocation). `[ASM — cần báo giá thật]`

## 3. SPOF Option A không thể giải với 1 host

- Host, PSU, disk controller, NIC, switch, router, ISP, điện, cooling, truy cập vật lý — SRS §4.1 đã liệt kê; **tất cả đều đúng và không loại trừ được bằng 1 máy**
- Restore drill phải có người làm — team hiện tại chưa có evidence từng restore `[OQ: ai vận hành 24/7?]`

## 4. Kết luận Option A

- **Production toàn bộ on-prem: KHÔNG khuyến nghị** — để đạt HA tương đương cần ≥2 host + ops maturity hiện chưa chứng minh được; lợi ích chi phí không đủ bù rủi ro tại quy mô hiện tại (~$150/tháng GCP). `[INF]`
- **Private Cloud CÓ giá trị** ở vai trò: ① backup/immutable repository + DR standby, ② dev/staging, ③ candidate host cho **accounting-VN + metering** (residency VN, low-QPS, async-tolerant) — xem `HYBRID_CLOUD_ARCHITECTURE.md`. `[Recommendation]`
