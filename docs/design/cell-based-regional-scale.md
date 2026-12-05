# Cell-Based Regional Scale — Kiến trúc scale-out 4M tenants / 40 tỉnh-thành

> **Trạng thái:** PROPOSAL v1.8 SPEC FREEZE (chưa approve) — v1.1 Control Plane HA & Metering async (§13); v1.2 Cell Provisioning & CI/CD (§14); v1.3 Consistency & Loyalty roaming (§15); v1.4 Compliance (§16); v1.5 errata phản biện v1.4; v1.6 Accounting DB isolation (§16.9); v1.7 errata đối chiếu codebase; v1.8 spec freeze (unify reserve→measuredInFlight toàn doc, residency DECIDED, NATS security §5.1, Outlet minimal spec §16.10, naming cleanup); v1.9 addendum §16.9 (vì sao không shard accounting theo cell — rationale only, spec không đổi); **v2.0 addendum §18 — Edge-cell / cell-in-a-box** (cell = 1 mini PC Proxmox VE ~100 tenants/1000 buyers tại site, control plane giữ GCP/colo, connectivity = outbound-only WireGuard + ingress relay, runbook variant B, impact ngược §18.9 — mở lại §2.3/§7/§9/§16.7 theo danh sách tường minh)
> **Bối cảnh:** 1 tỉnh/thành ≈ 100K tenants, 1–2M buyers → mục tiêu 40 tỉnh/thành ≈ 4M tenants, 40–80M buyers
> **Nguồn:** `docs/knowledge-base/03-architecture/SystemOverview.md` + `DataFlow.md` (cập nhật 2026-12-01) · Option C master plan · `.devin/rules/metering.md`
> **Policy:** LOCAL-ONLY doc (Doc Commit Policy 2026-12-01) — commit local, không push
> Cập nhật: 2026-12-01

---

## 1. Bối cảnh & phát biểu bài toán

Hệ thống hiện tại (Option C, 8 deploy targets) đã phân tán ở **1 tầng**: ShopERP plug-in được qua `ShopInstances` routing table + NATS routed subjects `vanan.cloud.*.{shopInstanceId}`. Nhưng tất cả thành phần còn lại là **1:1 VPS-per-role**:

| Thành phần | Trạng thái plug-in hiện tại | Nút thắt khi ×40 |
|---|---|---|
| ShopERP ×N | ✅ Plug-in (ShopInstances + routed subject) | Không — mô hình đã đúng |
| Gateway + PG | ❌ 1 writer duy nhất | Toàn bộ order cả nước đổ vào 1 PG primary |
| NATS bus | ❌ 1 bus | Subject routing OK nhưng đều hội tụ 1 cụm |
| SignalR | ❌ `AddSignalR()` trần — KHÔNG có backplane nào hiện nay (v1.7 đính chính: Redis trong codebase chỉ là distributed cache optional, không phải SignalR backplane) | Concurrent connections ~buyers; backplane = net-new |
| KhachLink | ❌ 1 origin | Static PWA — dễ nhất, chỉ cần CDN |
| Livestream MediaMTX | ❌ 1 origin | RTMP ingest điểm đơn; viewer HLS tập trung |
| Voice / TenantAI / ATRS | ❌ 1 VPS/role | Không có replica story |
| Metering | ❌ 1 ledger (by design) | Sync HTTP ingest sẽ choke khi ×40 |

**Ý tưởng trung tâm:** `ShopInstances` table + routed NATS subjects **chính là cell-registry pattern**. Đề xuất: generalize lên 1 tầng — từ "plug-in ShopERP" thành **"plug-in Cell"**. Cell = 1 bộ stack data-plane tự chủ. Thêm tỉnh/thành = insert row registry + provision cell template — đúng tinh thần `SHOP_INSTANCE_ID` hôm nay.

## 2. Nguyên lý thiết kế

1. **Cell là blast-radius boundary.** 1 cell sập ≠ cả nước sập. Tenant thuộc đúng 1 cell ("home cell") — orders/accounting/products của tenant đó chỉ sống trong cell đó.
2. **Control plane global ≠ data plane regional.** Registry (Tenants, Cells, ShopInstances), Metering ledger, ATRS giữ global — op hiếm hoặc append-only QPS thấp. Orders, Products, POS, realtime, live, voice = per-cell — QPS cao, latency-sensitive.
3. **Cell partition theo TẢI, không theo bản đồ.** KHÔNG build 40 cells. ~1–1.5M tenants/cell → 3 cells ban đầu (Bắc/Trung/Nam), split thêm khi đụng ngưỡng. Tỉnh nhỏ share cell.
4. **Single-writer-per-cell giữ nguyên Option C.** Consistency model không đổi — chỉ đổi "writer nào". Multi-tenancy, AccountingEntry immutable, Order flow — tất cả giữ nguyên *trong cell*.
5. **Plug-in = registry row + provisioned template.** Không viết federation logic tay khi platform có sẵn (NATS leaf nodes + gateway federation là built-in).

## 3. Kiến trúc tổng thể

```
                          ┌────────── Buyers (PWA) ──────────┐
                          │ CDN (PWA shell + hls.js + HLS)    │
                          │ region.json → api base per cell   │
                          └───────┬───────────────┬───────────┘
                                  │ HTTPS         │ HTTPS
              ┌───────────────────▼───────┐   ┌───▼───────────────────┐
              │  CELL A — Miền Bắc        │   │  CELL B — Miền Nam    │
              │  ┌─────────────────────┐  │   │  ┌─────────────────┐  │
              │  │ Gateway :5001        │  │   │  │ Gateway :5001   │  │
              │  │ ~97 controllers      │  │   │  │ (same image)    │  │
              │  │ SignalR ×8 + Redis   │  │   │  │ SignalR + Redis │  │
              │  │ EF → PG-primary (A)  │  │   │  │ EF → PG (B)     │  │
              │  └────────┬────────────┘  │   │  └────────┬────────┘  │
              │  ┌────────▼────────────┐  │   │  ┌────────▼────────┐  │
              │  │ NATS LEAF NODE       │◄─┼───┼──│ NATS LEAF NODE  │  │
              │  │ vanan.{cell}.* local │  │   │  │                 │  │
              │  └────────┬────────────┘  │   │  └─────────────────┘  │
              │  ShopERP ×N :5003        │   │  ShopERP ×N :5003     │
              │  Voice replica :5070     │   │  Voice replica        │
              │  MediaMTX origin (live)  │   │  MediaMTX origin      │
              │  TenantAI :5060 (PG+vec) │   │  TenantAI (PG+vec)    │
              └──────────┬───────────────┘   └──────────┬────────────┘
                         │                              │
              ═══════════╧══ NATS SUPER-CLUSTER ════════╧════════════
              (gateway federation — built-in NATS feature, no custom code)
                         │
        ┌────────────────▼─────────────────────────────────┐
        │        GLOBAL CONTROL PLANE (1 site)              │
        │  • Cells/Regions registry (NEW — generalize        │
        │    ShopInstances lên 1 tầng)                       │
        │  • Tenants + Users + ShopInstances (master)        │
        │  • Metering :5050 — ledger duy nhất, append-only   │
        │    (ingest qua JetStream buffer, KHÔNG sync HTTP)  │
        │  • ATRS :5080 — trust & recovery (op hiếm)         │
        │  • Directory master → replicate read-only → cells  │
        └───────────────────────────────────────────────────┘
            ▲
   Crawler (worker) → đăng ký vào cell của tenant đích
```

## 4. Cell Registry & Routing — data model

Bảng mới (Gateway PG control plane, `TenantId = Guid.Empty` platform-level):

```csharp
public class Cell : BaseEntity            // TenantId = Empty (platform entity)
{
    public string Code        // "north", "south", "central"…
    public string NatsLeafUrl // nats://leaf-a.internal:4222
    public string ApiBaseUrl  // https://api-north.khachvip.online
    public CellStatus Status  // Provisioning | Active | Draining | Decommissioned
}
```

Thêm cột vào bảng có sẵn:

| Entity | Cột mới | Semantics |
|---|---|---|
| `ShopInstance` | `CellId` (FK → Cell) | ShopERP VPS này thuộc cell nào — quyết định NATS leaf nó subscribe |
| `Tenant` | `CellId` (FK → Cell) | Home cell của tenant — orders/accounting/loyalty-write của tenant này xử lý trong cell |
| `CellId` trên Tenant | indexed | Resolve tenant → cell là lookup PK-indexed, không scan |

**Routing — v1.7 đính chính cơ chế (đối chiếu codebase):**

Routing key được **bake vào outbox row lúc enqueue** (`OutboxMessage.RoutingKey` = ShopInstanceId — đã có từ Phase 3), `NatsSyncWorker` poll outbox và publish subject `vanan.cloud.order.created.{shopInstanceId}` — KHÔNG tồn tại component `OrderSyncPublisher`, cũng không có "resolution ở publish path". NATS leaf/supercluster là **interest-based**: publisher chỉ publish vào leaf local, message tự chảy tới leaf nào có subscriber interest — không cần resolve `CellId` để "address" message tới cell đích.

→ Code change thật còn nhỏ hơn v1.0 tưởng: publish path KHÔNG đổi gì. Chỉ cần (a) ShopERP cell X connect leaf cell X + subscribe đúng subject (đã làm hôm nay), (b) federation interest propagation là việc của NATS. `CellId` trên ShopInstance phục vụ provisioning/config (connect leaf nào), KHÔNG nằm trên data path. Subject format `vanan.cloud.order.created.{shopInstanceId}` giữ nguyên.

**Buyer roaming:** buyer đi tỉnh khác vẫn hit cell bất kỳ qua GeoDNS, nhưng order của tenant X luôn ghi ở home cell của X (API call forward liên-cell hoặc PWA resolve đúng `api-{cell}` cho tenant đó — xem §7). Loyalty balance = global-readable.

## 5. NATS federation — leaf nodes + super-cluster

Đây là phần "sáng tạo rẻ" nhất: dùng **NATS built-in topology**, không custom bridge.

```
CELL A leaf                    HUB (super-cluster)              CELL B leaf
┌──────────────┐    ┌──────────────────────────────┐    ┌──────────────┐
│ nats-server  │◄───│ nats cluster (3 nodes, TLS)  │───►│ nats-server  │
│ (leaf node)  │    │ + JetStream (cross-cell      │    │ (leaf node)  │
│              │    │  durable streams)            │    │              │
│ local pubs   │    │                              │    │ local pubs   │
│ queued khi   │    │                              │    │ queued khi   │
│ mất link     │    │                              │    │ mất link     │
└──────────────┘    └──────────────────────────────┘    └──────────────┘
```

