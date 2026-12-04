# CURRENT_ARCHITECTURE.md

> Ngày: 2026-12-04 · Nguồn: gcloud inventory + SSH verify + compose + Option C (Option C master plan)

## 1. Topology hiện tại (VERIFIED qua gcloud + SSH)

```
                         Buyers / Tenants / Staff
                                   │ HTTPS :443
        ┌──────────────────────────┼──────────────────────────────┐
        │                          │                              │
        ▼                          ▼                              ▼
┌───────────────┐      ┌────────────────────┐          ┌─────────────────┐
│ vanan-khachlink│      │  vanan-gateway      │          │  vanan-shop-a   │
│  e2-small (c)  │      │  e2-custom-2048 (a) │          │  e2-micro (b)   │
│ ext .111.51    │      │  ext .94.119        │          │  ext .89.248    │
│                │      │                     │          │                 │
│ nginx          │      │ nginx :80/443       │          │ shoperp :80     │
│ ├ KhachLink    │      │ ├ gateway :80       │          │ (Blazor Server) │
│ │  (PWA static)│      │ ├ postgres :5432 ◄──┼─VPC──────┼─┐               │
│ ├ Directory    │      │ ├ nats :4222 ◄──────┼─VPC──────┤ │               │
│ │  (SSR)       │      │ ├ redis :6379 ◄─────┼─VPC──────┤ │               │
│ └ Seq :5341 ◄──┼──────┼─┤ crawler           │          │ │ SQLite +      │
│   (tag-gated)  │      │ ├ LAB containers ⚠  │          │ │ DP keys       │
│                │      │ │ squid-temp        │          │ └ /app/keys vol │
└────────────────┘      │ └ DISK 96% FULL ⚠   │          └─ DISK 92% ⚠ ───┘
                        └──────┬──────────────┘
                               │ VPC internal (10.148.0.0/…)
        ┌──────────────────────┼───────────────────────────────┐
        ▼                      ▼                ▼               ▼
┌───────────────┐   ┌───────────────┐  ┌───────────────┐ ┌───────────────┐
│vanan-metering │   │  vanan-ai     │  │ vanan-voice   │ │ vanan-atrs    │
│ e2-small (b)  │   │  e2-small (b) │  │ e2-small (b)  │ │ e2-small (b)  │
│ metering:5050 │   │  tenantai:5060│  │ voice :5070   │ │ atrs :5080    │
│ SQLite 1.5MB  │   │  PG+pgvector  │  │ SQLite calls  │ │ ??? (unver.)  │
│ NO SNAPSHOT ⚠ │   │  NO SNAPSHOT  │  │ NO SNAPSHOT   │ │ NO SNAPSHOT   │
└───────────────┘   └───────────────┘  └───────────────┘ └───────────────┘

┌───────────────┐   ┌───────────────────────┐   ┌─────────────────┐
│ vanan-live    │   │ vanan-accounting      │   │ khachlink-2026… │
│ e2-small (b)  │   │ e2-small (a) NEW      │   │ TERMINATED      │
│ mediamtx:1935 │   │ NO external IP (IAP)  │   │ (snapshot vẫn   │
│ nginx HLS :443│   │ postgres up 2d (T3)   │   │  chạy lịch)     │
│ NO SNAPSHOT   │   │ NO SNAPSHOT ⚠         │   └─────────────────┘
└───────────────┘   └───────────────────────┘
```

## 2. Data flow (Option C — verified theo compose/env)

- **Order creation:** KhachLink → `api2.*` (gateway nginx) → Gateway → PG `VanAnCoreHub` (vanan-gateway) → outbox → `NatsSyncWorker` → NATS `vanan.cloud.order.created.{shopInstanceId}` → ShopERP subscriber → SQLite local (kitchen/POS display) `[VF]`
- **Accounting:** ShopERP `AccountingConnection` → PG trên gateway (hiện tại); T3 đang repoint sang `vanan-accounting` `[VF]`
- **Metering:** caller (shoperp/gateway/directory) → `app2.*/admin/metering/api/` → vanan-metering :5050 `[VF]`
- **AI:** ShopERP → TenantAi HMAC ctx → vanan-ai :5060 (PG+pgvector) `[VF]`
- **Voice:** clients → vanan-voice :5070 SignalR + TURN 3478 `[VF]`
- **Live:** seller RTMP → vanan-live :1935 → HLS `live.timlathay.com`; hooks → Gateway `[VF]`
- **Logs:** apps → Seq :5341 trên vanan-khachlink `[VF]`

## 3. Phân loại stateful vs stateless

| Stateful (data sống trên disk VPS) | Stateless/có thể redeploy |
|---|---|
| PG `postgres_data` (gateway) — **source of truth** | Gateway app container |
| ShopERP SQLite + DP keys `/app/keys` | KhachLink (static PWA) |
| Metering `metering-data` (ledger!) | Directory SSR |
| TenantAI PG+pgvector volume | Voice API (nếu SQLite rebuild được — chưa verify) |
| Voice SQLite calls | nginx, crawler, Seq (logs—có giá trị ops nhưng replaceable) |
| NATS JetStream `nats_data` | ATRS? (unverified) |
| Accounting PG (vanan-accounting) | |

## 4. Điểm yếu cấu trúc hiện tại

| # | Vấn đề | Severity | Evidence |
|---|---|---|---|
| A1 | vanan-gateway = mega-SPOF: PG + NATS + Redis + Gateway + crawler + lab cùng 1 VPS e2-custom-2048, disk 96% | **Critical** | gcloud + SSH |
| A2 | Metering ledger (sổ phí) + accounting PG + TenantAI + Voice + Live + ATRS: **0 snapshot** | **Critical** | snapshots list |
| A3 | Không PITR (`archive_mode=off`), không pg_dump/offsite/immutable; snapshot ~14d cùng project | **Critical** | SSH verify |
| A4 | e2-micro cho ShopERP (1GB RAM, 2 vCPU burst) — host SQLite + Blazor Server | High | machine type |
| A5 | Lab containers + squid-temp trên prod gateway | Medium | docker ps |
| A6 | Terminated VM vẫn tốn snapshot job + disk | Low | gcloud |
| A7 | NATS no auth/TLS (tag-gated firewall giảm surface nhưng ai trong VPC đều pub được) | Medium | compose + cell doc v1.7 |
| A8 | Không LB/health-check layer ngoài nginx per-VPS; không uptime monitor external (unverified) | Medium | inventory |

## 5. Nhận xét

- Kiến trúc **modular tốt**: mỗi service 1 VPS, compose độc lập → tương thích mô hình "phân tán" cả GCP lẫn private `[INF]`
- Điểm yếu KHÔNG nằm ở GCP mà ở **thực hành ops**: backup thiếu, disk đầy, lab trên prod — những thứ Private Cloud cũng mắc nếu không có quy trình `[INF]`
