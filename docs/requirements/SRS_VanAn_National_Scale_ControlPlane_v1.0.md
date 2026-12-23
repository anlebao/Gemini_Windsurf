# SRS — VẠN AN NATIONAL-SCALE CONTROL PLANE v1.0

**Phiên bản:** 1.0 · **Trạng thái:** DRAFT — chờ chủ dự án review/approve. CHƯA implement.
**Ngày:** 2026-12-22 · **Thực hiện:** Devin
**Nguồn:** Code audit 2026-12-22 (Appendix A — verified facts) · `SRS_VanAn_MicroEdge_Cell_v3.0.md` (edge standard, kế thừa) · `SRS_VanAn_EdgeCell_Model_v1.0.md` (superseded)
**Policy:** LOCAL-ONLY doc (Doc Commit Policy 2026-12-01) — commit local, không push

---

## 1. Bối cảnh & mục tiêu

Triển khai toàn quốc: **~3.000 cụm phường/xã**, mỗi cụm 1–2 hợp tác xã quản lý 50–100 tenants, 1.000–2.000 buyers, 500–1.000 orders/ngày. Tổng quy mô:

| Chỉ số | Giá trị |
|---|---|
| Tenants | 150k–300k |
| Buyers | 3–6 triệu |
| Orders/ngày | 1,5–3 triệu |
| Peak order-insert (đã nhân write amplification ×4–8 [VF-1]) | **~1.000–2.000 row inserts/s** vào PG trung tâm |
| Buyer DAU (giả định 10%) [ASM] | 300–600k |
| store.visit metering events/ngày [VF-5] | 1–3 triệu (ngang hoặc hơn orders) |
| Chat buyer↔shop — IN SCOPE theo quyết định chủ dự án 2026-12-22 | volume ước tính 5–20× orders [ASM] |
| Livestream bán hàng — CORE FEATURE theo quyết định 2026-12-22 | xem §4.4 — workload media chi phối toàn bộ sizing |

Tầng edge (cell) đã được chuẩn hóa tại `SRS_VanAn_MicroEdge_Cell_v3.0.md` — SRS này **KHÔNG định nghĩa lại edge**, chỉ spec **control plane trung tâm** theo 3 phương án đầu tư + các thay đổi phần mềm bắt buộc mà audit phát hiện.

**Quyết định nghiệp vụ đã chốt (2026-12-22):**
1. Livestream bán hàng = **core feature** → media distribution là requirement bắt buộc của mọi phương án.
2. Buyer-shop chat = **trong scope vận hành quốc gia** → chat volume nằm trong sizing chính thức.

## 2. Định nghĩa

| Thuật ngữ | Nghĩa |
|---|---|
| Control plane (CP) | Toàn bộ dịch vụ trung tâm: Gateway fleet, PG cluster, NATS cluster, Redis, metering, media origin, observability |
| Edge cell | Micro-edge cell theo SRS v3.0 — box tại cụm, single-writer per cell |
| Write amplification | Số row DB ghi thêm per order ngoài bản thân order (items, status history, outbox, accounting entries, wallet, loyalty) — measured ×4–8 [VF-1] |
| Catch-up sync | Cơ chế edge pull lại events bị miss sau khi reconnect vượt cửa sổ resend 24h [VF-2] |
| Central catalog replica | Read-only projection của product catalog tại CP, phục vụ buyer browse không cần forward xuống edge [VF-4] |

## 3. Nguyên tắc bắt buộc

- Mọi claim kỹ thuật gắn tag `[VF]` verified / `[INF]` suy luận / `[ASM]` giả định / `[OQ]` câu hỏi mở.
- Kế thừa nguyên vẹn ràng buộc SRS v3.0: single-writer-per-cell, AccountingEntry immutable, **buyer public traffic vào box là ANTI-GOAL** (v3.0 §anti-goals), catalog cloud-owned với cell read-through cache.
- Governance: PG central là source of truth Orders + Accounting + Tenants; products thuộc edge SQLite (không đổi ownership — central catalog replica §5.2 là projection read-only, không phải source of truth).
- Accounting phải đúng trong điều kiện WAN không ổn định — posting resilience theo SRS v1.0 §5.4 / v3.0 §6.