- **Leaf node per cell:** mất kết nối hub → cell vẫn hoạt động local (order nội cell không đứt); link có lại → flow tiếp.
- **Subject flow:** routed subjects `vanan.cloud.order.*.{shopInstanceId}` chỉ cần đến leaf của cell đích → federation route. `vanan.shoperp.*` (edge→cloud) publish qua leaf → hub → control-plane consumer.
- **JetStream ở hub** cho cross-cell durable events: metering usage events, tenant replication, audit. Semantics at-least-once → **idempotency bắt buộc ở mọi consumer** (đã có pattern Idempotency-Key ở metering/topups — tái dùng).
- **Cell-local events KHÔNG lên hub:** `order.status.changed` trong-cell, SignalR fanout — giữ local leaf để giảm WAN traffic.
- **V1.7 — security gap hiện trạng (đối chiếu codebase):** NATS production hôm nay là single server **không auth, không TLS, không accounts**, port 4222 expose (`docker-compose.yml`). Federation qua internet bắt buộc TLS + credentials/accounts/permissioning TRƯỚC — đây là re-architecture bảo mật thật sự, KHÔNG phải "config built-in bật lên". Cost này phải nằm tường minh trong P-5 runbook (§14.3) và scope của P1. **Spec tập trung ở §5.1.**

### 5.1 NATS security & federation trust architecture (v1.8 — consolidated)

Gom một chỗ (trước rải rác §5/§13/§14.3) — đây là workstream bắt buộc của P1, không phải việc phụ:

| Tầng | Hiện trạng | Mục tiêu khi federation |
|---|---|---|
| Transport | plain `nats://`, port 4222 expose public | TLS bắt buộc mọi leaf↔hub + client↔hub; cert per cell; hub reject non-TLS |
| AuthN | không auth — ai connect cũng được | User/pass hoặc nkey/JWT per component; creds nằm trong secrets convention `CELL_{CODE}_ENV_BUNDLE` (§14.4) |
| AuthZ | không accounts — mọi subject đều thấy | Accounts tách: `CELL` account (leaf traffic — giới hạn subjects `vanan.cloud.*`/`vanan.shoperp.*` cần thiết) vs `CTRL` account (control-plane JetStream metering/audit) — leaf KHÔNG được subscribe/publish ngoài phạm vi cell |
| JetStream | single-node `-js` store local | quorum 3-node khi cell-2 live (§13.5); export/import stream scoped theo account |
| Monitoring | `/varz` cơ bản trên 127.0.0.1 | leaf connection status + RTT + pending per leaf → alert leaf disconnect >N phút; stream lag alert theo §13.3 |
| Rollback/recovery | — | leaf misconfig/mất creds → cell degrade local-only (đúng §13.2 — không gãy business local); runbook revoke + rotate creds cho compromise scenario |

**Lưu ý cost:** P1 không chỉ "bật leaf node" — workstream security này chiếm phần lớn effort và phải xong TRƯỚC khi leaf đầu tiên connect hub qua internet. Migration path: bật TLS+auth trên bus hiện tại TRƯỚC (rolling, không downtime nhờ reconnect), rồi mới dựng hub/leaf — đừng gộp 2 thay đổi vào 1 cutover.

## 6. Chiến lược từng thành phần (per-service plug-in)

| Service | Cell strategy | Code change cần |
|---|---|---|
| **Gateway** | 1 instance (sau đó N replicas) per cell. Stateless + cell-scoped connstring → **cùng image, khác env** (`CELL_ID`, PG conn, NATS leaf URL) | `CellId` resolution trong publish path; cell-config bootstrap |
| **PostgreSQL** | Primary per cell + read replica. Orders partition theo tháng khi >50M rows/cell. **Schema version lock-step** giữa cells (deploy train) | Migration phải chạy all cells trong cùng release |
| **SignalR** | Redis backplane **per cell** — realtime là tenant-scoped nên fit cell boundary tự nhiên. Sticky session theo cell | **Backplane là net-new** (hiện `AddSignalR()` trần, không có backplane — v1.7); không có cross-cell groups |
| **KhachLink** | PWA static → **CDN hoàn toàn**. `region.json` discovery: service worker resolve `api-{cell}` base URL theo tenant/domain | API base resolution động (hiện hardcode 1 base) |
| **ShopERP** | **Không đổi** — vốn đã plug-in; giờ bind `SHOP_INSTANCE_ID` + `CELL_ID` | Chỉ env/config |
| **Livestream** | MediaMTX **origin per cell** (seller RTMP → origin của home cell); viewer HLS qua **CDN edge pull**. Số origin cần = concurrent publishers, KHÔNG phụ thuộc viewers | Origin registration trong `LivestreamSession` (originUrl per session) |
| **Voice** | Bearer-token, stateless → replica per cell (hoặc global N+1 trước mắt) | Token verify phải cross-cell (shared signing key) |
| **Metering** | **Giữ global single ledger** — append-only, low QPS. Đổi ingest: caller → JetStream stream `metering.usage` → metering consume async (giữ `POST /v1/usage/events` làm fallback). Rate-card/wallet read vẫn sync fail-open | `IMeteringClient` giữ nguyên contract; thêm async publisher path |
| **ATRS** | Global 1 chỗ + read replica — recovery op hiếm | Không |
| **TenantAI** | Per-cell: PG+pgvector + knowledge scoped theo tenant — natural fit | Đăng ký cell khi provision |
| **Directory** | Master global + **replicate read-only xuống cells** (public listing query local, latency thấp) | TenantSyncSubscriber mở rộng → DirectorySyncWorker |
| **Crawler** | Assign cell theo tenant đích của crawl job | `CELL_ID` env per worker |

## 7. Routing & discovery — buyer tới đúng cell

```
Buyer mở PWA (CDN global, shell giống nhau mọi vùng)
   │
   ▼ GET /region.json (CDN-cached)  hoặc resolve theo tenant domain
   │
   ├─ buyer chưa chọn shop  → default cell theo GeoDNS/latency
   └─ buyer đã chọn shop T  → Tenant.CellId → api-{cell}.domain.com
   │
   ▼ PWA pin apiBase vào service-worker storage
   │
   ▼ mọi API call → gateway của cell đúng (SignalR, orders, catalog)
```

- **GeoDNS** cho entry mặc định (GCP Cloud DNS routing policies).
- **Tenant custom domain** (directory/shop storefronts) → DNS CNAME tới cell nginx của home cell — provision domain = ghi CellId.
- Khách "roaming" (đi tỉnh khác): PWA đã pin cell của shop → không đổi. Order của shop luôn trong home cell — đúng semantics.

## 8. Data ownership & replication matrix

| Data | Cell-local | Global-master | Replicate xuống cell |
|---|---|---|---|
| Orders, OrderItems, status | ✅ home cell | — | — |
| AccountingEntry | ✅ home cell — Mức-1: có thể tách sang accounting DB riêng (§16.9) | — | (ETL nightly → warehouse) |
| Products/Inventory (SQLite) | ✅ ShopERP | — | — |
| Tenants, ShopInstances, Cells | — | ✅ control plane | ✅ read-only (routing cache) |
| Users/auth | — | ✅ | token verify local (shared key) |
| Loyalty wallet/points | write ở home cell | balance global-readable | ✅ read replica |
| FeaturedProducts, Directory listing | — | ✅ | ✅ read-only |
| Metering ledger | — | ✅ single | wallet read cache 30s (đã có) |
| Livestream sessions | metadata: home cell; media: origin cell | — | session listing global |

## 9. Failure & consistency semantics

- **Cell outage:** tenant của cell đó gián đoạn; cell khác không ảnh hưởng. **Đây là ROI lớn nhất của kiến trúc** — blast radius = 1 vùng thay vì quốc gia. **V1.7 đính chính:** "POS offline-first" chỉ đúng cho xem menu/kitchen/products local (SQLite replica) — **tạo đơn mới khi mất kết nối cloud chưa được chứng minh** (Option C: Gateway là order creator, order tạo server-side ở PG); phải verify path staff-POS tạo đơn trước khi dựa vào claim này.
- **Cross-cell events:** eventual consistency, at-least-once → mọi consumer idempotent (dedupe key — tái dùng pattern `Idempotency-Key`).
- **Order write:** single-writer trong home cell — strong consistency như hiện nay, không distributed transaction.
- **Tenant move cell / split cell-0 (v1.5 — spec chi tiết, op khó nhất toàn proposal):**
  1. `Draining`: cell nguồn ngừng nhận write mới cho tenant (reject `421` theo §15.6)
  2. **Fencing token:** tenant-row `WriterEpoch` bump — mọi write kèm epoch, epoch cũ → reject (chặn writer zombie sau cutover)
  3. Flush outbox hoàn tất: verify `pending=0` cho tenant scope (đo, không giả định)
  4. Export/import tenant scope theo **batch nhỏ** (orders → entries → inventory → audit) + **dual-run verification**: count + checksum/SUM per bảng nguồn↔đích; lệch → abort, không `Active`
  5. Re-point: `Tenant.CellId` update + routed subjects/apiBase đổi; pending events trong stream replay vào cell đích
  6. `Active` tại cell đích; cell nguồn giữ read-only snapshot đến hết retention (đối soát)
  - KHÔNG auto-migrate; split cell-0 chạy theo batch tenant + rollback plan per batch.

## 10. Phased roadmap

| Phase | Nội dung | Trigger/done-when |
|---|---|---|
| **P0 — nền (rẻ, không risk)** | `Cell` table + `CellId` trên `ShopInstance`/`Tenant` (default = cell-0 "national"); CDN cho KhachLink PWA; MediaMTX HLS qua CDN edge; telemetry đo QPS/connection per component | Trước khi ký tỉnh thứ 2 |
| **P1 — cell thứ 2 pilot** | Provision Cell B (một tỉnh mới onboard thẳng vào cell B); NATS leaf + federation; Gateway replica image; đo end-to-end | Cell B nhận ≥1 tỉnh production, RV pass 5-layer |
| **P2 — control plane** | Cells registry admin UI; provisioning template (compose bundle + script); tenant→cell routing resolution hoàn chỉnh; lock-step deploy pipeline | Provisioning cell mới < 1 ngày, tài liệu hóa |
| **P3 — metering async ingest** | JetStream `metering.usage` stream; caller fail-open giữ nguyên | Trước khi tổng tenant >500K |
| **P4 — cell 3 + split** | Thêm cell theo ngưỡng (~1.5M tenant/cell HOẶC PG write IOPS >60% HOẶC SignalR conn >50K/cell) | Capacity-driven, không theo lịch |

## 11. Sizing ước lượng (order-of-magnitude)

Giả định 4M tenants, ~5% shop active/ngày, ~10 orders/shop-active/ngày → ~2M orders/ngày ≈ 25 orders/s trung bình, peak ×10 ≈ **250 orders/s** toàn quốc → per cell (3 cells) ~80–100 orders/s peak: **1 PG primary + 1 replica per cell là đủ thoải**. SignalR concurrent (kitchen/POS + buyer tracking): đếm theo tenant active — 3 cells → ~30–50K conn/cell: 1 Redis backplane + 2–3 SignalR replicas/cell.

| Phase | Infra estimate |
|---|---|
| Hiện tại (1 tỉnh) | 8 VPS như hiện trạng |
| 3 cells | ~3× data-plane (GW+PG+ShopERP+NATS leaf+Redis) + 1× control plane ≈ **20–24 VPS** — KHÔNG phải 40× |
| Livestream | origin per cell (e2-small) + CDN — viewer scale "free" qua edge |

## 12. Risks & open questions

