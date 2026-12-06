# SRS – VẠN AN MICRO EDGE CELL v3.0 (SUPER-MINI · PLUG-AND-PLAY)

**Version:** 3.0 · **Status:** Proposed — grounded trên Virtual Edge Lab (S2) đã verify end-to-end
**Supersedes:** `SRS – VẠN AN MICRO EDGE CELL.md` (v2.0, audit-first) + `SRS_VanAn_EdgeCell_Model_v1.0.md`
**Target Hardware:** Fanless mini PC (Intel N100-class hoặc i3 fanless) / RAM 4GB / SSD 128GB — Ubuntu Server bare metal
**Scale:** 5–10 tenants · 50–100 buyers · 3–10 staff sessions LAN
**Nguyên tắc nền:** tái sử dụng tối đa code + infra recipe đã chứng minh trên lab; **deploy plug-and-play** — shop chỉ cắm nguồn + ethernet.

---

# 1. EXECUTIVE SUMMARY

## 1.1. Mục tiêu

Một Micro Edge Cell = **một fanless mini PC (N100-class, 4GB/128GB) chạy Ubuntu Server bare metal** đặt tại cửa hàng, phục vụ 5–10 tenants, vận hành POS/staff qua LAN và **tiếp tục bán hàng khi mất Internet**.

Hai khác biệt nền tảng so với v2.0:
1. SRS này **không bắt đầu bằng audit trên giấy** — nó định chuẩn hoá recipe đã chạy thật trong Virtual Edge Lab (`vanan-cell-lab`, GCP e2-small **2GB**) và chỉ liệt kê gap còn lại.
2. **Plug-and-play là requirement hạng nhất** (§7.4): box nhận về → cắm nguồn + ethernet → tự announce → admin approve 1 click → stack tự chạy. Không SSH, không console, không kỹ thuật viên tại shop.

## 1.2. Khẳng định nền tảng (đã có evidence, không phải giả thuyết)

| # | Khẳng định | Evidence (2026-12-06) |
|---|---|---|
| 1 | Stack cell chạy trong ≤2GB RAM | `vanan-cell-lab` e2-small (2GB): postgres+redis+nats-leaf+shoperp+backup đồng thời, `/health`=200 |
| 2 | Cell sống khi mất WAN | `drill-wan-loss.sh` PASS ×3: wg0 down → `/health` local 200 + ghi PG local được → reconnect → data intact |
| 3 | Tunnel+relay ở latency dùng được | `api-labcell.khachvip.online` → cell qua WG: **209–287ms** end-to-end |
| 4 | Message không mất qua WAN gap | `buffer-test-s2-8.sh` PASS: JetStream persist +5 msg, leaf reconnect 5s, auto-flush tới hub |
| 5 | Backup+restore không-tay | `verify-s2-4` GREEN 5/5; `drill-restore.sh` PASS ×3 (restic → GCS retention-lock 30d) |
| 6 | Deploy cell không SSH tay | `cd-cell.yml` run `47668960728` SUCCESS (matrix từ `cells.json`, jump `deploy@hub→deploy@cell`) |
| 7 | Cell quản trị được từ admin UI | `/admin/cells` RV sweep 38/38 PASS (fleet list, toggle, health badge) |

## 1.3. Phạm vi dung lượng (super-mini target)

| Chỉ tiêu | Mục tiêu |
|---|---:|
| Tenants trên một Cell | **5–10** (qua 1 ShopInstance — §6.2) |
| Buyers phục vụ | **50–100**, qua Cloud PWA — **không** đổ public traffic vào box |
| Staff sessions qua LAN | 3–10 |
| PC | 1 — bare metal fanless, không VM, không Proxmox |
| OS | Ubuntu Server LTS (lab chứng minh trên Debian 12 — recipe distro-agnostic) |
| BoM mục tiêu/box | ≤ ~$250 (N100 mini PC + SSD + UPS nhỏ) |

---

# 2. CURRENT-STATE INVENTORY (thay cho Phase 0 audit của v2.0)

## 2.1. Stack cell đã chạy thật — `docker-compose.cell.yml`