## 4. LOAD MODEL (nền của mọi sizing)

### 4.1 Order & financial write path [VF-1]

Mỗi order tại CP gồm: Order + OrderItems + OrderStatusHistory + OutboxMessage (1 transaction atomic) + khi complete: nhiều AccountingEntry rows + WalletTransaction + LoyaltyIssuance + SalesReferral. Tổng **4–8 rows/order**, kèm 5–7 reads phụ trong pipeline.

- Trung bình: 140–280 inserts/s · Peak: **1.000–2.000 inserts/s**
- AccountingEntry append-only immutable → growth tuyến tính vĩnh viễn
- **PG tuning + table partitioning theo tháng + autovacuum tuning là requirement NGÀY-1** (không phải phase sau)

### 4.2 Messaging/chat [VF-6]

Chat buyer↔shop lưu PG central (`Messages`/`Conversations` tables — verified trong `IVanAnDbContext`, 116 DbSets).
[ASM] Nếu 20% orders có chat trung bình 10 tin + chat hỏi đáp không mua hàng: **5–30 triệu messages/ngày** → 60–350 msgs/s trung bình, peak ~1–3k/s. Đây có thể là **write volume lớn nhất** của hệ thống — lớn hơn orders.

### 4.3 Metering [VF-5]

- Metering hiện chạy **SQLite single-writer** (`UseSqlite` — verified `8_Metering/vanan-metering/src/VanAn.Metering.Api/Program.cs`)
- `store.visit` ghi mỗi lần buyer render storefront (fire-and-forget) → 1–3 triệu events/ngày chưa kể order/concierge events
- Deny-gate check đồng bộ trên render path — **SPOF chấp nhận không được ở quy mô quốc gia** nếu không có quyết định kiến trúc (§5.3)

### 4.4 Livestream media — workload chi phối [VF-3]

MediaMTX phục vụ **livestream bán hàng HLS** (verified `LivestreamsController` — SRS_Livestream_HLS_BanHang). Vì đây là CORE FEATURE:

| Kịch bản [ASM] | Sellers đồng thời | Viewers/seller | Tổng viewers | Băng thông @2.5Mbps 720p | @1Mbps 480p |
|---|---|---|---|---|---|
| Thận trọng | 100 | 50 | 5.000 | 12,5 Gbps | 5 Gbps |
| Trung bình | 300 | 100 | 30.000 | **75 Gbps** | 30 Gbps |
| Cao điểm (live đặc biệt) | 1.000 | 200 | 200.000 | 500 Gbps | 200 Gbps |

**Kết luận sizing:** media bandwidth lớn hơn mọi workload data cộng lại ×100. Không một baremetal/VPS đơn lẻ nào gánh nổi kịch bản trung bình — **bắt buộc kiến trúc phân phối media phân tán** (§5.4). Đặc thù cứu cánh: viewers livestream của 1 shop **phần lớn là buyers địa phương cùng cụm/vùng** [INF] → cache/relay tại edge hoặc regional PoP cắt băng thông xương sống 80–95%.

### 4.5 Catalog browse [VF-4]

Hiện trạng code: buyer mở storefront → `shoperp/api/products` → YARP forward xuống edge cell (verified `ProductHttpService.cs`). Đây là **vi phạm anti-goal của chính SRS v3.0** ("buyer public traffic vào box" — cấm) và bất khả thi ở quy mô quốc gia. Bắt buộc §5.2.

### 4.6 Tổng storage growth [VF-6]

Ước tính 6–15TB/năm cho PG central (orders + accounting immutable + chat + notifications + delivery tracking). Archival strategy bắt buộc ngày-1.