| Risk | Mitigation |
|---|---|
| PG schema drift giữa cells | Deploy train lock-step: migration chạy all cells trong 1 release; CI check `schema_version` parity |
| NATS federation msg loss | JetStream cho cross-cell durable; at-least-once + idempotent consumers; chaos-test leaf disconnect |
| ~~Buyer roaming loyalty~~ (v1.3 — addressed) | §15: event-sourced eventual + bounded overspend; `LoyaltyEvent` log + materialized view per cell; double-spend bound bằng HARD_CAP + velocity flag |
| Tenant đổi cell | Manual `Draining` procedure (§9) — accept là op hiếm, không auto |
| ~~Compliance kế toán/thuế liên cell~~ (v1.4 — addressed) | §16: CellId gắn pháp nhân/MST; sequence per MST; HKD máy-tính-tiền local queue; ETL đối soát; data residency = open question còn lại |
| 1 PG per cell vẫn là SPOF trong cell | PG HA (replica + failover) khi cell >500K tenant; trước đó chấp nhận + backup |
| ~~Control plane = SPOF toàn quốc~~ (v1.1 — addressed) | §13.1 small-cluster multi-AZ + §13.2 degradation matrix |
| ~~Metering async chưa spec~~ (v1.1 — addressed) | §13.3 pipeline + DLQ; §13.4 bounded overspend + reconciliation |
| ~~v1.4 residual spec gaps~~ (v1.5 — addressed) | §15.2 ordering=stream-seq (không dùng edge clock cho semantics); §15.3 `WalletOverdraft` ledger riêng (không trộn `UnpaidCredits`); §15.4 snapshot+resync; §13.4 reserve→measuredInFlight; §13.3 schema versioning; §16.2 sequence atomicity; §16.5 PIT cutoff; §9 cutover fencing+dual-run; §13.5 HA staging |
| Accounting DB split gãy cross-context joins (runtime, không compile-time — cùng EF model) | §16.9 preconditions — audit joins + `SUM_ACCOUNT` formulas TRƯỚC khi trỏ `ACCOUNTING_CONNECTION_STRING` |
| ~~Spec sai sự thật/cơ chế so với codebase~~ (v1.7 — addressed) | `Order.ShopInstanceId` không tồn tại → Outlet entity + `Order.OutletId` là prerequisite (§16.4); ShopInstance≠branch (§16.1); Redis backplane + BigQuery/ETL = net-new, không phải có sẵn (§1/§6/§16.5); NATS interest-based không cần routing resolution (§4); NATS zero-security scaffolding (§5); POS offline creation chưa chứng minh (§9) |
| Báo cáo thuế đa-tỉnh blocked bởi Domain model | Không có branch/outlet concept nào trong data model — phải qua Gate 5 trước khi §16.4 implement được |
| Seed data tenant→cell khi split cell-0 | Tenant có sẵn gán `CellId` theo địa lý; tenant chưa rõ → cell mặc định, move sau |

**Open questions (cần quyết trước P1):**
1. ~~Forward liên-cell cho API nào?~~ **RESOLVED v1.3 (§15.6):** REJECT `421` + `X-Cell-ApiBase` re-pin — không silent forward.
2. ~~Cross-cell reporting/consolidated accounting~~ **RESOLVED v1.4 (§16.5):** ETL nightly → warehouse, không query liên cell online.
3. Metering wallet tenant có di chuyển theo cell không? — đề xuất: KHÔNG, wallet global by design.
4. ~~Data residency~~ **RESOLVED v1.8 (§16.7):** ưu tiên VN cho accounting/PII nếu cost hợp lý, không hard-block; data plane tiếp tục GCP Singapore.

## 13. Deep-dive v1.1: Control Plane HA & Metering Async

> Bổ sung sau phản biện v1.0 — fix 3 lỗ hổng: (a) Control Plane "1 site" = SPOF toàn quốc, (b) Metering async chưa spec DLQ/backpressure/đối soát, (c) graceful-degradation semantics chưa định nghĩa.

**Staging note (v1.5):** diagram dưới là **trạng thái đích** khi đã multi-cell. Ngày-1 (1 cell): PG async standby + manual failover (RPO ~phút) là đủ — không mua quorum cluster trước khi có traffic tương xứng (phản biện D2).

### 13.1 Control Plane — thành phần & phân loại tải thật

Phản biện đúng khi chỉ ra "1 site" là SPOF, nhưng cần đính chính tải để không over-provision:

| Sub-component | Tải thật | Vì sao |
|---|---|---|
| Cells/Tenants/ShopInstances registry | Rất thấp (write hiếm); read cao nhưng **cacheable** | Cells đã replicate registry xuống local (TenantSyncSubscriber pattern) → routing lookup hit cell-local copy, chỉ miss mới lên control plane |
| Auth token verify | ~0 lên control plane | JWT verify = local (shared signing key) — phản biện đánh giá cao phần này |
| User/tenant config lookup | Trung bình, cacheable 30–300s | Read replica per cell + TTL cache — đã có trong matrix §8 |
| Metering ledger write | Thấp–trung bình | Chỉ ghi **metered ops** (AI tokens, livestream phút, phí nền tảng) — KHÔNG phải 250 orders/s |
| ATRS | Rất thấp | Recovery op hiếm by nature |
| Onboarding/admin writes | Thấp | Tenant mới, cell provision, topup confirm |

→ **Vấn đề thật là HA & graceful degradation, không phải QPS.** Control Plane được thiết kế như "small-cluster, multi-AZ" chứ không "1 VPS":

```
CONTROL PLANE (small cluster, 3 nodes cross-zone — KHÔNG 1 VPS)
┌─────────────────────────────────────────────────────────────┐
│ nginx/internal LB                                            │
│ ┌───────────┐ ┌───────────┐ ┌───────────┐                   │
│ │ Metering  │ │ Metering  │ │ ATRS      │  ← stateless API  │
│ │ API ×2    │ │ API       │ │ API ×2    │    replicas        │
│ └─────┬─────┘ └─────┬─────┘ └─────┬─────┘                   │
│       └─────────────┼─────────────┘                          │
│                     ▼                                        │
│        ┌─────────────────────────┐                           │
│        │ Control-plane PG        │  Patroni-style failover   │
│        │ primary + sync standby  │  (Tenants/Cells/          │
│        │ + async replica         │   ShopInstances/metering) │
│        └─────────────────────────┘                           │
│        NATS hub cluster ×3 + JetStream (RAFT quorum)        │
└─────────────────────────────────────────────────────────────┘
```

- API tiers (metering, ATRS, registry admin) = stateless → N replicas sau LB.
- Stateful phần duy nhất = control-plane PG → primary + **sync standby** (auto-failover, RPO≈0) + async replica cho read/backup.
- NATS hub = 3-node cluster + JetStream quorum — mất 1 node không đứt federation.

### 13.2 Graceful degradation matrix — control plane sập thì sao?

| Control plane down | Cell vẫn hoạt động | Degrade/fail |
|---|---|---|
| Registry read | ✅ cell-local replicated copy (TenantSync/TenantSyncSubscriber data đã ở cell) | Stale OK — tenant profile thay đổi chậm đồng bộ |
| Routing resolve (ShopInstance→Cell) | ✅ cached trong cell | Chỉ entity MỚI provision trong lúc sập mới miss |
| JWT verify | ✅ local | — |
| Metering balance check | ✅ fail-open = allow (đã là design hiện tại) | Overspend có biên — xem §13.4 |
| Metering usage ingest | ✅ buffered: leaf NATS queue hoặc outbox local → replay khi hub up | Ledger lag — chấp nhận |
| Onboarding tenant mới | ❌ fail (global op) | Chấp nhận — op hiếm, retry sau |
| Cell provision/drain | ❌ fail (admin op) | Chấp nhận |
| Topup confirm (admin) | ❌ fail | Chấp nhận — retry |
| Cross-cell order delivery | ⚠️ leaf-buffered | NATS leaf queue giữ message, deliver khi link up |

**Nguyên tắc:** mọi thứ buyer/staff-facing phải degrade, chỉ admin/onboarding mới hard-fail. Đây là lý do control-plane HA chỉ cần "small cluster" chứ không cần chạy đua 5-nines.

### 13.3 Metering async ingest — pipeline đầy đủ

```
Caller (ShopERP/Gateway/Directory per cell)
  │ MeteringApiClient — contract GIỮ NGUYÊN (sync check fail-open)
  │
  ├─ path 1 (sync, hiện tại): GET /v1/wallets/check → advisory only
  │
  └─ path 2 (async, mới): usage event → local Outbox entry
         │  (tái dùng Outbox pattern đã có — cùng tx với business write,
         │   zero-loss khi caller crash giữa chừng)
         ▼
   NatsSyncWorker/publisher → JetStream stream METERING_USAGE (hub)
         │  subject: metering.usage.{callerId}
         │  msg: {eventId=IdempotencyKey, tenantId, serviceCode,
         │        quantity, occurredAtUtc, cellId}
         ▼
   Metering ingest consumer (batch ≤500, cùng tx)
         │  dedupe (CallerId,IdempotencyKey) unique index — replay an toàn
         │  resolve rate @ occurredAtUtc → deduct → dư → UnpaidCredits
         │  ack → xóa khỏi stream
         ▼
   max-deliver (vd 8 lần) fail → DLQ subject metering.usage.dlq
         → alert + reconcile console (admin)
```

**Backpressure & overflow:**

| Tầng | Cơ chế |
|---|---|
| Caller | Outbox local (SQLite/PG) — unlimited growth? Không: outbox retention + alert khi backlog > N. Worker publish có rate-limit, không block business write |
| JetStream stream | `MaxMsgs/MaxBytes/MaxAge` cấu hình rõ (vd 10M msg / 7 ngày); stream full → publish fail → event nằm lại outbox caller (đã durable) → retry |
| Consumer | Batch size cap; lag metric `num_pending` → alert ngưỡng (vd >50K pending = trang vàng, >500K = đỏ) |
| DLQ | `metering.usage.dlq` — msg vào đây = poison (bad payload/schema) → alert, manual replay sau fix; KHÔNG auto-drop |
| Schema (v1.5) | Payload `version` field bắt buộc; contract test producer↔consumer trong CI; consumer gặp unknown-version → DLQ, không crash-loop |

### 13.4 Balance consistency khi deduct bất đồng bộ — bài toán thật

Async ingest nghĩa là **balance lag** — deny gate không bao giờ perfect. Spec rõ:

1. **Check = advisory, Enforcement = eventually-consistent.** `GET /check` trả balance có thể stale tối đa = ingest lag + 30s client cache. Chấp nhận **bounded overspend**.
2. **Bound overspend bằng measured in-flight (v1.5 — KHÔNG caller-reserve):** deny check dùng `balance − measuredInflight`, với `measuredInflight` = metric **thụ động** đo từ stream lag/consumer position + client-side recent-sent estimate. Đính chính phản biện: caller-reserve (giữ chỗ + expiry 5 phút) tạo **phantom-lock** khi caller crash giữa chừng → deny oan giao dịch hợp lệ — KHÔNG dùng. Reserve tường minh chỉ chấp nhận nếu có release-explicit + heartbeat + TTL, và vẫn không khuyến nghị.
3. **Ledger vẫn là truth:** ingest `applied = min(required, balance)` → dư vào `UnpaidCredits` — giữ nguyên semantics hiện tại, chỉ là phần "dư" có thể lớn hơn khi lag. UnpaidCredits > ngưỡng → auto-deny tenant đó (escalating enforcement).
4. **Reconciliation job:** daily per-cell — đối chiếu count + sum events caller-báo vs ledger-nhận; mismatch >0.1% → report admin. Đây là đối soát kiểm toán, không phải online path.
5. **Ingest lag SLO:** p99 < 60s bình thường; lag >5 phút → cảnh báo ops (giờ cao điểm hub backlog).

