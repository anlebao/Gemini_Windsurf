# Vạn An — Scaling & HA Upgrade Guide

> Created: 2026-12-23 · Context: HP demo host + prod multi-VPS path
> Mục đích: tài liệu quyết định kiến trúc khi cần nâng cấp/scale hệ thống — đọc file này TRƯỚC, không phải đào lại codebase.
> Nguồn tham chiếu: `deploy/demo/docker-compose.demo.yml`, `docs/AI/plans/dev-environment-plan.md`, `gateway_router_multi_vps_master_plan.md` (Option C).

---

## 1. Sơ đồ kiến trúc hiện tại (HP demo host)

```mermaid
flowchart TB
    subgraph Internet["Internet"]
        Khach["Khách (PWA diemthuong2-demo)"]
        Staff["Nhân viên (app2-demo)"]
        Dev["Dev (Windows)"]
    end

    subgraph CF["Cloudflare"]
        Tunnel["Cloudflare Tunnel<br/>*-demo.timlathay.com"]
    end

    subgraph HP["HP Demo Host — 4GB RAM, LAN 192.168.1.146"]
        CFContainer["cloudflared container"]

        subgraph Infra["Infrastructure (stateful)"]
            PG[("postgres:15<br/>VanAnCoreHub<br/>SOURCE OF TRUTH")]
            PGV[("pgvector:pg16<br/>AI/ATRS vectors")]
            NATS["nats:2.10"]
            Redis["redis:7"]
            MTX["mediamtx"]
        end

        subgraph Apps["App Services (ghcr.io/vanan-*)"]
            GW["vanan-gateway<br/>Order Creator + Router"]
            SE["vanan-shoperp<br/>SQLite per-tenant<br/>kitchen/POS"]
            KL["vanan-khachlink<br/>nginx + Blazor WASM"]
            DIR["vanan-directory SSR"]
            MET["vanan-metering<br/>Wallet/Topup"]
            AI["vanan-ai / vanan-voice"]
            ATRS["vanan-atrs<br/>WebAuthn"]
            CRW["vanan-crawler"]
        end
    end

    Khach --> Tunnel
    Staff --> Tunnel
    Tunnel --> CFContainer
    CFContainer --> KL & GW & SE & DIR & ATRS

    Khach -.->|"checkout (ProductName+VatRate snapshot)"| GW
    GW -->|"INSERT order"| PG
    GW -->|"publish vanan.cloud.order.created.{shopInstanceId}"| NATS
    NATS -->|"routed delivery"| SE
    SE -->|"status sync ngược"| PG
    GW & MET & ATRS & AI --> PG
    AI & ATRS --> PGV
    Apps --> Redis
```

**Luồng dữ liệu chính (Option C — PG source of truth + routed async delivery):**

```
KhachLink → Gateway (tạo order, ghi PG)
    → NATS routing theo ShopInstanceId → ShopERP (SQLite per-tenant, kitchen/POS replica)
```

- Gateway PG = source of truth: Orders, Accounting, Tenants, ShopInstances, Users, FeaturedProducts.
- Products CHỈ sống ở SQLite ShopERP per-tenant — Gateway KHÔNG query Products.
- Order status sync ngược SQLite→PG.
- Public access duy nhất qua Cloudflare Tunnel; cookie auth share qua `.timlathay.com`.

---

## 2. Phân loại khả năng scale ngang của từng container

### 2.1 Scale ngang ĐƯỢC (stateless hoặc có cơ chế phân phối sẵn)

| Container | Lý do | Lưu ý khi scale |
|---|---|---|
| vanan-khachlink | nginx serve static Blazor WASM, hoàn toàn stateless | Trivial, chỉ cần LB |
| vanan-directory | SSR stateless, query PG read-only | Trivial |
| vanan-gateway | API stateless (JWT, không sticky session) | CÓ SIGNALR — cần **Redis backplane** khi ≥2 replicas, nếu không client trên 2 instance khác nhau không nhận được message chéo. Redis đã có sẵn trong stack |
| vanan-crawler | Worker thuần pull job | Cần cơ chế tránh xử lý trùng job (partitioning/queue) |
| vanan-ai | Stateless proxy tới LLM + vector query | Trivial |
| vanan-voice | Stateless per-request | Nếu streaming session dài → cần sticky routing |
| mediamtx | Hỗ trợ cluster mode natively (edge-origin relay) | Cần config cluster, không scale tự nhiên bằng replica |
| cloudflared | Cloudflare khuyến nghị chính thức: 2+ replica cùng tunnel-id → HA tự động | Cách HA chuẩn của CF |
| nginx (static/proxy) | Stateless | Trivial |

