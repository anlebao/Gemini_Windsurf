# CODEBASE_INFRASTRUCTURE_AUDIT.md

> Ngày: 2026-12-04 · Phạm vi: kiểm kê codebase theo SRS §3.1/§3.3 · Nguồn: repo scan (`fd`/`rg`), compose files, workflows, project_state.md, cell-based-regional-scale.md v1.7 errata (đối chiếu codebase đã verify)

## 1. Service inventory (SRS §3.3 bảng bắt buộc)

| Service | Exists? | Current Host | Runtime | Data Store | Dependencies | Public Exposure | Backup | Criticality | Evidence |
|---|---|---|---|---|---|---|---|---|---|
| Gateway (`2_Gateway`, ~97 controllers) | ✅ | vanan-gateway | .NET 8, Docker `:80` | PG `VanAnCoreHub` | PG, NATS, Redis, Metering, TenantAI, ATRS, Voice | `api2.*` :443 via nginx | Disk snapshot (crash-consistent) | **Critical** — order creator Option C | compose.gateway.yml; docker ps |
| CoreHub (`3_CoreHub`) | ✅ | In-process trong Gateway + ShopERP | .NET 8 class lib | — (qua host) | — | — | — | Critical | Dockerfile `3_CoreHub/` |
| ShopERP (`5_WebApps/ShopERP`) | ✅ | vanan-shop-a (e2-micro) | .NET 8 Blazor Server `:80` | **SQLite per-VPS** `/app/keys/vanan_shoperp.db` + PG accounting | NATS (routed sub), Gateway HTTP, Redis cache (optional), PG | `app2.*` qua gateway nginx | Disk snapshot | High for tenants | compose.shoperp.yml; SSH verify |
| KhachLink (`5_WebApps/KhachLink`) | ✅ | vanan-khachlink | Blazor WASM static, nginx | — (HTTP-only) | Gateway API | `*.timlathay.com` :443 | Disk snapshot | High | Dockerfile; project_state |
| Directory (`5_WebApps/Directory`) | ✅ | vanan-khachlink (cùng nginx?) | Blazor SSR | — | Gateway API | `timlathay.com` :443 | Disk snapshot | Medium-High | Dockerfile |
| Metering (`8_Metering`) | ✅ | vanan-metering | .NET 8 `:5050` | **SQLite `metering.db`** volume `metering-data` | Tingee webhook | Internal-only (qua gateway path `/admin/metering/api/`) | **NONE** (no snapshot) | High — ledger duy nhất | compose.metering.yml; SSH verify |
| TenantAI (`9_TenantAI/vanan-ai`) | ✅ | vanan-ai | .NET 8 `:5060` | **PG + pgvector** (compose riêng) | caller HMAC keys | Internal | **NONE** | Medium-High | compose.tenantai.yml; project_state |
| Voice (`10_Voice/vanan-voice`) | ✅ | vanan-voice | .NET 8 `:5070` | **SQLite `voice_calls`** | TURN 3478/5349 + udp relay | :5070 public + TURN | **NONE** | Medium-High | project_state P1 done |
| ATRS (`11_Atrs/vanan-atrs`) | ✅ | vanan-atrs | `:5080` | Unknown / Not verified | — | :5080 public | **NONE** | Low (op hiếm) | Dockerfile; firewall rule |
| Livestream (MediaMTX) | ✅ | vanan-live | MediaMTX + nginx HLS | session metadata → PG | hooks → Gateway | RTMP :1935 + `live.*` :443 | **NONE** | Medium | compose.livestream.yml |
| Crawler (`7_Tooling/VanAn.Crawler`) | ✅ | vanan-gateway (`vanan-crawler-1`) | worker | — | NATS/Gateway | — | — | Low | docker ps gateway |
| Seq (logging) | ✅ | vanan-khachlink (:5341) | datalust/seq | seq volume | ingest từ apps | :5341 tag-gated gateway→khachlink | — | Medium | firewall rule |
| NATS | ✅ | vanan-gateway (`vanan-nats-1`) | nats:2.10 `-js` | JetStream `nats_data` vol | pub/sub mọi service | :4222 tag-gated shop-erp→http-server; **không auth/TLS** | Disk snapshot | **Critical** | compose.gateway.yml; docker ps |
| Redis | ✅ | vanan-gateway (`vanan-redis-1`) | redis:7 256MB LRU | cache only (KHÔNG phải SignalR backplane — cell doc v1.7) | ShopERP optional cache | :6379 host-exposed VPC | — (cache) | Medium | compose.gateway.yml |
| PostgreSQL | ✅ | vanan-gateway (`vanan-postgres-1`) + vanan-accounting | postgres:15-alpine | `postgres_data` vol + accounting vol | mọi service qua Npgsql | :5432 VPC-internal only | Disk snapshot (gateway only) | **Critical** | SSH verify §GCP audit |
| GuardApp, ParkingEdge, e2e images | ✅ repo (chưa production target) | — | — | — | — | — | — | — | Dockerfile list |
| Sync Worker | ⚠️ | In-process `NatsSyncWorker`/subscribers trong Gateway + ShopERP | background service | outbox tables | NATS | — | theo host | High | cell doc v1.7 |
| vanan-khachlink-20260815 (terminated) | ✅ TERMINATED | — | — | — | — | — | snapshot vẫn chạy lịch | — | gcloud |