### 13.5 Thứ tự ưu tiên khi implement mảng này

1. P0: control-plane PG **async standby + manual failover** (RPO ~phút — đủ cho giai đoạn 1-cell; v1.5 staging theo phản biện D2: KHÔNG mua Patroni quorum trước traffic); NATS hub 3-node chỉ khi cell-2 provision thật
2. P1: Metering consumer qua JetStream + DLQ + lag alerts (trước 500K tenants)
3. P2: Registry read-replica xuống cells formal hóa (hiện đã có qua sync events, cần inventory + lag monitor)
4. P3: measuredInflight-based deny (bounded overspend — v1.8 sửa tên, KHÔNG caller-reserve) — tinh chỉnh sau khi đo lag thật

## 14. Cell Provisioning & CI/CD (v1.2 — gap review bổ sung)

> Phản biện vận hành: doc v1.x nói "provision cell template" nhưng chưa spec **quy trình đưa VPS mới lên chạy** lẫn **CI/CD tách luồng ra sao**. `cd-multivps.yml` hiện tại = job hardcode per VPS + secret per-VPS (`VPS_GATEWAY_HOST`, `VPS_SHOP_HOST`…) — thêm 1 cell = sửa workflow file → **vi phạm nguyên tắc plug-in**. Phần này fix gap đó.

### 14.1 Gap hiện tại

```
cd-multivps.yml (hiện tại — 8 deploy jobs hardcode)
 impact-analysis → deploy_set = [gateway, khachlink, shoperp, …, atrs]
 build-and-push (matrix per image, scoped by deploy_set)
 pre-deployment-validation (secrets check per app — hardcode)
 deploy-gateway / deploy-khachlink / deploy-shoperp / deploy-metering /
   deploy-tenantai / deploy-voice / deploy-livestream / deploy-atrs
   → mỗi job: environment production-<app>, secrets VPS_<APP>_*,
     copy compose qua SSH, compose up, smoke test
```

Cell mới theo mô hình này cần: 1 job mới + 1 environment + ≥3 secrets + 1 compose + chỉnh deploy_set — **mọi provision đều là 1 PR sửa workflow**. Sai tinh thần "thêm tỉnh = insert row".

### 14.2 CI/CD mục tiêu — 2 pipelines

```
┌─ PLATFORM PIPELINE (giữ cd-multivps.yml, phạm vi thu hẹp) ─────────┐
│ Deploy: control-plane services (registry API, metering, ATRS,      │
│ NATS hub, directory master, infra) — thay đổi hiếm                 │
└───────────────────────────────────────────────────────────────────┘

┌─ CELL PIPELINE (cd-cell.yml — MỚI) ────────────────────────────────┐
│ 1. cell-discovery job: đọc Cells registry (hoặc cells.json         │
│    trong repo khi chưa có registry API) → output JSON matrix       │
│    [{code:"north",apiBase,…}, {code:"south",…}] lọc Status=Active  │
│ 2. build-once: images đã build ở platform pipeline → promote tag   │
│    (vd :v1.2.3 → :v1.2.3-cell-deployed), KHÔNG build lại per cell  │
│ 3. deploy-cell (matrix over cells — reusable workflow_call):       │
│    environment: production-cell-${{ matrix.code }}                │
│    secrets: VPS_CELL_${{ matrix.code }}_* (naming convention)      │
│    → rsync compose bundle → compose up → smoke + RV per cell       │
│ 4. schema-parity job: assert schema_version giống nhau all cells   │
└───────────────────────────────────────────────────────────────────┘
```

**Điểm then chốt:** `strategy.matrix` generate **động** từ Cells registry → thêm cell = insert row registry (hoặc commit cells.json), workflow **không sửa**. Đây chính là "plug-in" ở tầng CI — tương tự ShopInstances cho runtime.

### 14.3 Runbook — đưa VPS mới thành cell (checklist) — **VARIANT A: cloud VPS**

> **v2.0:** runbook dưới áp cho cell trên VPS (GCP/colo). Variant B cho edge-cell (mini PC Proxmox tại site) ở **§18.10**. Cùng 1 pipeline `cd-cell.yml`, khác bước P-1..P-3 (provision + ingress) và P-8 (thêm WAN-loss drill).

```
P-1  GCP: create VPS (e2-standard-4, asia-southeast1-b, tag vanan-cell-{code})
P-2  Bootstrap script (dùng chung 1 script, giống các deploy job hiện cài
     docker-compose-plugin): docker + ufw + swap + logrotate + agent user
P-3  DNS: api-{cell}.<domain> → VPS IP; live-{cell}.<domain> nếu cell có
     MediaMTX origin (certbot init-ssl chạy 1 lần)
P-4  GH secrets (naming convention §14.4): VPS_CELL_{CODE}_HOST/USER/
     SSH_PRIVATE_KEY + CELL_{CODE}_ENV_BUNDLE (1 secret JSON gồm
     POSTGRES_PASSWORD, JWT_SECRET, NATS leaf creds…)
P-5  NATS: thêm leaf-node remote vào hub account config (hub reload —
     hoặc account dùng wildcard URL per cell nếu đã thiết kế)
P-6  Registry: INSERT Cell row (code, NatsLeafUrl, ApiBaseUrl,
     Status=Provisioning) + gán tenants/ShopInstances vào cell
P-7  Deploy: cd-cell.yml matrix pick up cell mới → copy compose bundle
     (docker-compose.cell.yml dùng env CELL_ID/NATS_LEAF_URL/…) → up
P-8  Verify: schema migration đã chạy (cell PG khởi tạo = migrate fresh),
     /health, OrderSyncSubscriber subscribe đúng routed subject,
     RV 5-layer cho cell (giống RV gateway hiện tại)
P-9  Registry: Status → Active → traffic cho phép (GeoDNS weight / PWA
     region.json thấy cell mới)
P-10 Offboard ngược lại: Status=Draining → flush outbox → export tenant
     scope → Decommissioned (chỉ khi tenant move — op hiếm)
```

### 14.4 Secrets & vars convention (bắt buộc để matrix hoạt động)

| Pattern hiện tại | Pattern cell (v1.2) |
|---|---|
| `VPS_GATEWAY_HOST/USER/SSH_PRIVATE_KEY` | `VPS_CELL_{CODE}_HOST/USER/SSH_PRIVATE_KEY` |
| `.env.gateway`, `.env.shoperp` per-VPS | `CELL_{CODE}_ENV_BUNDLE` — 1 secret JSON/cell, render thành `.env` lúc deploy (giống DEPLOY_* envs hiện tại nhưng bundle per-cell) |
| `environment: production-gateway` | `environment: production-cell-{code}` — tạo environment theo naming khi register cell (gh api, automation trong provision job) |
| `SHOP_INSTANCE_ID` env | thêm `CELL_ID` env — app resolve cell-local config qua nó |
| Compose per app (gateway/shoperp/…) | `docker-compose.cell.yml` — 1 file template duy nhất, parameter hóa hoàn toàn bằng env |

### 14.5 Deploy ordering & schema parity

- **Migration-first per cell:** cell deploy job chạy `dotnet ef database update` (hoặc migration container one-shot) **trước** `compose up` app mới — giống thứ tự EF migrations hiện hành nhưng bắt buộc per cell.
- **Parity gate:** job cuối pipeline assert `schema_version`/`__EFMigrationsHistory` mới nhất giống nhau trên mọi cell Active — lệch → pipeline fail + alert (đây là enforcement cho "lock-step" mà v1.0 nói suông).
- **Deploy train, không big-bang:** cell deploy chạy tuần tự hoặc batch nhỏ (matrix `max-parallel: 1..2`); cell đang `Draining` bị skip bởi cell-discovery filter.
- **Rollback:** giữ nguyên image-tag promotion — rollback cell X = re-deploy tag cũ cho riêng cell X (per-cell rollback, không ảnh hưởng cell khác). Schema rollback vẫn theo quy tắc expand-only (chi tiết = deep-dive migration, chưa spec trong doc này).

### 14.6 Việc phải làm ở P0–P2 cho phần này (bổ sung vào §10)

- **P0:** viết `cells.json` registry tạm (file trong repo) + bootstrap script chuẩn hóa từ các `deploy-*.sh` hiện có + secrets naming convention chuẩn
- **P1:** `cd-cell.yml` reusable workflow + dynamic matrix từ cells.json; provision cell-2 hoàn toàn theo runbook §14.3 (dogfood)
- **P2:** chuyển cell-discovery đọc từ Cells registry API (bảng `Cell` §4) + `environment` auto-create qua gh api + schema-parity gate job

## 15. Deep-dive v1.3: Consistency & Loyalty khi roaming

> Phản biện v1.0–1.1: "loyalty balance = global-readable, write ở home cell" nói suông — chưa có consistency model cho trừ/cộng điểm xuyên cell, chưa có conflict/idempotency rule, chưa có apiBase invalidation. Phần này spec đầy đủ.

### 15.1 Bài toán — wallet là entity cross-cell duy nhất

Mọi entity khác đều scope theo **tenant** → home cell rõ ràng (orders, accounting, products — clean). Nhưng `AllianceWallet`/loyalty points scope theo **customer (buyer)** — 1 ví logic xuyên nhiều tenant → **xuyên nhiều cell**. Buyer tích điểm ở shop cell Bắc, tiêu ở shop cell Nam → writes tới cùng 1 ví từ 2 cells. Đây là chỗ duy nhất phá giả định "single-writer-per-cell" — phải chọn model tường minh.

### 15.2 Model chọn — append-only event log + materialized balance

| Option | Đánh giá |
|---|---|
| Home-cell pinning + sync cross-cell call mỗi spend | ❌ Mất availability khi partition (cell A sập → buyer cell B không tiêu điểm được); latency liên vùng trên đường checkout |
| **Event-sourced eventual + bounded overspend** | ✅ Chọn — đối xứng §13.4 metering (cùng một pattern, không học model mới) |
| Hybrid sync-check + async-write | ⚠️ Phức tạp gấp đôi, lợi ích không tương xứng giá trị điểm thưởng |

**`LoyaltyEvent`** (append-only, replicate mọi cell qua super-cluster):

```
{ walletId, eventId (idempotency key), type: earn|spend|reverse,
  points, cellId (cell phát sinh), orderId?, occurredAtUtc, seq }
```