| Container | Image | Vai trò | Evidence |
|---|---|---|---|
| `wal-archive-init` | alpine:3.20 | oneshot chown `wal_archive` (uid 70) | vá bug root-owned volume |
| `postgres` | postgres:15-alpine | cell-local PG `VanAnCell` — `wal_level=replica`, `archive_mode=on`, `archive_command`→`cell_wal_archive` | verify-s2-4 GREEN |
| `redis` | redis alpine | **dependency bắt buộc** — SignalR backplane/cache (`ConnectionStrings__Redis`); ShopERP crash khi thiếu | incident 2026-12-06 |
| `nats` | nats:2.10-alpine | JetStream local + **leafnode** → hub `10.99.0.1:7422` (`nats-leafnode.conf`) | buffer-test PASS |
| `shoperp` | `ghcr.io/anlebao/vanan-shoperp` | **cùng image production** — `CELL_ID`/`SHOP_INSTANCE_ID` env; `BusinessConnection`/`AccountingConnection`→cell PG | /health 200 |
| `backup` | restic/restic:0.17.3 | `backup-sidecar.sh` loop: `restic backup --no-lock` pgdata+wal_archive → `gs:vanan-edge-lab-backup` (locked 30d) | snapshot `662b78b7` |

> Ở scale 5–10 tenants stack này **dư sức** — PG/redis/nats gần như idle; shoperp là component nặng nhất. Không cần cắt giảm gì; giữ nguyên image + compose để tối đa reuse.

## 2.2. Code assets tái sử dụng (đã tồn tại trong repo)

| Thành phần | Artifact | Trạng thái |
|---|---|---|
| Cell domain entity | `1_Shared/Domain/Cell.cs` (Code/Type/NatsLeafUrl/ApiBaseUrl/IngressRelayRoute/SiteId/Status/HealthStatus) | ✅ prod |
| Cell↔Instance wiring | `Tenant.CellId` + `ShopInstance.CellId` nullable (PG + SQLite migrations) | ✅ prod |
| Fleet service | `CellFleetService` + `ICellFleetService` — list/toggle/health/enroll | ✅ prod, 19/19 tests |
| Enroll API | `POST /api/v1/cells/{id}/enroll-instance` — 1 cell = 1 ShopInstance (409 invariant), atomic CellId assign | ✅ prod, đã enroll `e0792233` |
| Admin UI | `/admin/cells` (`Cells.razor`) + Sitemap card + `CellApiClient` | ✅ prod RV 38/38 |
| Sync (order delivery) | `NatsSyncWorker`, `OrderSyncSubscriber`, `SimpleOutboxProcessor` (ShopERP) + subject `vanan.cloud.order.created.{shopInstanceId}` | ✅ prod pattern; leaf đã nối |
| Accounting resilience | `JournalPostingRetryWorker`, `EntryPostingStatus`, `PendingInvoiceQueue` (`IssuedAt`/`SubmittedAt`) + EdgeCell test matrix T1–T6 | 🟡 S1 scope |
| Provision | `provision-cell.sh` + `join-cell.sh` + `hub-add-peer.sh` (idempotent, keys on-box) | ✅ đã chạy — logic này sẽ được wrap vào first-boot agent §7.4 |
| Deploy pipeline | `cd-cell.yml` dynamic matrix + `deploy` user jump `hub→cell` | ✅ run success |
| Backup recipe | `backup-sidecar.sh` + `--no-lock` (retention-lock compatibility) | ✅ proven |
| Drills | `drill-wan-loss.sh` + `drill-restore.sh` | ✅ PASS ×3 each |
| Registry | `cells.json` (+`cells.schema.json`) — fleet SoT cho pipeline | ✅ v1 |
| Relay recipe | `@@EXT_DOMAIN@@` block trong `nginx/templates/vanan.multivps.conf.template` | ✅ có sẵn — **optional cho mini cell** (§7.5) |

## 2.3. Gap classification (thật — không phủ đầu)

