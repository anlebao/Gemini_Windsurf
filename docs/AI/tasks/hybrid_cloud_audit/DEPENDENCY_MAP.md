# DEPENDENCY_MAP.md

> Ngày: 2026-12-04 · Nguồn: compose env vars, cell doc v1.7 errata, SSH verify

## 1. Service → Service dependencies

```
KhachLink (WASM) ──HTTPS──▶ Gateway ──EF/Npgsql──▶ PG VanAnCoreHub (gateway)
Directory (SSR) ──HTTPS──▶ Gateway ──SignalR─────▶ (in-proc, no backplane)
                    │
ShopERP ──NATS sub──▶ vanan.cloud.*.{shopInstanceId} (NATS @ gateway)
ShopERP ──HTTP─────▶ Gateway (Gateway__BaseUrl VPC)
ShopERP ──Npgsql───▶ PG (AccountingConnection → gateway; T3 → vanan-accounting)
ShopERP ──HTTPS────▶ Metering (:5050 via app2 path)  [fail-open]
ShopERP ──HMAC─────▶ TenantAI (:5060)                [fail-open]
ShopERP ──Redis────▶ Redis @ gateway (optional cache, fallback memory)
Gateway ──HTTP─────▶ Metering · TenantAI · ATRS · Voice
Gateway ──Npgsql───▶ PG (source of truth: Orders/Accounting/Tenants/Users/
                     ShopInstances/FeaturedProducts/Outbox)
Gateway ──publish──▶ NATS (JetStream)
Voice ──verify─────▶ JWT shared secret (KhachLink/ShopERP tokens)
Live (MediaMTX) ──webhook──▶ Gateway (?hook_secret=)
Crawler ──?────────▶ NATS/Gateway (unverified direction detail)
All apps ──log─────▶ Seq :5341 (vanan-khachlink)
```

## 2. Service → Data store

| Service | Store | Type | Consistency cần |
|---|---|---|---|
| Gateway | PG `VanAnCoreHub` | Container vol `postgres_data` | Strong (single writer) |
| ShopERP | SQLite `/app/keys/vanan_shoperp.db` | Volume `/app/keys` | Local replica (NATS-delivered orders + products owner) |
| Metering | SQLite `metering.db` | Volume `metering-data` | Append-only ledger |
| TenantAI | PG+pgvector (compose local) | Volume | Tenant-scoped knowledge |
| Voice | SQLite `voice_calls` | Volume | Call records |
| Gateway→NATS | JetStream `nats_data` | Volume | Durable cross-VPS events |
| (T3) Accounting | PG `vanan-accounting-postgres` | Volume | Immutable ledger |

## 3. External dependencies

| External | Consumers | Failure mode |
|---|---|---|
| Brevo (email OTP) | ShopERP | fail-open? (dev OTP gated) |
| Google OAuth | ShopERP | login unavailable |
| Tingee (VietQR payment) | Metering | topup fails |
| Gemini API (AI) | TenantAI | chat degrade (đã có degrade path) |
| E-invoice providers | Gateway/ShopERP | queue (PendingInvoiceQueue) |
| DNS/CDN `*.timlathay.com`, `*.khachvip.online` | tất cả | public outage |

## 4. Coupling map cho placement decision

| Couple chặt (latency/consistency) | Hệ quả placement |
|---|---|
| Gateway ↔ PG (same-host hiện nay, EF sync queries) | Nếu tách GCP/private → latency mọi request; **khuyến nghị giữ cùng site** |
| ShopERP ↔ NATS/PG (routed delivery, VPC) | WAN-tolerable (async), nhưng PG write path sync → sensitive |
| Metering ↔ callers | Fail-open → WAN-tolerable, async hóa được |
| TenantAI ↔ ShopERP | Fail-open → WAN-tolerable |
| Voice/TURN ↔ clients | Latency-sensitive edge → nên ở cloud edge gần user |
| Seq ← logs | WAN-tolerable, chịu được mất gói |

## 5. SPOF theo dependency

1. `vanan-gateway` chết → mất: API, order creation, PG, NATS, Redis, Seq ingest path → **toàn bộ hệ thống** `[VF]`
2. `vanan-shop-a` chết → POS/kitchen tenant đó; order mới vẫn tạo ở PG nhưng không deliver `[VF]`
3. `vanan-metering` chết → fail-open hoạt động nhưng usage events không ghi `[VF]`
4. Private Cloud thêm vào: dependency WAN (VPN/WireGuard) mới — mọi sync-dependency qua WAN phải xếp vào nhóm "fail-open hoặc async" `[INF]`