- **Deterministic ordering** = `(occurredAtUtc, cellId, eventId)` cho convergence — sum giao hoán nên tiebreak chỉ cần deterministic, mọi replica apply cùng thứ tự → cùng trạng thái cuối. **V1.5 đính chính (clock skew):** `occurredAtUtc` = audit metadata, TUYỆT ĐỐI không mang ngữ nghĩa business — ordering cho replay/gap/semantics dùng **stream/log sequence server-assigned** (JetStream seq per wallet partition), không dùng edge timestamp.
- **Balance = materialized view** — đã có sẵn mầm: `LoyaltySyncSubscriber` mirror `vanan.cloud.loyalty.changed.{deviceId}` xuống SQLite cho offline display. Mở rộng thành authoritative materializer (PG per cell).

### 15.3 Write path — spend tại cell X

```
Checkout tại cell X (shop's cell = order's cell, buyer roaming):
 1. Read cell-local materialized balance − measuredInflight
    (thụ động — cùng một cơ chế §13.4 metering, KHÔNG caller-reserve;
    v1.8 unify: toàn doc chỉ 1 pattern bounded-overspend)
    → allow nếu spend ≤ min(HARD_CAP_TX, balance − measuredInflight)
    (HARD_CAP_TX = vd 500K điểm/tx — bound worst-case overspend)
 2. Append LoyaltyEvent vào cell-local Outbox — CÙNG TX với order
    (tái dùng Outbox pattern; crash giữa chừng = zero-loss)
 3. Publish vanan.cloud.loyalty.changed.{deviceId} (GIỮ subject
    hiện tại) qua leaf → super-cluster → mọi cell materializer
 4. Materializer apply (idempotent by eventId):
    balance < 0 sau apply → `WalletOverdraft` entry (LEDGER RIÊNG —
    v1.5: KHÔNG trộn metering `UnpaidCredits` — điểm khuyến mại ≠
    công nợ phí nền tảng, sổ cái và đối soát khác nhau):
      • thu hồi bằng earn-offset — earn kế tiếp trừ overdraft trước
        khi cộng balance
      • velocity breach → fraud flag + alert ops
```

**Double-spend race** (buyer spend cùng ví ở 2 cells đồng thời trong window replicate): cả 2 optimistic pass → reconcile phát hiện balance < 0 → deficit đánh dấu trên ví + fraud flag nếu velocity vượt ngưỡng (vd >3 spends/wallet/giờ tại >1 cell). Giá trị điểm thưởng thấp → risk chấp nhận được, có cơ chế thu hồi.

### 15.4 Version counter & gap detection

- Per-wallet `Version` = số events đã apply (monotonic). Payload `loyalty.changed` mang `version` + `lastEventId`.
- Cell materializer nhận `v+2` trong khi local `v` → **gap** → pull missing events từ JetStream durable stream (replay range) — KHÔNG blind apply (ngăn lost-update lặng lẽ).
- Daily reconciliation: digest per-wallet (`Σ earn − Σ spend` vs balance materialized); mismatch → resync từ event log + alert.
- **Retention vs offline window (v1.5):** stream `MaxAge` PHẢI > max-offline-SLO của cell (cell offline 10 ngày, stream 7 ngày = mất event không replay được). Fallback bắt buộc: **balance snapshot per-cell định kỳ** (daily checkpoint → stream `loyalty.snapshot`) — resync = snapshot gần nhất + replay events sau đó, không cần toàn bộ history.

### 15.5 Refund / hủy đơn

Reversal event append-only negates event gốc — đối xứng pattern `CreateReversalEntry` của AccountingEntry. Refund phát sinh ở cell khác vẫn áp vào cùng wallet event log — không cần order phải "về" cell gốc.

### 15.6 PWA apiBase pinning & invalidation (roaming UX)

- Pin apiBase **theo shop** (shop→home cell), không theo vị trí buyer.
- `region.json` versioned; client kèm version trong apiBase pin.
- Gọi nhầm cell → **reject rõ ràng** `421 Misdirected Request` + header `X-Cell-ApiBase` đúng → client re-pin. **Quyết định: REJECT, không silent forward** (forward chéo = latency liên vùng + vòng lặp lỗi khó debug) — trả lời Open Question 1.
- Stale pin tự sửa qua TTL + version check mỗi app-start; không cần push invalidation.

### 15.7 Ước lượng tải loyalty

Events/wallet/day ~ vài chục → 2M orders/day (§11) → loyalty events subset đó, ~50–200 events/s peak toàn quốc → materializer batch insert nhẹ; replicate ~KB-level/event — không phải bottleneck. Bottleneck thật = **số distinct wallets** (memory index) — partition materializer theo walletId hash nếu >10M active wallets.

## 16. Deep-dive v1.4: Compliance — kế toán/thuế/hóa đơn điện tử liên cell

> Phản biện D: doc chưa đụng tới pháp lý VN — khai thuế theo **pháp nhân (MST)** không theo cell, chứng từ/hóa đơn sequence, HKD 2026, retention. Phần này spec — và nó back-feed vào §4 data model.

### 16.1 Nguyên tắc then chốt — CellId gắn với PHÁP NHÂN, không gắn điểm bán

Sửa nghĩa `Tenant.CellId` (§4): CellId của tenant = **cell của đơn vị kế toán/pháp nhân (mã số thuế)**, KHÔNG phải cell của địa điểm vật lý.

- Mọi `AccountingEntry`, chứng từ, hóa đơn của 1 MST sống trong **đúng 1 cell** → chuỗi chứng từ sequential + single-writer giữ nguyên, không cần distributed numbering.
- **V1.7 đính chính (đối chiếu codebase):** `ShopInstance` là **infrastructure** — `Tenants.ShopInstanceId` là FK 1-1 gán tenant vào đúng 1 server ShopERP, KHÔNG phải entity chi nhánh. Data model hiện **không có khái niệm chi nhánh/điểm bán nào** — v1.4 mô tả "chi nhánh = ShopInstance ở cell khác" là sai khái niệm. Muốn hỗ trợ MST đa-điểm-bán cần entity mới (vd `Outlet`/`Branch` thuộc Tenant, có địa bàn tỉnh/thành) — Domain work, Gate 5 — và đó là **prerequisite** của §16.4, không phải "đã có sẵn".
- Khi có Outlet: điểm bán ở tỉnh khác vẫn ghi sổ về home cell của pháp nhân (single-writer per MST giữ nguyên); kitchen/POS của điểm bán nhận routed delivery bình thường. Pháp nhân mở rộng sang tỉnh khác → KHÔNG cần tách cell; chỉ khi tách thành pháp nhân độc lập hạch toán mới cần `Draining` (§9) — đúng tinh thần "op hiếm".

→ Giải quyết tension của phản biện: mô hình kinh doanh biến động (mở thêm chi nhánh) **không** bắt migrate cell; CellId cứng theo MST vẫn đúng vì ranh giới kế toán = ranh giới pháp nhân.

### 16.2 Số chứng từ & ký hiệu hóa đơn — sequence allocator per MST

- Chứng từ (`Số CT` trên sổ) + ký hiệu/số hóa đơn phải **gap-free per MST** — single-writer home cell cho phép sequence allocator tại chỗ (bảng `VoucherSequence` per TenantId+VoucherType+Year — đã có sẵn trong voucher framework, increment + retry-on-conflict; v1.7 sửa tên đúng).
- **Atomicity (v1.5):** cấp số PHẢI trong cùng tx với ghi chứng từ — không pre-allocate ngoài tx (crash/retry giữa chừng = nhảy số); insert-conflict → retry trong tx; `Draining` freeze sequence theo bộ sổ; mọi gap phát hiện (số cấp mà không ghi) PHẢI có audit log giải trình — chứng từ không được trùng/lệch so với HĐĐT đã phát hành gửi CQT.
- **Block-allocation fallback** (spec sẵn, chưa cần): nếu tương lai 1 MST thật sự ghi sổ từ 2 cells, mỗi cell được cấp block số riêng (cell A: 1–1M, cell B: 1M–2M theo năm/kỳ) → vẫn gap-free theo pháp nhân, không bao giờ interleave allocator online.
- Rule bất biến: **không reuse số** — chứng từ hủy để trống (ghi "hủy"), không xóa (đồng nhất với append-only).

### 16.3 Hóa đơn điện tử (EInvoice multi-provider module đã có)

- Issuance path **không đổi**: tenant → home cell → provider (GDT/qua TCTN) — provider call là external HTTP, chạy từ cell nào cũng được; `MCC`/mã CQT trả về lưu tại home cell (idempotent by invoiceId).
- **HKD 2026 — hóa đơn từ máy tính tiền:** ShopERP POS đóng vai máy tính tiền cho HKD doanh thu ≥1 tỷ → phát hành tại thời điểm bán. Cell degrade/mất mạng provider → **local outbox queue** + timestamp phát hành = giờ thực tế, submit CQT khi link phục hồi theo thời hạn quy định — ghi rõ `IssuedAt` vs `SubmittedAt` để đối chiếu với CQT.
- `EInvoice_Auto_Export_Enabled` + periodic export giữ nguyên per tenant.

### 16.4 HKD vs doanh nghiệp — báo cáo theo địa điểm kinh doanh

- `Tenant.Type`/`AccountingStandard` đã phân biệt HKD/doanh nghiệp (HtxProfileService) — cell model không đổi.
- **Vấn đề thật:** MST có điểm kinh doanh ở N tỉnh → báo cáo nộp **chi cục thuế từng tỉnh** → orders/entries cần phân chia theo điểm bán. **V1.7 đính chính:** `Order.ShopInstanceId` **KHÔNG tồn tại** — claim v1.4 "đã có cột sẵn, không cần field mới" là sai (`ShopInstanceId` chỉ có trên `Tenants` làm server-FK và `OutboxMessage.RoutingKey` transient). Đối soát theo điểm bán đòi hỏi Outlet entity (§16.1) + `Order.OutletId` snapshot lúc tạo đơn — Domain work, Gate 5, **prerequisite** trước khi báo cáo đa-tỉnh chạy được.
- Thu khác liên cell: **PIT khấu trừ hoa hồng salesman** (>100tr/năm) — salesman có thể bán xuyên cell → commission ledger phải aggregate theo `salesmanId` ở ETL (§16.5), không thể chỉ dựa cell-local.

### 16.5 Consolidation — báo cáo thuế/báo cáo tổng hợp liên vùng

```
Cells ×N ──ETL nightly──▶ Warehouse (**net-new 100%** — v1.7 đính chính: không có
                            BigQuery/ETL pipeline nào trong codebase hiện nay;
                            chọn engine khi implement, đừng giả định đã có)
   • orders, accounting_entries, invoice, commission ledger
   • dedupe by Id + incremental theo EntryDate/CreatedAt
   • báo cáo thuế/CTGS/VAT/PIT/tổng hợp query TỪ ĐÂY
```

- **Quyết định: báo cáo liên vùng từ warehouse, KHÔNG query liên cell online** — trả lời Open Question 2. Online cross-cell query = latency + coupling, chỉ dùng khi bất đắc dĩ (admin debug).
- Cell-local báo cáo thuế cho 1 MST vẫn đọc trực tiếp home cell (đủ nhanh, đủ fresh).
- **PIT/tax cut-off (v1.5):** khấu trừ/quyết toán KHÔNG chỉ dựa ETL chạy trôi — cần **controlled period-close snapshot** (đối xứng period-closing workflow hiện có): chốt số liệu theo kỳ + đối chiếu chứng từ gốc (commission entries ↔ orders ↔ payment events) trước khi xuất tờ khai. ETL mismatch tại thời điểm chốt → block kê khai, giải trình trước.