| Item | Class | Ghi chú |
|---|---|---|
| WG mesh + leaf + buffer | EXISTING (verified) | gate S2 6/6 |
| Cell autonomy WAN-loss | EXISTING (verified) | drill ×3 |
| Backup/restore chain | EXISTING (verified) | restic + WAL + lock |
| Enroll + admin fleet UI | EXISTING (verified) | API + page prod |
| **Zero-touch provisioning (PnP)** | **MISSING — gap lớn nhất** | Hiện enroll cần SSH+script tay; PnP cần first-boot agent + announce/approve API (§7.4) |
| Edge→Cloud durable write path | PARTIAL | NATS leaf đã nối; outbox/ACK/sequence chưa wire end-to-end (S1) |
| Offline staff authentication | MISSING | JWT cloud-issued hết hạn trong outage → cần policy §4.3 |
| LAN access UX (staff vào cell không cần biết IP) | MISSING | mDNS/`cell-<code>.local` — §7.6 |
| Single-writer fencing (generation/epoch) | MISSING | `Cell` entity chưa có generation field |
| Device identity = WG keypair + hw fingerprint | PARTIAL | keypair có sẵn on-box; chưa formalize |
| Edge monitoring agent (metrics→cloud) | MISSING | §10 spec, chưa có component |
| Disk-full degraded mode | MISSING | spec §4.4, chưa implement |
| Tenant isolation test trên cell | PARTIAL | mechanism có sẵn; chưa test trên cell context |
| PC replacement procedure (fencing + restore e2e) | PARTIAL | restore drill có; fencing chưa |
| Offline local receipt numbering | MISSING | §6.4 |
| Device token rotation/revocation | MISSING | §7.3 spec, chưa implement |

---

# 3. TARGET ARCHITECTURE

## 3.1. Logical

```text
                    INTERNET
                        |
        ┌─── VAN AN CLOUD (đang chạy — KHÔNG đổi) ───┐
        │  vanan-gateway (nginx; relay OPTIONAL)     │── provision API: box announce/approve
        │  Gateway API: Orders/Accounting/Tenants    │
        │  vanan-wg-hub: WG 10.99.0.1 + NATS leaf    │── leaf listen 7422 + WG endpoint :51820
        │  ShopERP cloud instances (buyers online)   │── buyers KHÔNG bao giờ chạm box
        └───────────────────┬────────────────────────┘
                            │  WireGuard 10.99.0.0/24 — box DIAL-OUT từ sau NAT shop
                            │  NATS leaf (JetStream buffer 2 chiều)
                ┌───────────┴───────────┐
                │   MICRO EDGE CELL     │  = ShopInstance bound (CellId)
                │  fanless N100/4GB     │
                │  docker-compose.cell  │  postgres · redis · nats-leaf
                │  + first-boot agent   │  shoperp(:5000) · backup-sidecar
                └───────────┬───────────┘
                            │ LAN — staff truy cập http://cell-<code>.local:5000 (mDNS)
                  POS / Kitchen / Staff / Owner tablets
```

**Khác v2.0:** mini cell **không có public ingress mặc định** — không DNS record, không cert, không relay block per-cell. Staff đi LAN, admin đi WG, buyers đi Cloud. Đây là quyết định làm PnP khả thi (bỏ 3 bước per-cell: DNS + certbot + template).

## 3.2. Data flows (4 luồng)

| # | Luồng | Kênh | Tình trạng |
|---|---|---|---|
| F1 | Cloud→Cell order delivery (buyer online) | NATS leaf sub `vanan.cloud.order.created.{shopInstanceId}` → `OrderSyncSubscriber` → cell PG | ✅ leaf proven; subscriber wiring verify trên cell = S1 scope |
| F2 | Cell→Cloud business events (POS-created orders/payments) | Transactional outbox (cell PG) → publish leaf → hub → central ingest — S1 matrix T1/T2/T4 | 🟡 **gap chính** |
| F3 | Staff traffic (LAN) | HTTP trực tiếp `http://cell-<code>.local:5000` (mDNS) hoặc LAN IP — không qua WG | ✅ stack sẵn; cần mDNS + UX test |
| F4 | Admin/ops traffic | SSH/HTTP qua WG từ hub (jump path đã prove) — **không cần public relay** | ✅ proven |

**Quyết định transport (D-TR):** NATS leaf + JetStream là kênh sync **chính** (đã prove buffer/replay). HTTPS chỉ cho provision API + fallback ops. Không xây kênh HTTPS-outbox song song.

## 3.3. Cloud–Edge boundary

Edge: POS/local ops, local receipt, durable outbox, local DB, sync leaf, backup push, health heartbeat.
Cloud: Orders SoT + Accounting + Voucher sequence + Identity + Buyer PWA + CRM/Loyalty global + AI + marketplace + monitoring + fleet mgmt + backup store + **provision service (mới)**.