## 5. YÊU CẦU PHẦN MỀM MỚI (chung cho cả 3 phương án — bắt buộc trước khi scale)

### 5.1 FR-SYNC — Edge catch-up synchronization [VF-2]

- Hiện trạng: core NATS fire-and-forget + app-level outbox resend window **24h** (`MaxResends=720 × 2min` — verified `NatsSyncWorker.cs`). Edge offline >24h → miss events vĩnh viễn, không có cơ chế pull lại.
- **FR-SYNC-1:** Edge PHẢI chủ động catch-up khi reconnect: endpoint pull `GET /api/sync/events?since={cursor}&cell={cellId}` trả về events đã miss (theo cell routing key), idempotent qua `ProcessedSyncEvents` dedup hiện có.
- **FR-SYNC-2:** Cửa sổ resend cấu hình được; catch-up là safety net cuối — không phụ thuộc NATS uptime.
- **FR-SYNC-3 (khuyến nghị, không bắt buộc):** đánh giá JetStream leaf-mode cho order subjects; quyết định ghi ADR riêng. [OQ]

### 5.2 FR-CAT — Central catalog replica [VF-4]

- **FR-CAT-1:** CP PHẢI có read-only product catalog projection (PostgreSQL), sync từ edge qua NATS (tái dùng outbox/leaf infrastructure hiện có — chiều edge→cloud đã tồn tại cho order status).
- **FR-CAT-2:** KhachLink storefront PHẢI đọc catalog từ CP endpoint — XÓA forward `shoperp/api/products` cho buyer traffic (giữ cho staff/owner LAN path theo SRS v3.0).
- **FR-CAT-3:** Eventual consistency chấp nhận được (menu đổi vài phút mới hiện) — ghi rõ trong UX spec.
- **FR-CAT-4:** Invalidation khi tenant offline/ẩn shop.

### 5.3 FR-MET — Metering storage decision [VF-5]

- **FR-MET-1:** Metering PHẢI migrate từ SQLite sang PostgreSQL (cùng cluster CP hoặc cluster riêng) TRƯỚC khi vượt ~100 cells — single-writer SQLite không HA được, deny-gate toàn quốc phụ thuộc nó.
- **FR-MET-2:** Usage ingest PHẢI batch + async (đã fire-and-forget ở client — giữ nguyên) với queue đệm chịu burst 10×.
- **FR-MET-3:** Deny-gate PHẢI có degraded mode: metering down → fail-open có giới hạn (rate-limit local cache) thay vì chặn toàn bộ storefront. [INF — cần approve vì ảnh hưởng doanh thu phí nền tảng]

### 5.4 FR-MED — Distributed livestream media

- **FR-MED-1:** Origin ingest tại CP (MediaMTX cluster hoặc tương đương); seller publish RTMP/WebRTC qua ingress gần nhất.
- **FR-MED-2:** Viewer delivery PHẢI qua tầng phân phối phân tán: edge cache HLS tại regional PoP hoặc CDN thương mại — KHÔNG serve viewer trực tiếp từ origin.
- **FR-MED-3:** Ưu tiên khai thác tính địa phương: relay/cache tại edge cell hoặc PoP tỉnh cho viewers cùng vùng [INF — giảm 80–95% băng thông xương sống].
- **FR-MED-4:** Adaptive bitrate + fallback 480p khi mạng yếu; chủ shop chọn quality cap (liên quan trực tiếp chi phí vận hành).

### 5.5 FR-PG — PostgreSQL central requirements

- Partition theo tháng: Orders, OrderStatusHistories, Messages, AccountingEntries, OutboxMessages, usage logs — ngày-1.
- Archival: dữ liệu >12 tháng (chat, notifications, tracking) sang archive store; AccountingEntries archival theo quy định lưu trữ kế toán (tối thiểu 10 năm — không xóa, chỉ chuyển tầng lưu trữ).
- PgBouncer transaction pooling bắt buộc từ ~1.000 concurrent connections.

