# PERFORMANCE_CAPACITY_PLAN.md

> Ngày: 2026-12-04 · Nguồn: machine types + DB size + cell doc §11 sizing · **Toàn bộ capacity dưới đây là ESTIMATE, không phải measured** (SRS §9 — chưa có load test)

## 1. Baseline đo được (VERIFIED)

| Metric | Giá trị | Ghi chú |
|---|---|---|
| PG data | **24 MB** | VanAnCoreHub — rất nhỏ, giai đoạn đầu |
| Metering ledger | **1.5 MB** SQLite | |
| Fleet | 8×e2-small + 1×e2-custom-2048 + 1×e2-micro | ~18 vCPU burst / 18GB RAM danh nghĩa |
| Disk pressure | gateway 96%, shop-a 92% | bottleneck NGAY là disk, không phải CPU/RAM `[VF]` |

## 2. Workload profile estimate `[ASM]` — cần load test để confirm

| Mốc (SRS §9) | Tenants | Orders/ngày (est. 5% active × 10 orders) | Peak order/s | Ý nghĩa |
|---|---|---|---|---|
| Hiện tại | ~một tỉnh pilot | nhỏ | <1/s | Fleet dư sức; nút thắt là disk + ops, không phải compute |
| 100 shops | 100 | ~50–500 | <0.5/s | Hiện tại đủ |
| 1.000 shops | 1.000 | ~5.000 | ~2/s peak ×5 | PG 15 vẫn nhàn; nâng shop-a lên e2-small+ |
| 10.000 shops | 10.000 | ~50.000 | ~15/s peak | 1 PG primary vẫn đủ; cần Redis backplane + SignalR replica |
| 4M tenants (cell doc §11) | 4M | ~2M | ~250/s | → cell architecture (doc riêng) |

## 3. Bottleneck hiện tại và dự kiến

| Bottleneck | Khi nào đụng | Giải pháp |
|---|---|---|
| **Disk đầy** (gateway 96%, shop-a 92%) | **ĐÃ ĐỤNG** | Resize PD 10→30GB (online, không downtime) + dọn lab containers/images |
| e2-micro RAM (1GB) ShopERP | Khi tenant/concurrent Blazor circuits tăng | Nâng e2-small — chí phí ~+$13/tháng |
| SignalR connections | >vài nghìn concurrent kitchen/POS | Redis backplane (net-new — cell doc v1.7) |
| PG write | >>100 tps sustained — xa hiện tại | Partition orders, read replica |
| NATS single node | Federation/cell phase | TLS+auth+cluster (cell doc §5.1) |
| TURN bandwidth | Voice concurrent >~20 sessions | Meter + coturn scale hoặc managed TURN |
| Backup window | DB lớn >10GB | restic incremental — hiện tại 24MB trivial |

## 4. Capacity thresholds cần alert

| Metric | Warning | Critical | Hành động |
|---|---|---|---|
| Disk % | >80 | >90 | resize/dọn — **đang ở critical** |
| PG conn | >200/300 | >280 | pool review |
| NATS lag pending | >50K | >500K | cell doc §13.3 alert |
| SignalR conn/VPS | >5K | >10K | backplane + replica |
| Snapshot age | >36h | >72h | backup broken |

## 5. Load test plan (để biến estimate → measured)

1. `k6`/`locust` script: browse storefront → chat → checkout (order create) — chạy trên staging/private cloud, KHÔNG prod
2. Đo: gateway RPS, PG conn/latency, NATS throughput, SignalR conn
3. Output feed vào cell doc §11 sizing + TCO growth scenario

## 6. Phân biệt capacity loại nào (SRS §9.2)

- **Application:** fleet CPU/RAM — dư, trừ shop-a e2-micro
- **Database:** 24MB — trivial; capacity = ops (backup/migration) chứ không size
- **Network:** VPC internal free; public egress chưa đo `[OQ: billing egress]`
- **Đội ngũ:** **bottleneck thật** — 1 người vận hành; mọi thiết kế phải giảm ops burden, không tăng `[INF]`