---

# 4. FUNCTIONAL REQUIREMENTS

## 4.1. Local operations (Edge, LAN)

- FR-1: POS/tạo đơn/cập nhật/thanh toán được phép/in receipt local qua `http://cell-<code>.local:5000` — cùng ShopERP image prod (`vanan-shoperp`), không fork code.
- FR-2: Phân loại: **Offline-Allowed** (POS, order, payment local, receipt, kitchen display) · **Online-Required** (accounting post, voucher number, loyalty global, catalog publish) · **Deferred** (còn lại → queue).
- FR-3: Boot không cần Internet (compose `restart: unless-stopped`; verify bằng reboot test trên box thật).
- FR-4: p95 local request ≤ 500ms workload thống nhất — measure trên box thật (lab VM shared-core không tính làm hardware evidence).

## 4.2. Multi-tenant trên một cell

- FR-5: `Cell 1:1 ShopInstance 1:N Tenants (5–10)` — khớp invariant enroll đã build. Không database-per-tenant; dùng tenant partition sẵn có của ShopERP.
- FR-6: Tenant isolation server-side — mechanism sẵn có; **phải thêm test chạy trên cell context** (RV layer).

## 4.3. Offline behavior

- FR-7: WAN loss → cell tiếp tục Offline-Allowed ops (drill-proven ở mức stack; Phase A prove ở mức transaction/order).
- FR-8: **Offline staff auth**: session hiện hữu tiếp tục + local auth fallback bằng credential đã cache trong cell DB (`PlatformUsers` trong cell ShopERP DB — pattern `rv-sysadmin` đã dùng). Không yêu cầu cloud call để duy trì session đang mở.
- FR-9: Offline receipt numbering — local sequence riêng (`RC-<cellcode>-<seq>`), tách khỏi central voucher number (§6).

## 4.4. Disk-full degraded mode

- FR-10: Threshold 70/80/90% — warn/critical/emergency. Khi không còn khả năng persist: **từ chối nhận giao dịch mới**, không xóa outbox/WAL chưa ACK (implementation = monitoring agent §10 + guard trong outbox writer).

---

# 5. SYNCHRONIZATION (kênh chính: NATS leaf)

## 5.1. Transactional outbox (F2 — gap chính)

- SY-1: Business tx + outbox event commit nguyên tử trong cell PG.
- SY-2: Publisher (reuse `SimpleOutboxProcessor`/`NatsSyncWorker` pattern) publish lên subject cell-scoped `vanan.cell.{cellCode}.events` — leaf forward → hub → central subscriber.
- SY-3: Cloud ingest idempotent — eventId stable (reuse pattern `ShopInstanceId`-routed delivery đã có).
- SY-4: ACK durable — chỉ đánh dấu synced sau central commit + ack event xuống cell qua leaf.
- SY-5: Retry exponential backoff + jitter + DLQ + backlog metric.

## 5.2. Cloud→Cell (F1)

- SY-6: `OrderSyncSubscriber` + routed subject — pattern prod; verify trên cell = test case Phase A.
- SY-7: Buffer tại leaf JetStream `EDGE_BUF` (persist qua WAN gap, auto-flush — **đã prove**).

## 5.3. Conflict rules

- Orders/payments: **Edge-created = edge-owned cho transaction data**; status/fulfillment updates hai phía theo versioning sẵn có (`OrderSyncSubscriber` direction rules hiện tại).
- Catalog/config: **Cloud-owned** → cell read-through cache.
- Không Last-Write-Wins mặc định.

---

# 6. ACCOUNTING BOUNDARY (giữ nguyên + reuse S1 assets)

- AC-1: Central Accounting Engine **không** chạy trên box — giữ ở Cloud (Gateway/CoreHub).
- AC-2: Cell offline **không cấp voucher sequence** — pending queue; reconnect → cấp số trong cùng tx ghi CT, gap-free (`JournalPostingRetryWorker` + `EntryPostingStatus`/`PendingInvoiceQueue` đã có).
- AC-3: Local receipt ≠ accounting voucher (2 định danh — FR-9).
- AC-4: Reconcile daily per-cell: orders↔entries count/sum + sequence gap audit — report lên fleet UI.
- AC-5: Giao dịch đã cell-confirm không biến mất âm thầm — reconcile phải bắt được divergence.