### 2.2 Scale ngang CÓ ĐIỀU KIỆN

| Container | Vấn đề | Cách scale đúng |
|---|---|---|
| vanan-shoperp | SQLite per-tenant = single-writer file local, không share giữa replicas | **Thiết kế cố ý (edge model)**: scale = thêm ShopERP instance trên VPS khác + gán tenant mới qua ShopInstanceId routing (NATS subject đã hỗ trợ sẵn). KHÔNG scale replica cùng tenant. Nếu 1 tenant cần nhiều replica → bất khả thi với SQLite, phải chuyển tenant đó sang PG |
| vanan-metering | Wallet/ledger — phụ thuộc storage backend | Nếu PG-backed thuần → scale được; nếu SQLite → giới hạn như shoperp. Cần xác nhận khi scale |
| vanan-atrs | WebAuthn ceremony có challenge state tạm | Nếu challenge lưu Redis/shared → scale được; nếu in-memory → cần sticky session |

### 2.3 KHÔNG scale ngang bằng replica đơn thuần

| Container | Lý do | Cách scale đúng |
|---|---|---|
| postgres:15 (VanAnCoreHub) | Single-writer RDBMS | Streaming replication (read replicas), Patroni HA, Pgpool-II — xem §3.1 |
| pgvector:pg16 | Giống trên | Read replicas hoặc partition theo tenant/service |
| nats:2.10 | Message routing state per-node | NATS cluster mode (3+ nodes, routes gossip) — xem §3.2 |
| redis:7 | Single-writer keyspace | Sentinel (HA) hoặc Cluster (shard) — xem §3.3 |

**Insight:** kiến trúc Option C (ShopInstanceId routing + multi-VPS) ĐÃ là cơ chế scale ngang thiết kế sẵn cho ShopERP. Bottleneck thực sự khi hệ thống lớn: **PG single-writer** (orders + accounting tập trung) và **SignalR trên Gateway** — không phải app services.

---

## 3. Vì sao PG / NATS / Redis phải "re-architect topology" (không phải scale=N)

### Nguyên lý chung

`docker compose scale=N` tạo N container **độc lập, giống hệt nhau** — KHÔNG tạo phối hợp. Stateful infra (PG/NATS/Redis) có giá trị ở *trạng thái chia sẻ*; để N node cùng giữ 1 trạng thái nhất quán cần **giao thức đồng thuận + replication** cấu hình tường minh, không tự sinh ra khi copy container.

### 3.1 PostgreSQL

**Căn nguyên:**
- Mỗi container có data directory riêng. Scale=2 → 2 DB tách biệt: insert order vào PG-A thì PG-B không biết → hệ thống vỡ.
- Mount chung 1 volume: PG từ chối khởi động (postmaster.pid lock); nếu bypass → corrupt toàn bộ DB. PG không phải shared-storage DB như Oracle RAC.
- ACID trong PG = WAL tuần tự một luồng + MVCC trong 1 process. Hai writer độc lập không merge được WAL — PG core không có multi-master.

**Giải pháp — phần lớn KHÔNG sửa code app:**

| Giải pháp | Sửa code app? | Chi tiết |
|---|---|---|
| Scale dọc + tuning (`shared_buffers`, PgBouncer pool) | Không | **Bước đầu tiên** — 1 PG tuned tốt chịu hàng nghìn TPS; quy mô Vạn An còn xa trần này |
| Streaming replication (primary + read replicas) | Không | Config `postgresql.conf`, `pg_hba.conf`, replication slots — thuần infra |
| Pgpool-II / HAProxy phía trước | Không | Tự route write→primary, read→replica; app trỏ 1 endpoint duy nhất |
| Patroni + etcd (auto-failover) | Không | Managed cluster template; vận hành phức tạp hơn nhưng zero app code |
| Citus (sharding write) | **Có** | Distributed tables cần chọn shard key, giới hạn query — chỉ khi write vượt hẳn single-node |