## 6. BA PHƯƠNG ÁN HẠ TẦNG CONTROL PLANE

### 6.1 PA-1 — TỰ CHỦ (0đ phí dịch vụ bên thứ 3)

> **⚠️ Cảnh báo định vị lại sau audit:** với livestream = core feature, "0đ bên thứ 3" theo nghĩa đen (kể cả băng thông) là **BẤT KHẢ THI** — 5–75Gbps media không thể miễn phí. PA-1 hiểu là: **không SaaS/cloud/managed-service fee**; chỉ trả chi phí tất yếu là hạ tầng viễn thông (đường truyền Internet, chỗ đặt máy, điện) — những thứ không ai miễn được. Hiệu năng "chấp nhận được".

**Kiến trúc:**

| Thành phần | Spec |
|---|---|
| Compute CP | 4–6 baremetal tự mua (EPYC 32–64 core, 128–256GB RAM, NVMe RAID) đặt 2 site (colo thuê chỗ + điện, không dịch vụ cloud) |
| PostgreSQL | Patroni 3-node (1 primary + 2 sync replicas cross-site) + etcd + PgBouncer; partition theo tháng; archive server riêng rẻ tiền (HDD lớn) |
| NATS | Cluster 3-node + leaf nodes cho 3.000 edge cells; TLS+auth+accounts (theo SRS v3.0 §4) |
| Redis | Sentinel 3-node |
| Media | **Self-built mini-CDN:** MediaMTX edge relay trên 5–10 baremetal nhỏ đặt tại nhiều điểm (tận dụng mô hình cụm — relay tại văn phòng HTX cấp tỉnh/huyện); quality cap mặc định 480p, 720p opt-in; viewers cùng cụm xem qua relay LAN/VPN cụm |
| Ingress/TLS | HAProxy/Caddy + Let's Encrypt; WireGuard mesh edge↔CP |
| DDoS | Rate-limit + geoip tại HAProxy — **yếu điểm chấp nhận được, ghi rủi ro** |
| Observability | Prometheus + Grafana + Loki self-hosted; edge agent theo SRS v3.0 §10 |
| Registry/CI | Harbor self-hosted |

- **CAPEX:** ~400–700tr VND (servers CP + media relay nodes)
- **OPEX:** điện + chỗ đặt + đường truyền chất lượng cao 2 site (~30–80tr/tháng tùy băng thông media) + **team vận hành 5–7 người on-call 24/7** — chi phí thật của "0đ"
- **Hiệu năng chấp nhận được nghĩa là:** livestream cap 480p mặc định, số phiên đồng thời giới hạn theo quota cụm, catalog/search latency chấp nhận 200–500ms, không multi-region HA thật
- **Khi nào chọn:** yêu cầu chính trị/compliance dữ liệu HTX không qua bên thứ 3; có đội kỹ thuật lõi mạnh

### 6.2 PA-2 — TIẾT KIỆM NHẤT (hybrid thực dụng) ⭐ KHUYẾN NGHỊ GIAI ĐOẠN ĐẦU

**Kiến trúc:**

| Thành phần | Spec |
|---|---|
| Compute CP | 3–5 VPS hiệu năng cao (32–64GB RAM, NVMe) — giữ docker-compose, không K8s; chia: 2 node DB (Patroni + witness), 2–3 node app |
| PostgreSQL | Tự chạy trên VPS — không managed PG; partition + archive sang object storage rẻ (R2/B2) |
| NATS/Redis | Cluster trên chính các VPS đó |
| **Media** | **Cloudflare Stream hoặc CDN thương mại trả theo usage CHỈ cho livestream** — đây là chi phí biến đổi duy nhất đáng mua vì không thể tự làm rẻ hơn; hoặc hybrid: relay tự chủ cho nội vùng + CDN overflow khi vượt quota |
| Static/PWA | Cloudflare free/Pro — CDN + DDoS cho KhachLink/Directory |
| Backup | R2/B2 object storage, lifecycle xóa cũ |
| Monitoring | Grafana Cloud free tier + edge agent v3.0 |