---

# 7. CELL, DEVICE & ZERO-TOUCH PROVISIONING

## 7.1. Entities (đã có — reuse)

- `Cell` (DB SoT admin view) · `ShopInstance.CellId`/`Tenant.CellId` · `cells.json` (pipeline SoT, link qua `dbId`).
- **Add:** `Cell.Generation`/`EdgeEpoch` int — single-writer fencing (§7.2), nullable additive migration.
- **Add:** `Cell.DeviceFingerprint` (MAC/machine-id) + `Cell.ProvisionState` (Pending→Approved→Enrolled) — hỗ trợ PnP §7.4.

## 7.2. Single writer + replacement

- SW-1: 1 Cell = 1 writer instance tại 1 thời điểm (enroll 409 invariant = lớp 1; generation fencing = lớp 2 — gap).
- SW-2: Replace PC: revoke write (generation++) → box mới PnP enroll vào cùng Cell → restore từ restic latest → allow write. Old box reconnect: central check generation → từ chối ghi. **PnP làm replacement rẻ:** gửi box mới, cắm vào, approve, restore tự chạy.

## 7.3. Device identity

- DI-1: Device identity = **WG keypair on-box** (gen first-boot) + hardware fingerprint (machine-id/MAC) + `ShopInstance` binding — không shared fleet secret.
- DI-2: Token rotation/revocation — Phase B gap (spec-only, chưa có mechanism).

## 7.4. ZERO-TOUCH PROVISIONING — "plug and play" (§core requirement)

**Mục tiêu:** shop owner nhận box → cắm nguồn + ethernet → xong. Mọi bước kỹ thuật ở HQ hoặc tự động.

### 7.4.1. Golden image (factory)

- 1 image duy nhất cho mọi box: Ubuntu Server minimal + docker + compose files + **container images pre-pulled** (shoperp/postgres/redis/nats/restic — box không cần GHCR auth lúc boot) + `cell-agent` first-boot service + avahi-daemon (mDNS).
- Không secret nào trong image — identity tạo ra lúc first boot.

### 7.4.2. First-boot flow (announce → approve → auto-config)

```text
Box boot (shop, sau NAT, chỉ cần outbound Internet)
  │ 1. cell-agent: không thấy identity → gen WG keypair + đọc machine-id
  │ 2. POST https://api2.khachvip.online/api/v1/cells/announce
  │    { fingerprint, wgPubkey, imageVersion }   ← unauthenticated, chỉ "xin chào"
  │ 3. Poll GET /api/v1/cells/announce/{fingerprint}/status mỗi 30s
  ▼
HQ admin: /admin/cells thấy "Pending device" (fingerprint + pubkey)
  │ 4. Click Approve → gán vào Cell record (hoặc auto-match nếu đã pre-register serial)
  │    → server gen: WG IP, cell code, secrets bundle (restic pw, SA json — per-cell, gen lúc approve)
  ▼
Box: poll response = approved
  │ 5. Nhận provision bundle qua HTTPS: {wg0.conf, cellCode, shopInstanceId, env.cell, sa.json}
  │ 6. wg-quick up (dial-out hub:51820 — qua NAT không vấn đề, UDP outbound)
  │ 7. docker compose up (images đã pre-pull) → /health 200
  │ 8. Heartbeat lên hub → admin thấy cell Green
```

**Shop effort: cắm 2 dây.** HQ effort: 1 click approve + gán tenants.

### 7.4.3. Security model của announce endpoint

- Announce endpoint unauthenticated nhưng **không cấp gì** — chỉ ghi pending record. Không credential nào rời server trước khi admin approve.
- Anti-squat: approve có thể yêu cầu match serial đã pre-register khi ship box; rate-limit announce; fingerprint collision → alert.
- Secrets chỉ truyền trong poll response sau approve (TLS) — hoặc đợi WG up rồi push (defense in depth, Phase B).

### 7.4.4. Reuse mapping

