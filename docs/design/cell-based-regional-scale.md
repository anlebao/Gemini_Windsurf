# Cell-Based Regional Scale — Kiến trúc scale-out 4M tenants / 40 tỉnh-thành

> **Trạng thái:** PROPOSAL (chưa approve) — design doc, chưa có code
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
| SignalR + Redis backplane | ⚠️ Scale-out *trong* 1 backplane, không liên vùng | Concurrent connections ~buyers |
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

**Routing resolution (publish path):**

```
Gateway cell X cần phát order cho ShopInstance S:
  ShopInstance.CellId → Cell.NatsLeafUrl
  S.CellId == cell hiện tại?  → publish thẳng vào local NATS leaf
  S.CellId != cell hiện tại?  → publish vào super-cluster subject routed;
                                NATS federation deliver tới leaf của cell đích
```

→ Code change tối thiểu: `OrderSyncPublisher` resolve thêm 1 hop `CellId` (đã resolve `ShopInstanceId` sẵn). Subject format `vanan.cloud.order.created.{shopInstanceId}` **giữ nguyên**.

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

## 6. Chiến lược từng thành phần (per-service plug-in)

| Service | Cell strategy | Code change cần |
|---|---|---|
| **Gateway** | 1 instance (sau đó N replicas) per cell. Stateless + cell-scoped connstring → **cùng image, khác env** (`CELL_ID`, PG conn, NATS leaf URL) | `CellId` resolution trong publish path; cell-config bootstrap |
| **PostgreSQL** | Primary per cell + read replica. Orders partition theo tháng khi >50M rows/cell. **Schema version lock-step** giữa cells (deploy train) | Migration phải chạy all cells trong cùng release |
| **SignalR** | Redis backplane **per cell** — realtime là tenant-scoped nên fit cell boundary tự nhiên. Sticky session theo cell | Không có cross-cell groups |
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
| AccountingEntry | ✅ home cell | — | (ETL nightly → warehouse) |
| Products/Inventory (SQLite) | ✅ ShopERP | — | — |
| Tenants, ShopInstances, Cells | — | ✅ control plane | ✅ read-only (routing cache) |
| Users/auth | — | ✅ | token verify local (shared key) |
| Loyalty wallet/points | write ở home cell | balance global-readable | ✅ read replica |
| FeaturedProducts, Directory listing | — | ✅ | ✅ read-only |
| Metering ledger | — | ✅ single | wallet read cache 30s (đã có) |
| Livestream sessions | metadata: home cell; media: origin cell | — | session listing global |

## 9. Failure & consistency semantics

- **Cell outage:** tenant của cell đó gián đoạn (POS offline-first nhờ SQLite replica + outbox đã có sẵn); cell khác không ảnh hưởng. **Đây là ROI lớn nhất của kiến trúc** — blast radius = 1 vùng thay vì quốc gia.
- **Cross-cell events:** eventual consistency, at-least-once → mọi consumer idempotent (dedupe key — tái dùng pattern `Idempotency-Key`).
- **Order write:** single-writer trong home cell — strong consistency như hiện nay, không distributed transaction.
- **Tenant move cell:** op hiếm (shop đổi vùng) → `Draining` status: ngừng nhận order mới → flush outbox → export/import tenant scope → `Active`. KHÔNG auto-migrate.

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
| Buyer roaming loyalty | Wallet/balance global-readable (đã thiết kế cross-tenant `AllianceWallet`); write về home cell |
| Tenant đổi cell | Manual `Draining` procedure (§9) — accept là op hiếm, không auto |
| 1 PG per cell vẫn là SPOF trong cell | PG HA (replica + failover) khi cell >500K tenant; trước đó chấp nhận + backup |
| Seed data tenant→cell khi split cell-0 | Tenant có sẵn gán `CellId` theo địa lý; tenant chưa rõ → cell mặc định, move sau |

**Open questions (cần quyết trước P1):**
1. Forward liên-cell cho API nào? (buyer hit sai cell — forward HTTP nội bộ hay redirect PWA?) — đề xuất: PWA pin apiBase, tránh forward.
2. Cross-cell reporting/consolidated accounting — ETL nightly ra BigQuery hay query liên-cell? — đề xuất ETL.
3. Metering wallet tenant có di chuyển theo cell không? — đề xuất: KHÔNG, wallet global by design.

## 13. Decision summary

| # | Quyết định | Lý do |
|---|---|---|
| D1 | Cell-based regional sharding, KHÔNG namespace-per-tỉnh | Partition theo tải; 3 cells ≠ 40 |
| D2 | `Cell` registry generalize từ `ShopInstances` | Pattern đã chứng minh ở production (Option C) |
| D3 | NATS leaf nodes + federation | Built-in topology, zero custom bridge, cell sống khi mất WAN |
| D4 | Control plane global (Metering/ATRS/Registry), data plane per-cell | Op hiếm global; QPS cao local |
| D5 | Single-writer-per-cell, KHÔNG multi-writer | Giữ Option C consistency, không distributed tx |
| D6 | Live scale qua CDN edge, KHÔNG thêm origin theo viewer | Origin count chỉ phụ thuộc concurrent publishers |
| D7 | Metering giữ single ledger + JetStream ingest | Append-only low-QPS global OK; kill sync-HTTP choke |

---

*Tài liệu mô tả hệ thống — LOCAL-ONLY (Doc Commit Policy). Không push.*