- **OPEX ước tính:**
  - VPS: 5–15tr/tháng
  - CDN/media: **biến đổi theo usage livestream** — 10–100tr/tháng tùy mức dùng thật (đây là chi phí lớn nhất, gắn trực tiếp doanh thu livestream nên có thể định giá thu lại từ tenant)
  - CF Pro + storage + misc: 2–5tr/tháng
  - **Tổng: ~20–80tr/tháng** tùy livestream usage
- **Lý do khuyến nghị:** edge offline-first khiến CP downtime không ngừng bán hàng tại quầy → không cần mua HA đắt sớm; chi phí/đơn hàng ~1đ; scale theo trigger đo được (§7)
- **Team ops:** 2–3 người

### 6.3 PA-3 — HIỆU SUẤT CAO (chấp nhận chi phí)

**Kiến trúc:**

| Thành phần | Spec |
|---|---|
| Compute | Managed K8s multi-AZ (2 region hoặc multi-zone VN), HPA cho Gateway/KhachLink/Directory/Catalog-api theo traffic buyer |
| PostgreSQL | Managed PG HA multi-AZ + read replicas theo vùng (Bắc/Trung/Nam); nếu write vượt 1 node: Citus shard theo tenant prefix — quyết định khi đạt trigger, không mua trước |
| NATS | NATS cluster 5-node multi-AZ + JetStream R3 cho order subjects (FR-SYNC-3 lúc này thành bắt buộc) hoặc Synadia managed |
| Redis | Managed Redis/Valkey multi-AZ — SignalR backplane + catalog cache (cache-aside trước PG cho storefront reads) |
| Media | **CDN enterprise (Cloudflare Enterprise/Spectrum + Stream, hoặc multi-CDN)** — SLA 99.99%, PoP tại VN latency <20ms |
| Chat | Tách chat service riêng (hiện trong monolith PG) khi volume >500 msgs/s — dedicated PG cluster hoặc chuyển storage phù hợp write-heavy append [INF] |
| Observability | Datadog/Grafana Cloud Pro + PagerDuty + Sentry; fleet management 3.000 cells với canary rollout theo tỉnh + health beacon |
| DR | Cross-region backup, RPO ≤5 phút (WAL shipping), RTO ≤1h, drill hàng quý |

- **OPEX ước tính: 150–400tr/tháng** (managed PG + K8s + CDN enterprise chiếm đa số; media theo usage cộng thêm)
- **Khi nào chọn:** GMV lớn, có SLA cam kết với HTX/buyer, traffic buyer vượt khả năng 2–3 VPS (trigger: sustained CPU >60% hoặc latency p95 vi phạm 2 tuần liên tiếp)

### 6.4 Ma trận so sánh

| Tiêu chí | PA-1 Tự chủ | PA-2 Tiết kiệm ⭐ | PA-3 Hiệu suất cao |
|---|---|---|---|
| OPEX CP/tháng | 30–80tr (điện/đường truyền) + 5–7 nhân sự | **20–80tr** + 2–3 nhân sự | 150–400tr+ + 2–3 nhân sự |
| CAPEX | 400–700tr | ~0 | ~0 |
| Uptime CP | 95–98% | ~99,5% | 99,95%+ |
| Livestream | cap 480p, quota cụm | theo usage CDN | unlimited, ABR, multi-CDN |
| DDoS | ❌ Yếu | ✅ Khá | ✅ Mạnh |
| Bán hàng tại quầy khi CP chết | ✅ (edge offline) | ✅ | ✅ |
| Phù hợp | Compliance/pilot | **3.000 cụm thương mại hóa đầu** | GMV lớn, SLA cứng |

## 7. LỘ TRÌNH & SCALE TRIGGERS