| Bước | Reuse |
|---|---|
| Gen WG keypair on-box | `provision-cell.sh` logic — port vào `cell-agent` (systemd oneshot) |
| Add peer to hub | `hub-add-peer.sh` — trigger server-side lúc approve |
| Compose + env | `.env.cell.example` + `deploy-cell-stack.sh` render pattern — render server-side, gửi trong bundle |
| Fleet UI | `Cells.razor` + `CellFleetService` — thêm "Pending devices" section + Approve action |
| Announce API | `CellsController` — thêm 2 endpoint (announce + status poll) |

## 7.5. Public ingress — OPTIONAL (không mặc định)

- Mini cell mặc định **không có** `api-<code>` DNS/relay/cert. Remote admin qua WG (jump qua hub — đã prove).
- Nếu 1 cell cần remote access không-qua-ops (vd owner xem từ xa) → bật relay theo recipe `@@EXT_DOMAIN@@` đã có — per-cell opt-in, không phải bước provisioning bắt buộc.

## 7.6. LAN access (staff UX)

- Box chạy `avahi-daemon` → advertise `cell-<code>.local` — staff mở `http://cell-<code>.local:5000` trên máy/tablet bất kỳ trong LAN. Không cần biết IP, không cần DHCP reservation.
- Fallback: in LAN IP lên first-boot log + admin UI hiển thị last-seen LAN IP (box report trong announce/heartbeat).

---

# 8. SECURITY

- SE-1: Outbound-only từ cell (WG dial-out qua NAT) — **không một port inbound nào** trên router shop; không cần port-forward, UPnP, hay NAT config. Đây là lý do PnP khả thi về mặt network.
- SE-2: Secrets on-box only (`/opt/vanan-cell/secrets/` 600) — gen per-cell lúc approve, không trong image, không trong repo.
- SE-3: `deploy` user key-only (`*`); SSH chỉ qua WG/hub — ops-only, không cần cho staff.
- SE-4: Encryption at rest — **KHÔNG LUKS ở v1** (box phải auto-boot không passphrase sau mất điện; trộm box → revoke device + rotate secrets). Accepted risk, re-eval ở rollout.
- SE-5: LAN-side HTTP plaintext trong LAN shop (accepted — LAN tin cậy vật lý; staff dùng nội bộ).
- SE-6: Firewall box: default-deny inbound trừ LAN ports (22 WG-only, 5000 LAN, 5353 mDNS) + outbound only.
- SE-7: Physical: box fanless nhỏ → dễ thất lạc — gắn asset tag + quy trình revoke 1 click (thêm "Revoke" vào /admin/cells cùng Approve).

---

# 9. BACKUP & DR (đã proven — giữ recipe)

- BK-1: `backup-sidecar.sh` hourly → restic `gs:vanan-edge-lab-backup/restic/<cellCode>` — repo riêng per-cell, `RESTIC_PASSWORD` gen lúc approve.
- BK-2: `archive_mode=on` + `wal_archive` → WAL trong mọi snapshot.
- BK-3: Retention cứng bucket lock 30d (đã apply); restic forget = metadata only.
- BK-4: `--no-lock` mọi restic op (lesson đã trả giá).
- BK-5: **Replacement flow:** box mới PnP enroll cùng cell → bundle kèm SA+restic pw → first action sau stack up = `restic restore latest` → box cũ fencing-out. Thời gian thay box mục tiêu: <30 phút tay-chạm.
- BK-6: RPO ≤ 1h, RTO ≤ 4h (box mới + PnP + restore) — chốt sau pilot.

---

# 10. MONITORING (edge agent tối giản — gap)

- MO-1: Edge Agent = sidecar nhẹ trong compose (cùng `cell-agent` làm provisioning — 1 binary 2 vai trò): CPU/RAM/disk/db-health/leafz/outbox-backlog/last-sync → push qua leaf `vanan.cell.{code}.metrics` mỗi 60s → fleet UI.
- MO-2: Heartbeat: `LastHealthCheck`/`HealthStatus` fields đã có — agent feed vào (kể cả trước approve: announce poll = heartbeat thô).
- MO-3: Alerts: offline >5m, disk 70/80/90, outbox backlog age >1h, backup overdue >26h, leaf disconnected >5m.
- MO-4: Logs: reuse Seq pipeline — ship essential logs qua leaf, volume giới hạn.

---

# 11. HARDWARE & RESOURCE BUDGET

## 11.1. Target box