### 3.2 NATS

**Căn nguyên:**
- Client connect 1 server, publish subject `vanan.cloud.order.created.{shopId}` — subscriber phải nằm trong cùng topology. Scale=2 độc lập: publish vào NATS-A, subscriber trên NATS-B → **đơn hàng mất im lặng, không lỗi báo** — failure mode tệ nhất.
- NATS cluster phải khai báo tường minh: mỗi node cần `cluster { routes: [...] }` để gossip + full-mesh routing. Container scale độc lập không tự biết nhau.
- JetStream persistence cần **Raft consensus**: stream replicas ≥3 để bầu leader.

**Giải pháp:**

| Giải pháp | Sửa code app? | Chi tiết |
|---|---|---|
| NATS cluster 3-node | Không | Thuần `nats-server.conf` (cluster block + routes). Client lib tự failover/auto-discovery qua gossip — code y nguyên |
| JetStream `--replicas=3` | Không (nếu app đã dùng JetStream) | Config stream |
| Core NATS → JetStream | **Có** | Đổi cách pub/sub trong code — nhưng đây là vấn đề *durability* (order trong flight mất khi node restart), TÁCH BIỆT với scale. PG vẫn là source of truth nên reconcile được |

### 3.3 Redis

**Căn nguyên:**
- Scale=2 độc lập: cache key set vào Redis-A, app đọc Redis-B (round-robin) → cache miss liên tục, session mất, SignalR backplane không thấy message chéo.
- Redis không auto-clustering — mỗi node mặc định là vũ trụ riêng.

**Giải pháp:**

| Giải pháp | Sửa code app? | Chi tiết |
|---|---|---|
| Redis Sentinel (1 master + replicas + 3 sentinel) | Gần như không | StackExchange.Redis hỗ trợ Sentinel natively — chỉ đổi **connection string** (thêm serviceName), không đổi code |
| Redis Cluster (16384 slots sharding) | Tùy | Client lib hỗ trợ natively nhưng **multi-key ops bị giới hạn** (keys phải cùng slot/hashtag). Với vai trò cache + backplane của Vạn An hiếm khi cần |
| Scale dọc + AOF persistence | Không | Redis single-thread ~100k ops/s — bottleneck hệ thống sẽ KHÔNG nằm ở Redis trong rất lâu |

---

## 4. Bảng quyết định nhanh: cái gì cần sửa code?

```
KHÔNG CẦN SỬA CODE APP (thuần infra/config/ops):
  [OK] Scale dọc + tuning tất cả                     → bước đầu tiên, hiệu quả nhất, free
  [OK] PG streaming replication + Pgpool-II/Patroni  → read scaling + HA
  [OK] NATS cluster 3-node (config routes)           → HA messaging
  [OK] Redis Sentinel (chỉ đổi connection string)    → HA cache/backplane
  [OK] cloudflared 2 replicas cùng tunnel-id         → HA ingress

CẦN ĐỤNG CODE (re-architect đúng nghĩa):
  [!!] Citus/sharding PG              → chọn shard key, giới hạn query
  [!!] Core NATS → JetStream          → đổi pub/sub (durability, không phải scale)
  [!!] Redis Cluster multi-key ops    → hashtag keys nếu dùng cross-slot ops
  [!!] Tenant lớn vượt SQLite         → migrate tenant đó từ ShopERP-SQLite sang PG
```

---

## 5. Lộ trình nâng cấp khuyến nghị (theo thứ tự)

| Giai đoạn | Trigger | Hành động | Chi phí |
|---|---|---|---|
| **G0** — hiện tại | Demo/dev, ít tenant | Giữ nguyên single-node. Backup + monitor | 0 |
| **G1** — tuning | CPU/RAM infra >70% | Scale dọc PG/Redis/NATS, PgBouncer, tune `shared_buffers` | Config-only, không code |
| **G2** — HA cơ bản | Khách yêu cầu uptime / demo quan trọng | cloudflared replica, Redis Sentinel, NATS cluster 3-node | Config + connection string, không code |
| **G3** — scale app | Tải khachlink/gateway cao | Scale replicas khachlink/directory/gateway (kèm **Redis backplane SignalR** cho gateway) | Config; verify SignalR backplane đã cấu hình |
| **G4** — read scaling | PG read nặng (reporting, directory) | PG streaming replication + Pgpool-II read/write split | Infra-only |
| **G5** — scale edge | Thêm tenant/shop mới | Thêm ShopERP instance VPS mới + đăng ký ShopInstance routing — **đây là cơ chế scale chính của hệ thống, đã thiết kế sẵn** | Ops-only (multi-VPS runbook) |
| **G6** — durability order | Yêu cầu zero message loss | Core NATS → JetStream (đụng code pub/sub) + stream replicas=3 | **Có sửa code** |
| **G7** — write scaling PG | Write vượt single-node (rất xa) | Citus sharding hoặc phân tách service-per-DB | Re-architect lớn |