### 16.6 Retention, audit trail & tax inspection

- Sổ kế toán lưu ≥10 năm theo Luật Kế toán → cell phải có **archive path độc lập VM**: backup PG per cell → bucket archive (immutable retention policy); cell decommission KHÔNG được mất dữ liệu sổ.
- Export cho thanh tra thuế = **per-MST full extract** (entries + chứng từ + hóa đơn + audit trail `IAuditTrailService` đã có) — spec endpoint admin export theo TenantId, verifiable (đếm được, đối chiếu được với ledger).
- `AccountingEntry` immutable + reversal giữ nguyên qua replication — event sync chỉ copy, không transform giá trị.

### 16.7 Data residency — DECIDED v1.8 (ưu tiên VN, không hard-block)

**Quyết định owner (2026-12):** ưu tiên trong nước cho sổ kế toán/HĐĐT/PII **nếu chi phí hợp lý — KHÔNG phải legal hard-block**. Hệ quả:

- **Accounting DB (§16.9)** đặt VPS trong nước khi tách Mức-1 — cost-check là điều kiện duy nhất (so giá VPS VN vs GCP e2 tương đương); hóa đơn điện tử vốn đã qua provider VN nên dữ liệu HĐ nằm VN sẵn.
- **Data plane** (orders realtime, media, PWA, NATS federation) tiếp tục GCP `asia-southeast1` — latency/edge CDN quan trọng hơn; PII operational trong orders (tên/SĐT buyer) chấp nhận ở GCP, revisit nếu legal review sau này khác.
- **Không còn là P1-blocker** — downgrade thành cost-check item trong track §16.9; legal review vẫn nên làm nhưng không chặn roadmap.

### 16.8 Checklist compliance → map roadmap

| Phase | Việc |
|---|---|
| P0 | `Tenant.CellId` định nghĩa lại = cell của MST (doc §16.1); `VoucherSequence` allocator audit; ghi `IssuedAt`/`SubmittedAt` trên hóa đơn |
| P1 | ETL orders+entries+invoice+commission → warehouse; báo cáo thuế mẫu cho 1 MST đa-điểm-bán (group by `Order.OutletId` → `Outlet.ProvinceCode` — cần P0-model trước) |
| P2 | Per-MST export endpoint (thanh tra); block-allocation spec ready (chưa implement); cost-check VPS VN cho accounting (residency đã quyết §16.7 — chỉ còn so giá) |
| P0-iso (track độc lập — §16.9) | Audit cross-context joins + formulas; nếu sạch → accounting DB sang VPS riêng → cân nhắc region VN theo residency |
| P0-model (Gate 5 — v1.7) | `Outlet`/`Branch` entity + `Order.OutletId` snapshot — **prerequisite** cho báo cáo thuế đa-tỉnh §16.4; data model hiện không có branch concept nào |

### 16.9 Accounting DB isolation — Mức 1: tách VPS kế toán (v1.6, track độc lập)

**Phát biểu:** trỏ `ACCOUNTING_CONNECTION_STRING` sang PG trên VPS riêng, migrate cluster ~20 bảng accounting (`AccountingEntries`, `JournalEntries`, `AccountCharts`, `VoucherSequences`, `BankAccounts`, `OrderPayments`, `PurchaseReceipts`, `PeriodClosingStatuses`, `PendingInvoiceQueues`, `ElectronicInvoices`…). App code gần như không đổi. **Mức 2 (service riêng kiểu Metering) = DEFERRED** — chỉ khi scale/residency ép; phần đắt là ~34 consumers + UI/reporting path, không phải service host.

**Vì sao khả thi sớm — seam đã đào sẵn:**
- `IAccountingDbContext` — abstraction riêng "accounting always online" (ADR-001); ~34 consumers trong CoreHub dùng interface này, KHÔNG dùng `IVanAnDbContext` chung
- `ACCOUNTING_CONNECTION_STRING` — ShopERP đã trỏ accounting sang PG riêng (DB `vanan_accounting`), tách hẳn `ShopERPDbContext` (SQLite business)
- `EntryPostingStatus` (Pending/Posted/Failed + retry worker) — async posting machinery có sẵn
- Tiền lệ `8_Metering` — sln riêng + DB riêng + client contract (template cho Mức 2 nếu sau này cần)

**Preconditions — audit TRƯỚC khi trỏ conn string:**
1. **Cross-context LINQ joins** (`Orders`↔`OrderPayments`↔`Entries`, `PendingInvoiceQueue`, `PurchaseReceipts`) — cùng 1 EF model nên KHÔNG có lỗi compile; query trộn 2 context gãy runtime. Audit toàn bộ trước.
2. **Formula `SUM_ACCOUNT`/DataProvider** trộn dữ liệu vận hành + kế toán trong 1 phép tính → đứt nếu tách DB.
3. **Same-tx order→entry ở Gateway** — hiện cả hai context là 1 instance/1 tx. Tách DB → order viết xong entry chưa post → chuyển async posting (`EntryPostingStatuses` sẵn) + job phát hiện "order không bút toán".
4. **`PendingInvoiceQueue` degrade** khi accounting VPS rớt — HKD máy tính tiền phải queue local đúng §16.3.

**Lợi ích:**
- **Data residency (§16.7):** sổ kế toán/HĐĐT/PII đặt VPS trong nước, data-plane còn lại ở GCP → lối thoát kỹ thuật đầu tiên cho P1-blocker.
- Blast radius + backup/retention policy riêng cho sổ sách (≥10 năm — §16.6).
- Accounting thành 1 DB duy nhất → `VoucherSequence` per MST single-writer tự nhiên (§16.2), block-allocation fallback thừa, consolidation §16.5 nhẹ đi.

**Scope guard:** độc lập hoàn toàn cell timeline — làm được ngay cả khi không bao giờ có cell-2; nên làm TRƯỚC cell-2 nếu đi. KHÔNG tính vào cell rollout.

**Vì sao KHÔNG shard accounting theo cell** (v1.9 addendum — accounting là control-plane, không phải data-plane):

Sharding tồn tại để giải throughput cao + latency-sensitive + partition-tolerant. Accounting ngược hết: append-only immutable, volume nhỏ (throughput theo orders không theo tenants), correctness legal-critical (TT152: gap-free, giữ 10 năm), truy vấn cross-cutting (consolidated reporting, audit export). Ba lý do concrete:

1. **Dependency inversion:** cells chưa tồn tại (P1 trigger = tỉnh thứ 2 ký thật). Shard accounting vào cell = biến track độc lập làm-ngay-được thành hostage của toàn bộ cell program.
2. **Tenant migration thành accounting migration:** split-cell/reassign vốn đã là thao tác nguy hiểm nhất của cell design — nếu accounting nằm trong cell, mỗi migration phải lôi 10 năm sổ sách immutable/gap-free qua DB khác giữa lúc cutover. Centralized thì tenant migration không đụng accounting — data compliance-nặng nhất nằm yên ngoài mọi cutover.
3. **Giao dịch xuyên tenant:** HTX internal transactions (512/612 nội bộ) ghi entries trên sổ 2 tenants cho 1 giao dịch kinh tế; member tenants không cùng cell → sharded = distributed transaction cho bút toán legally coupled. Centralized = 1 consistency domain.

Thêm: cells dự kiến ở GCP Singapore — shard theo cell **không đạt residency VN**; ops nhân ×40 (migrations, backup retention 10 năm bắt buộc luật, monitoring).

**Trade-off thừa nhận:** centralized accounting là SPOF mới (sập thì mọi cell không ghi entries/payments). Chấp nhận vì: `EntryPostingStatus` retry machinery + invoice queue degrade có sẵn — accounting-down làm chậm ghi nhận tài chính chứ không dừng bán hàng; và 1 PG vận hành tốt với team nhỏ đáng tin hơn 40 PG rải rác (reliability đến từ chất lượng vận hành, không phải số bản copy).

**Optionality bảo toàn:** nếu 4M tenants thật và 1 accounting PG thật sự nghẹt — tenancy là shard key tự nhiên, shard lúc đó vẫn được (và cells có thể đã tồn tại). Chiều ngược — gom 40 accounting DBs về 1 — gần như không thể. Centralize-first = reversible; shard-first = irreversible.

### 16.10 Outlet entity — minimal spec (v1.8, prerequisite Gate 5)

Spec tối thiểu trước khi implement — chi tiết hơn mức này là scope creep ở phase hiện tại:

```
Outlet : BaseEntity (TenantId = MST owner)
  Name, ProvinceCode, Address, IsActive

Order.OutletId : Guid? — snapshot lúc tạo đơn
  NULL = tenant 1 điểm bán (backward compatible, KHÔNG cần backfill)
```

Quyết định phạm vi tối thiểu:
- **Catalog/inventory:** phase đầu CHIA SẺ theo tenant (1 menu, 1 kho) — multi-outlet inventory là scope sau, không nằm trong prerequisite.
- **POS/kitchen scoping theo outlet:** deferred — phase đầu outlet chỉ phục vụ phân chia báo cáo thuế (group by `Order.OutletId`, §16.4), không đổi operations.
- **Quyền staff theo outlet:** deferred cùng lý do.
- **Backfill:** không migrate dữ liệu cũ; tenant chỉ tạo outlet khi thật sự mở điểm bán thứ 2 (`OutletId` null ≡ điểm bán duy nhất).

→ Prerequisite này NHỎ về mặt data (1 entity + 1 nullable column + group-by trong report) nhưng là Domain work qua Gate 5 và phải xong trước khi §16.4 implement được. Việc lớn thật sự là UI chọn outlet lúc tạo đơn + phân quyền — đều deferred, không chặn báo cáo thuế.

## 17. Decision summary