Fanless mini PC — Intel N100-class (4C/4T Alder Lake-N, ~6W) hoặc i3 fanless; RAM 4GB; SSD 128GB NVMe/SATA; 1×GbE; USB-C/DC power. Ví dụ class: Beelink Mini S12 / GMKtec NucBox G3 (~$130–180) + mini UPS DC (~$40–60).

- UPS **required** — DC mini-UPS 12V đủ giữ box 15–30 phút (crash-boundary order loss là rủi ro nghiệp vụ).
- BIOS: auto-power-on after AC loss (bắt buộc set khi flash image — ghi vào checklist factory).
- Không màn hình/bàn phím cần thiết (headless); cài chữ "cắm xanh-lan" bằng LED system LED là đủ.

## 11.2. Compose resource limits (bắt buộc — 4GB là trần cứng)

| Service | mem_limit mục tiêu | Căn cứ |
|---|---:|---|
| postgres | 512MB | 5–10 tenants → workload rất thấp |
| shoperp | 1.5GB | Blazor Server + EF — component nặng nhất |
| nats | 128MB | leaf + JetStream file store |
| redis | 128MB | backplane/cache nhẹ |
| backup | 128MB | restic |
| cell-agent | 64MB | provisioning + metrics |
| Headroom | ~1.4GB | OS + burst + docker overhead |

> Lab chạy trên 2GB **không limit** → Phase pilot bắt buộc `mem_limit` + `docker stats` peak 7 ngày. Nếu peak >3.2GB → giảm footprint (không swap-as-RAM).

## 11.3. Disk budget (128GB)

OS 12GB · images+containers 15GB · app/config 5GB · PG data 20GB (scale nhỏ hơn → giảm từ 30) · wal_archive 10GB · logs 5GB · restic staging 15GB · reserve còn lại. Log rotation `json-file max 10m×3` đã có.

---

# 12. ROADMAP (re-phase theo hiện trạng — S2 infra done)

## Phase A — PnP provisioning + cell write-path ← **phase hiện tại, gộp 2 track**

Track PnP (mới — requirement hạng nhất):
- `cell-agent` first-boot: gen keypair + fingerprint + announce/poll + apply bundle + wg up + compose up.
- `POST /cells/announce` + `GET /cells/announce/{fp}/status` + pending-approve UI trong `/admin/cells`.
- Golden image build script (cloud-init hoặc first-boot systemd + pre-pulled images).
- mDNS advertise `cell-<code>.local`.
- Bundle render server-side (env.cell + wg0.conf + secrets gen per-cell).

Track S1 carry-over:
- Outbox publication F2 end-to-end trên cell (event → leaf → hub → central ingest + ACK).
- T1–T6 matrix green trên stack cell thật.
- Offline staff auth (FR-8) + local receipt numbering (FR-9).

**Gate:** box flash image → cắm điện+LAN → approve → stack green, **0 phút SSH**; WAN-loss drill assert transaction level.

## Phase B — Lifecycle & ops hardening

- `Cell.Generation` fencing + replacement e2e (PnP làm replacement gần-free).
- Device token rotation/revocation + Revoke button.
- cell-agent metrics + alerts; Seq log shipping.
- mem_limit tuning + 7-day `docker stats` trên box thật.
- **Gate:** PC replacement drill e2e <30 phút tay-chạm.

## Phase C — Pilot (1 box thật tại 1 shop)

- N100/4GB/128GB + UPS; flash golden image; ship tới shop.
- 5–10 tenants thật, 3–10 staff LAN, 50–100 buyers qua Cloud.
- Soak: WAN outage 1h + 4h, power loss (UPS test + crash test), disk threshold, duplicate delivery, PC replacement.
- **Gate:** acceptance §13 trên số đo thật.

## Phase D — Controlled rollout (ngoài scope)

- Fleet ≥3 cells; factory pipeline (flash+N image); runbook; capacity report.

---

# 13. DEFINITION OF DONE — ACCEPTANCE GATES (cuối Phase C)

## 13.1. Plug-and-play gates (đích cốt lõi)