**Nguyên tắc:** không nhảy cóc. Mỗi giai đoạn chỉ kích hoạt khi trigger xuất hiện. G1–G5 chi phí thấp, không sửa code, cover 95% nhu cầu growth thực tế.

---

## 6. Rủi ro vận hành HP demo host (snapshot 2026-12)

| # | Rủi ro | Mức | Mitigation |
|---|---|---|---|
| R1 | Backup nằm cùng host (`~/backups`) — ổ cứng chết mất cả hai | Trung bình | Copy backup ra máy khác/cloud hàng tuần. `dev-snapshot.sh`/`dev-restore.sh` chưa implement |
| R2 | RAM 4GB / ~16 containers → OOM giết container ngẫu nhiên giữa demo | **Cao** | Memory limit từng service; tắt bớt service không cần (crawler/voice/mediamtx); `dev-status.sh` chưa có |
| R3 | Artifact-deploy (dev) lẫn demo khách — chỉ là quy ước miệng, không enforcement | **Cao** | Script check `DEV_MODE` trước giờ demo; hoặc tách subdomain dev-vs-demo |
| R4 | cloudflared chết = mất toàn bộ public access (LAN vẫn dùng được) | Thấp-TB | Verify systemd `Restart=always` (chưa làm — Phase 4 deferred) |
| R5 | Drift config `~/repo` vs `origin/main` (bài học O20–O24) | Thấp-TB | Repo-sync guard cron (deferred); check `git status` tay trước demo |
| R6 | `DevToken__Secret` thao tác tay dễ quên revert; `.env.demo` plaintext trên LAN | Thấp | `dev-otp-window.sh` chưa có — theo governance `.devin/rules/dev-token-secret.md` |
| R7 | Single host không redundancy | Trung bình | Chấp nhận cho demo; prod đi `cd-multivps.yml` tách biệt hoàn toàn |
| R8 | Disk đầy (dev tags mutable + artifacts + backups) | Thấp-TB | `docker system prune` định kỳ tay cho tới khi có cron (deferred) |
| R9 | GHCR PAT hết hạn → không pull được image mới | Thấp | Fail-safe: container cũ vẫn chạy |
| R10 | NATS core không persistence → order trong flight mất khi restart | Trung bình | PG là source of truth → reconcile được; fix triệt để = JetStream (G6) |

---

## 7. Checklist trước khi demo khách

- [ ] `docker compose ps` — tất cả containers healthy
- [ ] Kiểm tra RAM trống (`free -m`) — không artifact-build dotnet trên host
- [ ] Verify KHÔNG đang ở artifact-mount mode (`DEV_MODE`) — demo phải chạy CI image
- [ ] `systemctl status cloudflared` — active + restart policy
- [ ] `git -C ~/repo status` — không drift compose/conf
- [ ] Backup gần nhất <24h (`ls ~/backups`)
- [ ] `DevToken__Secret` rỗng (endpoint dev-token trả 404)
- [ ] `demo-rv-sweep.mjs` + `demo-rv-internal.sh` PASS

---

## 8. Tài liệu liên quan

- `deploy/demo/docker-compose.demo.yml` — compose thực tế đang chạy
- `docs/AI/plans/dev-environment-plan.md` — dev environment plan, implementation status từng phase
- `docs/operations/Multi_VPS_Deployment_Guide.md` — runbook multi-VPS (G5)
- `docs/operations/ShopInstance_Capacity_Handbook.md` — capacity per shop instance
- `gateway_router_multi_vps_master_plan.md` — Option C architecture decision
- `.devin/rules/governance.md` — hard stops, secrets handling