## 2. Phát hiện theo checklist SRS §3.1

| Mục | Kết quả |
|---|---|
| Ngôn ngữ/framework | .NET 8 (C#), EF Core, Blazor Server/WASM/SSR, SignalR, YARP; MediaMTX (Go binary), nginx, Seq `[VF]` |
| Dockerfile | 13 files (11 production + 2 testing) `[VF]` |
| Compose | ~20 files; production per-VPS: `gateway`/`shoperp`/`khachlink`/`metering`/`tenantai`/`voice`/`livestream`/`atrs`/`directory`; **KHÔNG có K8s manifests** `[VF]` |
| Ports | GW nginx 80/443 · PG 5432 · NATS 4222/8222 · Redis 6379 · ShopERP 80 · Metering 5050 · TenantAI 5060 · Voice 5070 · ATRS 5080 · Seq 5341 · RTMP 1935 `[VF]` |
| Env vars/secrets | Qua `.env.{app}` per-VPS + GH secrets `VPS_*`, `*_REMOTE_HOST`, `*_ENV_BUNDLE`; seed passwords có default trong compose (`2026@vanan`) `[VF]` |
| DB connections | Npgsql → PG `VanAnCoreHub`; ShopERP: `DefaultConnection`=SQLite + `AccountingConnection`/`BusinessConnection`=PG (T3 split đang chuẩn bị repoint accounting) `[VF]` |
| Queue/cache/storage | NATS+JetStream (outbox pattern), Redis optional cache, no object storage — media/local files trong Docker volumes `[VF]` |
| Health checks | Compose healthcheck mọi service chính (pg_isready, /health, nats varz, redis ping) `[VF]` |
| Retry/idempotency | Outbox + routed subjects, `Idempotency-Key` ở metering/topups, `EntryPostingStatus` retry `[VF]` |
| Persistent volumes | `postgres_data`, `nats_data`, `metering-data`, `/app/keys` (ShopERP SQLite+dataprotection), seq, mediamtx `[VF]` |
| Startup/shutdown | `restart: unless-stopped` phổ biến; migration-first trong CD `[VF]` |
| Phụ thuộc đặc thù GCP | **Thấp**: không Cloud SQL, không GCS, không Pub/Sub, không Secret Manager — Compute Engine + VPC firewall + static IP là chủ yếu → portability cao `[VF]` |
| Hostname/IP giả định | `*_REMOTE_HOST` env per-VPS (internal IP), domain `*.{VANAN_DOMAIN}` `[VF]` |

## 3. Phát hiện đáng chú ý

1. **CI/CD plug-in tốt nhưng per-VPS hardcode** — `cd-multivps.yml` job hardcode per app/VPS (cell doc §14.1 đã ghi nhận) `[VF]`
2. **Lab containers chạy trên vanan-gateway production** (`lab-edge`, `lab-rtsp-src`, `lab-snap`, `lab-mediamtx`, `squid-temp`) — trộn lab/prod trên cùng host, disk 96% `[VF]`
3. **Seed default passwords trong compose** (`Seed__OwnerPassword=2026@vanan` default) `[VF]`
4. **Accounting VPS đã provision** (`vanan-accounting`, postgres up 2 ngày, no ext IP) — T3 Track A in-progress `[VF]`
5. **GCP lock-in thấp** — stack Docker Compose thuần → chạy được mọi nơi có Docker `[VF]`

## 4. Chưa xác minh (Unknown)

- Runtime containers trên vanan-ai / vanan-voice / vanan-live / vanan-atrs / vanan-khachlink (chỉ verify qua compose + project_state, chưa SSH từng máy)
- ATRS data store & config thực tế
- Seq retention/volume size
- Growth rate PG (chỉ có snapshot tại thời điểm: 24MB)
- Billing export (chưa có quyền/số liệu)