1. **Zero-touch:** box mới flash → cắm nguồn+ethernet tại shop → admin approve → stack green ≤10 phút. **Không một lệnh SSH/console/màn hình/bàn phím nào tại shop.**
2. **Zero-OS-setup tại shop:** box nhận về đã có Ubuntu sẵn trong image — shop chỉ cắm 2 dây. Quy trình flash tại HQ = 1 script ghi image ≤15 phút, làm được bởi nhân viên không-chuyên-môn theo checklist.
3. **Zero network config:** hoạt động sau router NAT shop bất kỳ với outbound Internet — không port-forward, không static IP, không DHCP reservation (staff vào qua `cell-<code>.local` mDNS).
4. **Zero-touch update:** push code → `cd-cell.yml` deploy → không ai chạm box.
5. **Zero-ops routine:** backup/sync/heartbeat hoàn toàn tự động — shop không có tác vụ vận hành định kỳ nào.

## 13.2. Nhân sự gates (vận hành không cần chuyên môn)

6. Nhân viên không-chuyên-môn làm được độc lập sau nửa ngày đào tạo: flash box, approve/revoke trên `/admin/cells`, đọc alert dashboard.
7. Replacement: box chết → revoke → ship box mới → PnP → `restic restore` → online lại, **tổng tay-chạm <30 phút, không cần kỹ thuật viên ra shop**.
8. Ops có runbook cho sự cố phổ biến (box không announce → checklist đèn/ethernet/Internet shop) — không cần dev cho sự cố tier-1.

## 13.3. Resilience & correctness gates

9. Boot + full stack không Internet.
10. Mất điện <30 phút: UPS giữ box sống; mất điện lâu: auto-power-on + stack tự phục hồi khi điện trở lại — không can thiệp.
11. LAN POS p95 ≤500ms trên **N100/4GB thật**.
12. WAN outage 4h: 0 giao dịch confirmed bị mất; entries post đủ sau heal; sequence gap-free.
13. Duplicate delivery + ACK-loss không duplicate (idempotency).
14. Offline staff auth hoạt động suốt outage.
15. Tenant isolation test trên cell pass.

## 13.4. Resource & cost gates

16. RAM peak ≤3.2GB (limit-respecting, `docker stats` 7 ngày); disk alerts 70/80/90 hoạt động.
17. Backup restore verified + fencing chặn box cũ ghi.
18. Reconcile daily chạy + bắt divergence test-case.
19. Rollback path documented cho deploy update.
20. BoM/box ≤ ~$250.

---

# 14. OUT OF SCOPE

Proxmox/VM/k8s · local AI/voice/video/livestream · local central accounting/loyalty-global · Prometheus/Grafana local · buyer public traffic vào box · full DB replication · multi-box HA per cell · cellular/LTE failover (Phase D+ nếu shop cần) · public ingress mặc định (optional opt-in §7.5).

---

# 15. APPENDIX — DECISIONS LOCKED

| ID | Quyết định | Trạng thái |
|---|---|---|
| D-WGH | WG hub instance riêng (`vanan-wg-hub`), subnet `10.99.0.0/24` | ✅ built |
| D-BKP | restic → GCS retention-lock bucket | ✅ built + locked |
| D-3 | Relay trên control plane proven (gateway peer `10.99.0.2`, 209–287ms) | ✅ validated — nhưng optional cho mini cell |
| D-TR | Sync = NATS leaf + JetStream (không HTTPS-outbox song song) | ✅ locked |
| D-DB | Local DB = PostgreSQL (SQLite path có migration drift thật — defect 2026-12-06) | ✅ locked |
| **D-PNP** | **Provision = announce→approve qua HTTPS, golden image, 0 SSH tại shop** | 🆕 locked bởi SRS này — Phase A |
| **D-INGRESS** | **Mini cell không public ingress mặc định; staff=LAN/mDNS, admin=WG, relay=opt-in** | 🆕 locked bởi SRS này |
| D-AUTH | Offline staff auth = cached credentials trong cell DB | 🆕 spec — Phase A |
| D-FENC | Single-writer = enroll 1:1 + generation fencing | 🆕 spec — Phase B |
| D-ENC | Không LUKS v1 (auto-boot sau mất điện; revoke+rotate thay thế) | 🆕 spec — Phase B |

**Evidence anchors:** verify `verify-s2-1/2/3/4` GREEN · `drill-wan-loss`×3 · `drill-restore`×3 · `buffer-test-s2-8` PASS · `cd-cell` run 47668960728 · RV sweep 38/38 · task card `task_edge_cell_s2_virtual_edge_lab.md` §8 (gate 6/6).