| # | Quyết định | Lý do |
|---|---|---|
| D1 | Cell-based regional sharding, KHÔNG namespace-per-tỉnh | Partition theo tải; 3 cells ≠ 40 |
| D2 | `Cell` registry generalize từ `ShopInstances` | Pattern đã chứng minh ở production (Option C) |
| D3 | NATS leaf nodes + federation | Built-in topology, zero custom bridge, cell sống khi mất WAN |
| D4 | Control plane global **small-cluster multi-AZ** (Metering/ATRS/Registry), data plane per-cell | Op hiếm global; QPS cao local; HA spec §13.1 — KHÔNG "1 VPS" |
| D5 | Single-writer-per-cell, KHÔNG multi-writer | Giữ Option C consistency, không distributed tx |
| D6 | Live scale qua CDN edge, KHÔNG thêm origin theo viewer | Origin count chỉ phụ thuộc concurrent publishers |
| D7 | Metering giữ single ledger + JetStream ingest **với DLQ + backpressure + bounded overspend** | Append-only low-QPS global OK; spec đầy đủ §13.3–13.4; check=advisory, ledger=truth |
| D8 | Graceful degradation là contract: buyer/staff-facing degrade, chỉ admin/onboarding hard-fail | §13.2 matrix — control plane outage ≠ outage toàn hệ thống |
| D9 | CI/CD tách 2 luồng: platform pipeline (control plane) + cell pipeline (`cd-cell.yml`, dynamic matrix từ Cells registry) | Workflow hiện tại hardcode job per-VPS — provision mới = sửa YAML; matrix động → thêm cell = insert row, không sửa workflow (§14) |
| D10 | Loyalty/wallet = **event-sourced eventual consistency** (`LoyaltyEvent` append-only + materialized balance per cell), bounded overspend bằng HARD_CAP_TX + `balance − measuredInflight` + velocity flag — KHÔNG sync cross-cell write, KHÔNG caller-reserve | Entity duy nhất phá single-writer-per-cell; chấp nhận race có biên, thu hồi qua `WalletOverdraft` ledger riêng — KHÔNG trộn metering `UnpaidCredits` (§15.3 — v1.8 unify, xóa mâu thuẫn reserve/UnpaidCredits sót từ v1.3) |
| D11 | Buyer gọi nhầm cell → **REJECT `421` + `X-Cell-ApiBase`** re-pin, không forward | Silent forward = latency liên vùng + vòng lặp lỗi khó debug; pin apiBase theo shop (§15.6) |
| D12 | `Tenant.CellId` = cell của **pháp nhân (MST)**, không phải điểm bán vật lý | Ranh giới kế toán = ranh giới pháp nhân → chứng từ/hóa đơn gap-free single-writer; chi nhánh đa tỉnh không phải migrate cell — **conditional**: cần Outlet entity trước (v1.7, §16.1) |
| D13 | Báo cáo liên vùng/thuế tổng hợp = **ETL nightly → warehouse**, không query liên cell online | Online cross-cell query = latency + coupling; báo cáo per-MST đọc trực tiếp home cell (§16.5) |
| D14 | Accounting tách DB+VPS riêng (**Mức 1** — conn string + migration, app code giữ nguyên); service extraction (Mức 2) deferred | Seam sẵn `IAccountingDbContext` + `ACCOUNTING_CONNECTION_STRING` + `EntryPostingStatus` retry; giải data residency §16.7; MST single-writer 1 DB; preconditions join-audit §16.9; track độc lập cell timeline |
|| D15 | **Edge-cell** = deployment unit mới: 1 mini PC Proxmox VE ~100 tenants/1000 buyers tại site; partition theo SITE, bổ sung tier dưới regional-cell (sửa §2.3 — §18.1) | Blast radius ~100 tenants; box = cattle; fix được §9 "POS offline chưa chứng minh" vì GW+PG nằm tại chỗ; provision = ship box + clone template |
|| D16 | Edge-cell connectivity = **outbound-only WireGuard** → ingress relay trên control plane; buyer API đi qua relay; box KHÔNG cần public IP/static IP | Triệt WAN gate (SRS §8/C5): không CGNAT problem, không leased line bắt buộc; đổi lại buyer path phụ thuộc relay + WAN (§18.4) |
|| D17 | Orders PG nằm trên box = source of truth cell; durability = ZFS mirror + WAL archive + restic → control-plane repo; **accounting GIỮ centralized** (KHÔNG shard xuống box — §16.9 giữ nguyên); staff local tạo đơn khi mất WAN | Single-writer-per-cell giữ nguyên; data-loss window = last shipped WAL segment; accounting gap-free per MST không bị ảnh hưởng (posting async qua `EntryPostingStatus` + `PendingInvoiceQueue` retry) |
|| D18 | Media/livestream/voice **KHÔNG đặt trên box** — giữ control-plane/colo (upload ISP premise giới hạn); consolidation path: khi cell density đủ lớn, gom nhiều edge-cell lên host lớn — cell vẫn logical | Edge tier cap ~vài trăm box; 4M tenants KHÔNG = 40K box — quy mô đó gom về regional cells; tránh distributed-hardware ops vượt team |

## 18. Edge-cell / cell-in-a-box (v2.0 addendum)

> Bối cảnh: audit hybrid-cloud (2026-12, `docs/AI/tasks/hybrid_cloud_audit/`) cho thấy hiện trạng rất nhỏ (PG 24MB, <1 order/s, ~1 tỉnh) và bottleneck thật là ops labor — regional cell (§2.3, ~1–1.5M tenants) là điểm đến xa, không phải bước đầu. Owner quyết: cell đầu tiên deploy dạng **edge-cell** — 1 mini PC Proxmox VE chở trọn stack cho ~100 tenants / ~1000 buyers, đặt tại site (văn phòng/khu chợ/điểm tập trung tenants), control plane giữ GCP/colo. §18 spec model này + impact ngược tường minh.

### 18.1 Hai tier cell — phân biệt rõ

|| | **Edge-cell (v2.0 — tier mới)** | **Regional-cell (v1.x — giữ nguyên)** |
|---|---|---|
| Partition key | **Site/vị trí** — tenants tập trung quanh 1 địa điểm | **Tải** — ~1–1.5M tenants (§2.3) |
| Quy mô | ~100 tenants, ~1000 buyers | 1–1.5M tenants |
| Physical unit | 1 mini PC Proxmox VE (disposable) | VPS/cloud hosts (nhiều VM) |
| Public reach | KHÔNG — outbound-only qua WireGuard | Có — api-{cell} trên VPS public IP |
| Offline order | ✅ staff tại site (GW+PG local) | ❌ (buyer/staff đều qua WAN) |
| Dùng khi | Pilot, site có POS/kitchen cần offline, tenants tập trung địa lý | Scale lớn, tenants rải rác |

**Sửa §2.3 (errata v2.0):** nguyên lý "cell partition theo tải, không theo bản đồ" áp cho **regional tier**. Edge tier partition theo site — đây là 2 mục đích khác nhau (edge = offline-capable + provision rẻ; regional = scale). Khi site density vượt box capacity → tenants gom lên regional cell hoặc host lớn (§18.8) — edge-cell KHÔNG thay thế regional roadmap, chỉ là tier dưới.

### 18.2 Topology

```
                        ┌────── Buyers (PWA) ──────┐
                        │ CDN global (shell + HLS) │
                        │ region.json → api-{cell} │
                        └────────────┬─────────────┘
                                     │ HTTPS
              ┌──────────────────────▼───────────────────────────┐
              │  CONTROL PLANE (GCP vanan-prod / colo — GIỮ NGUYÊN)│
              │  • ingress relay api-{cell}.domain → WG tunnel    │◄── buyer traffic
              │  • Cells/Tenants/ShopInstances registry           │    đi qua relay
              │  • NATS hub + JetStream (TLS+accounts — §5.1      │
              │    mandatory NGAY TỪ box-1, không còn là P1 opt)  │
              │  • Metering ledger · ATRS · Accounting DB (§16.9) │
              │  • Backup repo (restic + WAL archive receiver)    │
              │  • MediaMTX origin · Voice/TURN (D18)             │
              └──────────────────────┬───────────────────────────┘
                                     │ WireGuard (box chỉ OUTBOUND —
                                     │  không cần public IP, không
                                     │  sợ CGNAT/dynamic IP)
        ┌────────────────────────────┼────────────────────────────┐
        │                            │                            │
┌───────▼────────┐          ┌────────▼───────┐          ┌─────────▼──────┐
│ EDGE-CELL-001  │          │ EDGE-CELL-002  │          │ EDGE-CELL-00N  │
│ mini PC + PVE  │          │ mini PC + PVE  │          │ ...            │
│ @site A        │          │ ~100 tenants   │          │                │
│ ┌────────────┐ │          │ ~1000 buyers   │          │                │
│ │VM cell-gw  │ │          │                │          │                │
│ │VM cell-pg  │ │          │                │          │                │
│ │VM cell-nats│ │          │                │          │                │
│ │VM cell-app │ │          │                │          │                │
│ │VM cell-mon │ │          │                │          │                │
│ └────────────┘ │          └────────────────┘          └────────────────┘
│ LAN site: staff POS/kitchen ──local──▶ cell-gw (không qua WAN)
│ restic + WAL archive ──async──▶ control-plane backup repo
└────────────────┘
```

### 18.3 VM layout trên box (spec tối thiểu)

```
Mini PC (N100/Ryzen-5 6C) · 32–64GB RAM · 2×NVMe 1TB (ZFS mirror) · ~30–50W
Proxmox VE — vmbr0 WAN/mgmt-qua-WG · vmbr1 cell-internal · vmbr2 LAN site
  VM cell-gw    4c/8G    Gateway + SignalR + Redis (local, không backplane cần —
                         1 box 1 instance; backplane chỉ khi multi-replica)
  VM cell-pg    4c/12G   PG primary của cell — ZFS mirror + WAL archive → repo
  VM cell-nats  1c/2G    leaf node + JetStream local (buffer khi mất WAN)
  VM cell-app   6c/16G   ShopERP instances + misc compose (~100 tenant SQLite)
  VM cell-mon   1c/2G    node agent: metrics, backup-agent, watchdog, fleet telemetry
```

- Mỗi VM = compose project riêng (SRS §4.1.6 — không 1 compose gom tất cả).
- ShopERP trên box host SQLite của ~100 tenants tại site → products/menu POS chạy hoàn toàn local.
- PG trên box = **orders + tenant-scoped data của cell** (data plane). Accounting DB KHÔNG ở đây (§18.5).

### 18.4 Connectivity — điểm then chốt của model

| Path | Đường đi | Khi mất WAN |
|---|---|---|
| Buyer → API | buyer → `api-{cell}.domain` → **ingress relay control plane** → WireGuard → cell-gw trên box | ❌ buyer remote không order được |
| Staff POS/kitchen tại site | LAN site → cell-gw trên box (local DNS/DHCP hoặc IP trực tiếp) | ✅ **vẫn tạo đơn** — fix gap §9 |
| Box → control plane | leaf → hub (NATS over WG), restic/WAL → repo, metrics → fleet | buffer local, flush khi có lại |
| Cell admin/deploy | CI → SSH qua WG → box | deferred tới khi link up |

- **Ingress relay** = 1 nginx/HAProxy (hoặc YARP) trên control plane, route theo hostname `api-{cell}.*` → WG IP của box. TLS terminate tại relay (cert quản lý tập trung) + TLS trong WG (defense-in-depth). PWA/region.json KHÔNG đổi — `api-{cell}` vẫn là endpoint, chỉ backend của nó là tunnel.
- **§15.6 (421 re-pin) giữ nguyên** — relay forward đúng cell theo hostname; buyer pin sai cell vẫn nhận `421` + `X-Cell-ApiBase`.
- Box chỉ **outbound**: WAN gate của SRS §8 (static IP, CGNAT, inbound SLA) **không còn áp dụng** cho box — chỉ còn áp cho 1 điểm relay tập trung (đã có trên GCP/colo).
- **Đánh đổi nhận thức rõ:** buyer latency = WAN RTT tới relay + tunnel; availability của buyer path = relay × WAN-site. Staff path (POS/kitchen) độc lập — đó là trade-off có chủ đích của model.

### 18.5 Data & durability trên box — và vì sao accounting đứng yên