1. **Phase 0 (bắt buộc trước mọi scale — bất kể phương án):** implement §5.1 catch-up sync, §5.2 central catalog replica, §5.3 metering→PG, §5.5 partitioning. Đây là thay đổi phần mềm, không phụ thuộc chọn PA nào.
2. **PA-2 là điểm khởi đầu** cho rollout quốc gia; đo trigger để nâng từng phần lên PA-3:
   - PG CPU sustained >60% 2 tuần → read replicas/managed PG
   - Chat >500 msgs/s → tách chat cluster
   - Buyer p95 latency >800ms → CDN nâng cấp
   - SLA commitment với HTX → multi-AZ
3. **PA-1** chỉ khi compliance bắt buộc; **không bao giờ** là lựa chọn tiết kiệm thật sự vì chi phí nhân sự vận hành vượt xa tiền VPS.
4. Media là chi phí biến đổi lớn nhất — gắn pricing thu phí tenant theo usage livestream ngay từ đầu để tránh subsidy vô hạn.

## 8. RỦI RO MỞ

| ID | Rủi ro | Mitigation |
|---|---|---|
| R-1 | Chat volume vượt ước tính ×5–20× orders [ASM chưa verify] | Đo thực tế ở pilot 50 cụm trước khi chốt sizing PA-2; xem xét retention policy chat |
| R-2 | Livestream adoption thấp → over-invest media; hoặc viral → under-provision | CDN trả theo usage (PA-2) — chi phí co giãn theo doanh thu |
| R-3 | 3.000 edge cells vận hành tận nơi — labor cost vượt mọi chi phí server | Fleet management + zero-touch (SRS v3.0 §7) là critical path thật của dự án |
| R-4 | Metering migration (FR-MET-1) đụng append-only ledger — migration phải chứng minh không mất/sai 1 dòng | Rehearsal + đối chiếu checksum trước cutover; giữ SQLite readonly làm bằng chứng |
| R-5 | [OQ] NATS leaf 3.000 connections per cluster node — cần load test con số này | Load test trước pilot 100 cụm |

## APPENDIX A — VERIFIED FACTS (code audit 2026-12-22)

| Tag | Fact | Evidence |
|---|---|---|
| [VF-1] | Order write pipeline: order+items+status history+outbox atomic; complete → accounting entries + wallet + loyalty + referral. Write amplification ×4–8; 5–7 reads phụ | `3_CoreHub/Services/OrderService.cs` L1220–1396 |
| [VF-2] | NATS core fire-and-forget (`connection.Publish`); app-level outbox resend MaxResends=720×2min ≈ 24h; ACK+dedup hai chiều tồn tại; KHÔNG có catch-up khi edge offline >24h | `3_CoreHub/Infrastructure/Messaging/NatsEventPublisher.cs`, `3_CoreHub/Services/NatsSyncWorker.cs` L154–206 |
| [VF-3] | MediaMTX phục vụ livestream bán hàng HLS với webhook auth, liveness truth từ server hooks | `2_Gateway/Controllers/LivestreamsController.cs` header comment |
| [VF-4] | Buyer storefront browse gọi `shoperp/api/products` → YARP forward xuống edge — vi phạm anti-goal SRS v3.0 | `5_WebApps/KhachLink/Services/Http/ProductHttpService.cs` L15–33 |
| [VF-5] | Metering chạy SQLite single-writer; `store.visit` ingest mỗi storefront render (fire-and-forget); deny-gate đồng bộ | `8_Metering/vanan-metering/src/VanAn.Metering.Api/Program.cs` L11; `PublicMeteringController.cs` |
| [VF-6] | PG central = platform monolith 116+18 DbSets: Orders, Accounting, Messages/Conversations (chat), Bookings, Wallets, Loyalty, Delivery, Livestream, Notifications | `3_CoreHub/Infrastructure/IVanAnDbContext.cs` |