- **PG trên box là source of truth** cho orders/tenant data của cell — như mọi cell khác. Điểm khác: media vật lý nằm trên 1 box dễ mất → durability chain bắt buộc:
  1. ZFS mirror (chịu 1 disk fail)
  2. **WAL archive → control-plane repo** (async qua WG — `archive_mode=on` bắt buộc, khắc finding audit `archive_mode=off`)
  3. `restic` incremental → repo (immutable, delete-right tách — đúng BACKUP_DR design)
  4. RPO cell = last shipped WAL segment; box chết = ship box mới + restore (drill bắt buộc §18.10 P-10)
- **Accounting KHÔNG xuống box — giữ nguyên §16.9/D14 (centralized, control-plane):** 3 lý do của §16.9 còn nguyên giá trị và còn mạnh hơn với edge-cell — không thể lôi 10 năm sổ immutable của MST xuống thiết bị dễ thay/dễ mất. Hệ quả:
  - Posting từ box → central accounting DB qua WG, **async** nhờ `EntryPostingStatus` retry machinery + `PendingInvoiceQueue` degrade (đã có — precondition §16.9-3/4 dùng đúng chỗ này).
  - WAN down: orders ghi local, entries queue; WAN up: posting resume — gap-free per MST giữ nguyên vì sequence allocator (`VoucherSequence`) nằm ở accounting DB tập trung.
  - HKD máy-tính-tiền: `IssuedAt` local + queue submit CQT khi link về (đúng §16.3).
- **Metering:** sync check fail-open + usage events buffer ở leaf JetStream local → flush khi WAN về (đúng §13.3 — leaf buffering làm sẵn việc này).
- **Loyalty (§15):** materialized balance local trên box → spend offline được với `HARD_CAP_TX` + `balance − measuredInflight`; events append outbox local → replicate khi có WAN. Bounded overspend window lớn hơn khi WAN kéo dài — `HARD_CAP_TX` và velocity flag là biên duy nhất (đã spec §15.3).

### 18.6 Offline semantics — nâng cấp §9 (impact ngược quan trọng nhất)

v1.x ghi "POS offline-first chỉ đúng cho xem menu/kitchen — tạo đơn mới chưa chứng minh (Option C order creator ở cloud)". **Edge-cell đảo điều này cho staff tại site:** order creator (Gateway) + PG nằm trên box trong LAN → mất WAN vẫn tạo đơn, in bếp, thu tiền; khi WAN về: outbox flush, accounting posting resume, metering/loyalty events replay.

Degradation matrix bổ sung cho edge-cell (đối chiếu §13.2):

| Edge-cell mất WAN | Hoạt động | Giới hạn |
|---|---|---|
| Staff POS tạo đơn tại site | ✅ local | order chỉ trong box tới khi flush |
| Kitchen/KDS | ✅ local | — |
| Buyer remote (ngoài site) | ❌ | relay không tới box — accept: buyers đặt hàng cần WAN của site; buyer onsite cũng mất nếu site mất mạng |
| Metering deny check | ✅ fail-open | bounded overspend (§13.4) |
| Loyalty spend | ✅ materialized local | HARD_CAP_TX (§15.3) |
| Accounting posting | queue | entries post khi WAN về |
| E-invoice submit CQT | queue | `IssuedAt` vs `SubmittedAt` (§16.3) |
| Onboarding tenant mới vào cell | ❌ | control-plane op |
| Backup/WAL ship | pause | data-loss window tăng — alert khi gap >N phút |

**Lưu ý thành thật:** "offline" chỉ đúng khi mất link box↔control-plane. Mất điện site = mất cả staff path — UPS mini vẫn nên có trong BOM.

### 18.7 Security trên box

| Tầng | Rule |
|---|---|
| Physical | Box đặt nơi KHÔNG kiểm soát được → **full-disk encryption** (LUKS/ZFS-native), key fetch từ control plane lúc boot qua WG (box bị lấy ≠ mất data); TPM nếu có |
| Secrets | ZERO secret lưu lâu trên box ngoài FDE — env bundle render lúc deploy (§14.4), rotate qua pipeline |
| Proxmox mgmt | pveproxy UI chỉ listen trên WG interface; SSH key-only qua WG; KHÔNG expose ra LAN site trừ VLAN mgmt tách |
| NATS | §5.1 **mandatory từ box đầu tiên** — leaf↔hub đã là WAN ngay từ ngày 1 → TLS + creds + accounts không phải P1-optional nữa |
| LAN site | cell-gw expose chỉ port app cần cho POS/kitchen; PG/NATS chỉ vmbr1 internal |
| Update | Deploy train như mọi cell (§14.5); Proxmox host patch qua cửa sổ bảo trì; box offline → skip batch, retry (không block train) |

### 18.8 Scale ceiling & consolidation path

- **Toán thẳng:** 100 tenants/box → 4M tenants = ~40.000 box — **không vận hành nổi** (logistics, fleet mgmt, failure rate). Edge tier hợp tới mức **vài chục–vài trăm box** (~hàng chục nghìn tenants).
- **Consolidation (spec sẵn):** khi 1 vùng có nhiều box/tổng tenants đủ lớn → provision regional cell (variant A runbook) → tenant di chuyển theo §9 `Draining` + fencing + dual-run; box edge còn lại phục vụ site cần offline; box thừa → decommission. **Cell luôn là logical (`Cell` row)** — box chỉ là 1 deployment unit, mapping cell↔box thay đổi được mà không đổi data model.
- **Fleet ops floor:** >~10 box cần: central dashboard (cell-mon agent), alert box-offline/WAL-gap/disk, update train batch, quy trình RMA/swap (không IPMI trên mini PC — cân nhắc AMT/vPro hoặc ship-replace).

### 18.9 Impact ngược — errata tường minh lên v1.x

| §/Quyết định | Ảnh hưởng | Hướng xử lý |
|---|---|---|
| §2.3 partition-by-load | Sửa: thêm edge tier partition-by-site | §18.1 — regional giữ nguyên |
| §4 `Cell` entity | Thêm cột: `Type` (edge\|regional), `SiteId`/location note, `IngressRelayRoute` (WG endpoint) | Migration P0-edge; `CellId` semantics trên Tenant/ShopInstance không đổi |
| §5.1 NATS security | Từ "workstream P1" → **mandatory ngày-1** (leaf qua WAN ngay từ box-1) | Ưu tiên trong P0-edge |
| §7 + §15.6 routing | `api-{cell}` = relay endpoint, không phải box IP; 421 semantics giữ nguyên | §18.4 |
| §9 offline | Nâng cấp: staff-site order creation = resolved-by-design (edge only); buyer path vẫn WAN-dependent | §18.6 |
| §10 roadmap | Thêm track: **P0-edge** (hạ tầng: relay, WG, WG-provision, backup repo, NATS TLS) → **P1-edge** (ship box-001 pilot cho site/tỉnh thứ 2 — đúng trigger "1 tỉnh production, RV pass") | Trigger giữ nguyên tinh thần |
| §11 sizing | Bổ sung edge sizing §18.3; regional §11 giữ làm tier trên | — |
| §13.2 degradation | Thêm edge rows | §18.6 |
| §14.3 runbook | Variant A giữ; variant B = §18.10 | — |
| §16.7 residency | **Siết mạnh hơn:** data plane (orders+PII) nằm VN trên box — vượt quyết định cũ; nuance: buyer traffic transit qua relay GCP → PII transit GCP, chấp nhận (cùng lập luận §16.7); muốn VN tuyệt đối → đặt relay trên colo/VPS VN | Cost-check relay VN trong P0-edge |
| §16.9/D14 accounting | Xác nhận giữ nguyên — KHÔNG shard xuống box | §18.5 |
| ADR hybrid audit | Edge-cell tương thích Option B: control plane GCP, box = data-plane edge; KHÔNG vi phạm rule "prod không phụ thuộc on-prem" ở tầng control plane — nhưng tenant của cell ĐÓ phụ thuộc box (đúng blast-radius design) | Ghi nhận trong ADR update |

### 18.10 Runbook variant B — đưa mini PC thành edge-cell (checklist)

```
P-1  SITE+HARDWARE: mini PC BOM (§18.3), site checklist (điện ổn + UPS mini,
     internet outbound-only bất kỳ — không cần static IP, LAN segment cho
     POS/kitchen + VLAN mgmt tách); ảnh PVE + template cell VMs dựng sẵn
P-2  BOOTSTRAP box: cài PVE → bật FDE → join WG (peer mới, key từ control
     plane) → `qm clone` 5 VM từ template → fetch env bundle; KHÔNG cần
     certbot/DNS trên box
P-3  INGRESS: control-plane relay thêm route api-{cell}.<domain> → WG IP
     box; TLS cert per-cell tại relay (certbot tập trung); health-check
     qua tunnel trước khi gán tenant
P-4  GH secrets: VPS_CELL_{CODE}_HOST = WG-IP (SSH qua tunnel),
     CELL_{CODE}_ENV_BUNDLE như §14.4 + WG key + NATS leaf creds
P-5  NATS: leaf creds/accounts per cell trên hub (§5.1 — TLS+auth bắt buộc,
     wildcard URL hoặc account config per cell)
P-6  Registry: INSERT Cell (code, Type=edge, SiteId, IngressRelayRoute,
     Status=Provisioning) + gán ~100 tenants/ShopInstances vào cell
P-7  Deploy: cd-cell.yml matrix pick up → rsync compose bundle qua WG →
     migration-first trên cell-pg → compose up; parity gate như mọi cell
P-8  VERIFY (đủ mới Active):
     a. /health qua relay + OrderSyncSubscriber đúng routed subject
     b. WAL archive đang ship → repo (segment mới <N phút)
     c. restic snapshot đầu thành công
     d. RV 5-layer cho cell qua relay path
     e. **WAN-LOSS DRILL**: ngắt internet site → staff tạo đơn local OK,
        orders vào box PG, outbox/entries queue; cắm lại → flush hết,
        entry posted, metering event replay — PASS mới Active
P-9  Registry: Status → Active → relay cho phép traffic (region.json thấy
     cell); thông báo tenants site về LAN endpoint cho staff
P-10 REPLACE/OFFBOARD:
     - Box chết: ship box mới → P-2..P-3 → restore PG từ WAL+restic →
       verify count/checksum → Active (target: <24h, drill định kỳ)
     - Consolidate lên regional: §9 Draining batch → Decommissioned
     - Site đóng cửa: như consolidate
```

### 18.11 Open questions còn lại của edge-cell

1. Latency buyer qua relay+WG — phải đo ở box-001 trước khi nhân bản (p95 added <300ms?)
2. Site-anchored vs pure-capacity: tenant không ở site vẫn vào box được (qua relay) nhưng mất lợi ích offline — quy tắc gán tenant: ưu tiên tenant có POS/staff tại site?
3. Mini PC không IPMI → chọn AMT/vPro hay ship-replace làm remote-recovery strategy?
4. Relay redundancy: 1 relay = SPOF cho mọi edge-cell buyer path → khi >~5 box cần relay ×2 + failover; colo VN cho relay (residency §16.7 nuance)?

---

*Tài liệu mô tả hệ thống — LOCAL-ONLY (Doc Commit Policy). Không push.*
