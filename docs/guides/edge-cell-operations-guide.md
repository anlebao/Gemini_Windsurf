# Edge Cell — Hướng dẫn sử dụng, vận hành & mở rộng

> Phiên bản: v1.1 (2026-12-08) · Trạng thái: Phase A (PA-1→11) hoàn tất, cell-lab đang chạy production-verified
> Audience: ops/deploy engineer + SystemAdmin · Tài liệu nguồn: SRS `docs/requirements/SRS_VanAn_EdgeCell_Model_v1.0.md`, master plan `docs/AI/plans/edge-cell-model-master-plan.md`, task cards `docs/AI/tasks/edge_cell_model/`

---

## 1. Kiến trúc tổng quan

Một **cell** = 1 deployment unit độc lập (mini PC Proxmox VE tại site, hoặc VM lab) chạy trọn stack ShopERP + PostgreSQL local + NATS leaf. Cell hoạt động **tự chủ khi mất WAN** (order, in bill, auth cached) và đồng bộ hai chiều về central khi có mạng.

```
┌─ CELL (site khách hàng / VM lab) ─────────────┐      WireGuard tunnel (10.99.0.0/24)
│  vanan-cell-shoperp   (ShopERP :80, SQLite)    │      ┌───────────────────────────┐
│  vanan-cell-postgres  (PG :5432, WAL archive)  │─────▶│  vanan-wg-hub  (Jakarta)   │
│  vanan-cell-nats      (NATS leaf :4222/7422)   │      │   WG endpoint :51820       │
│  cell-agent (systemd, PnP + heartbeat)         │      │   NATS hub leaf :7422      │
│  backup-sidecar (restic → GCS locked bucket)   │      │   hub-agent (peer recon.)  │
└───────────────────────────────────────────────┘      └───────────┬───────────────┘
                                                                   │ NATS leaf
                                                       ┌───────────▼───────────────┐
                                                       │  vanan-gateway (SG)        │
                                                       │   api2.khachvip.online     │
                                                       │   CellsController /api/v1  │
                                                       │   DataSyncSubscriber       │
                                                       │   VanAnCoreHub PG          │
                                                       └───────────────────────────┘
```

**Đường dữ liệu chính:**

| Hướng | Kênh | Ví dụ |
|---|---|---|
| Cell → Central | Outbox (SQLite) → `NatsSyncWorker` stamp headers → leaf → `DataSyncSubscriber` → PG + ACK → `SyncedAt` | order paid, receipt number, settings up-sync |
| Central → Cell | Event `vanan.cloud.*` → leaf → `TenantSyncSubscriber`/`UserSyncSubscriber` → SQLite | tenant profile, feature settings (PA-11), users (PA-9) |
| Durable | `SyncResendCount` + `ProcessedSyncEvents` dedup — event không mất khi WAN flap | verified PA-7 |

**Nguyên tắc bất biến:**
- 1 cell = 1 `ShopInstance` — route sync theo `ShopInstanceId`.
- SQLite trên cell = source of truth nghiệp vụ local; PG central = source of truth tổng.
- Cell **không expose public port** — chỉ reachable qua WG IP `10.99.0.x`; ingress public đi qua relay.
- Accounting giữ **centralized** (SRS §16.9) — cell sinh `AccountingEntry` local trên SQLite rồi sync; KHÔNG shard PG accounting xuống box.

### Cơ chế: Edge cell + Full GCP sống chung (hybrid fleet)

Hệ thống vận hành **hai chế độ tenant song song** trên cùng một control plane — không phải "toàn bộ cloud" hay "toàn bộ edge", mà từng tenant chọn chế độ theo nhu cầu site:

| | **Full GCP (cloud-only)** | **Edge cell (cell-bound)** |
|---|---|---|
| Điều kiện | `Tenant.CellId = null` (mặc định tenant mới) | `Tenant.CellId = {cell}` + `Tenant.ShopInstanceId = {instance của cell}` |
| Nghiệp vụ chạy | 100% trên GCP — PG central + ShopERP VPS | Tại site trên mini PC — SQLite local = source of truth nghiệp vụ local |
| Khi mất WAN | Gián đoạn (như mô hình cũ) | **Tiếp tục bán hàng** — POS offline, auth cached, biên lai `RC-*` local, outbox buffer rồi resend khi có mạng (verified PA-7) |
| Phần cứng | Không cần | 1 mini PC Proxmox VE tại site (~18tr pilot BOM) |
| Ingress public | ShopERP VPS có URL trực tiếp | Không có public IP — qua `Cell.IngressRelayRoute` (relay tại hub); `ShopInstance.BaseUrl` = `https://{relay-route}` |
| Accounting | Entry trực tiếp trên PG | Entry sinh local → sync về cùng PG (centralized, không shard) |

**Binding model (đã enforce trong code):**
- `1 cell = 1 ShopInstance` — `EnrollShopInstanceAsync` throw nếu cell đã có instance (pilot invariant).
- `1 instance ≤ MaxTenants` (default 50; owner directive ~100 tenants/box) — nhiều tenant bound cùng cell qua `Tenant.CellId` + `Tenant.ShopInstanceId`.
- `Tenant.CellId` có thể null ngay cả khi tenant đã gán `ShopInstanceId` thuộc cell — UI `/admin/tenants` fallback qua `ShopInstance.CellId` (cột Cell) khi trường Tenant chưa set.

**Điểm chia đường duy nhất = order routing.** Khách/KhachLink luôn vào `api2.khachvip.online` (gateway) — không phân biệt chế độ. Gateway tạo order trên PG (Order Creator mode) rồi publish `vanan.cloud.order.created.{shopInstanceId}`:
- Instance **cloud** (`CellId=null`) → ShopERP VPS nhận NATS trực tiếp.
- Instance **cell** (`CellId={id}`) → NATS leaf qua tunnel WG → cell nhận.

Từ góc nhìn routing code, 2 loại instance chỉ khác `CellId`/`BaseUrl` — **cùng một subject convention, cùng một subscriber path**; cloud ShopERP và cell ShopERP chạy cùng image (cd-cell deploy cùng commit với gateway).

**Failure domain tách biệt:** cell down → chỉ tenants bound cell đó bị ảnh hưởng, fleet cloud-only không động chạm; central down → cell tự chủ + resync sau (outbox + `ProcessedSyncEvents` dedup); WAN flap → cell-buffered, không mất event (khác với down-sync cloud→cell là fire-and-forget — caveat §9).

**Quyết định đặt tenant lên cell:** site cần offline-resilience (quán ăn/cafe, khu vực WAN không ổn định, yêu cầu không gián đoạn bán hàng) → đặt box tại site; tenant online-only/nhỏ → giữ full GCP, không tốn phần cứng. Chuyển tenant cloud→cell hiện là thao tác ops (set `Tenant.CellId` + `ShopInstanceId` khi enroll) — tool migrate dữ liệu tenant giữa hai chế độ nằm trong roadmap (§9).

**Số hiện tại (prod, 2026-12-08):** 163 tenants — phần lớn cloud-only; cell-lab là cell duy nhất live (lab verification), pilot site thật (Vạn An Cafe) theo S2 gate decisions.

---

## 2. Thành phần & cổng

### Trên cell box

| Thành phần | Cổng | Ghi chú |
|---|---|---|
| `vanan-cell-shoperp` | :80 (docker net) | ShopERP cell — SQLite `/app/keys/vanan_shoperp.db` |
| `vanan-cell-postgres` | :5432 | `POSTGRES_DB=VanAnCell`, WAL archive → `cell_wal_archive` |
| `vanan-cell-nats` | :4222 client, :8222 http, leaf → `10.99.0.1:7422` | JetStream local buffer khi WAN loss |
| `cell-agent` (systemd) | — | PnP announce/claim + heartbeat 5 phút |
| `backup-sidecar` | — | restic → `gs://vanan-prod-cell-backups` (retention lock) |
| WireGuard `wg0` | UDP 51820 | `cell-private.key` sinh on-box, **không rời VM** |

### Trên hub (`vanan-wg-hub`, asia-southeast2-a)

| Thành phần | Cổng |
|---|---|
| WG endpoint | UDP 51820 (ext) |
| NATS hub leaf listener | `10.99.0.2:7422` (WG-only) |
| `hub-agent` | peer reconcile theo `Cells` table |

### Trên gateway (`vanan-gateway`, asia-southeast1-a)

| Endpoint | Auth | Mục đích |
|---|---|---|
| `POST /api/v1/cells/announce` | public | cell tự đăng ký (idempotent) |
| `GET /api/v1/cells/announce/{fp}/status` | public | cell poll provisionState |
| `POST /api/v1/cells/announce/{fp}/claim` | public | cell lấy bundle 1 lần |
| `POST /api/v1/cells/{id}/approve` | SystemAdmin | duyệt cell pending |
| `POST /api/v1/cells/{id}/enroll-instance` | SystemAdmin | tạo ShopInstance binding |
| `POST /api/v1/cells/{id}/health-check` | SystemAdmin | probe `/health` qua WG |
| `GET /api/v1/cells/{code}/receipts` | SystemAdmin | reconcile biên lai↔voucher (PA-10) |
| `GET/PUT /api/v1/tenants/{id}/accounting-posting` | SystemAdmin | toggle đăng bút toán (PA-11) |
| `/admin/cells` (Blazor) | SystemAdmin | fleet UI + approve/reject |

---

## 3. Vận hành hằng ngày

### 3.1 Health check nhanh

```bash
# Cell containers (SSH qua gcloud)
gcloud compute ssh vanan-cell-lab --zone=asia-southeast2-a --quiet \
  --command='sudo docker ps --format "{{.Names}} {{.Status}}"'

# Cell agent log (PnP + heartbeat)
gcloud compute ssh vanan-cell-lab --zone=asia-southeast2-a --quiet \
  --command='sudo journalctl -u cell-agent -n 50 --no-pager'

# ShopERP log — tìm lỗi thật (bỏ noise cột "Error" của SELECT)
gcloud compute ssh vanan-cell-lab --zone=asia-southeast2-a --quiet \
  --command='sudo docker logs vanan-cell-shoperp --since 1h 2>&1 | grep -iE "exception|fail" | head'

# WG link từ hub (handshake phải < 3 phút)
gcloud compute ssh vanan-wg-hub --zone=asia-southeast2-a --quiet \
  --command='sudo wg show wg0'

# Gateway
gcloud compute ssh vanan-gateway --zone=asia-southeast1-a --quiet \
  --command='sudo docker ps --format "{{.Names}} {{.Status}}" | grep gateway'
curl -s https://api2.khachvip.online/health   # expect 200
```

### 3.2 Verify sync chain đầu-cuối (30–120s)

```bash
bash scripts/edge-lab/verify/pa-7-writepath.sh
# PASS khi: probe → ProcessedSyncEvents=1 → SyncedAt stamped
#           → lost-ACK resend → re-ACK → dedup held (PSE vẫn =1)
```

### 3.3 Kiểm tra trạng thái outbox trên cell

```bash
DB=/var/lib/docker/volumes/vanan-cell_cell_shoperp_data/_data/vanan_shoperp.db
gcloud compute ssh vanan-cell-lab --zone=asia-southeast2-a --quiet --command="
  sudo sqlite3 $DB \"SELECT COUNT(*) pending, IFNULL(SUM(SyncResendCount),0) resends
                   FROM OutboxMessages WHERE Status=2 AND SyncedAt IS NULL;\"
  sudo sqlite3 $DB \"SELECT Id, EventType, SyncResendCount FROM OutboxMessages
                   WHERE SyncedAt IS NULL AND Status=2 LIMIT 5;\""
```

`pending=0` = sync đã hết. Resend loop mặc định 60s × 720 lần (`Sync:AwaitAck`).

### 3.4 Chức năng người dùng — đường vào QUA UI (không cần API)

| Chức năng | Ai dùng | Đường vào |
|---|---|---|
| Duyệt/từ chối cell mới | SystemAdmin | **Sitemap → `/admin/cells`** → bảng "Chờ duyệt" → nút **Approve** (nhập code + siteId) / **Reject** |
| Health-check cell | SystemAdmin | `/admin/cells` → nút **Health check** trên từng dòng cell |
| Xem tenant bound vào cell | SystemAdmin | `/admin/cells` → cột **Bound tenants** |
| Bật/tắt đăng bút toán (PA-11) | SystemAdmin | **Sitemap → `/admin/tenants`** → Edit tenant → checkbox **"Cho phép đẩy dữ liệu sang kế toán (bút toán)"** |
| Bật/tắt đồng bộ kế toán (owner tự toggle) | Shop owner | **`/settings/shop-features`** → checkbox **"Đồng bộ kế toán"** |
| Đổi mật khẩu (PA-9) | Mọi user | Icon 🔑 trên `UserHeader` → **`/account/change-password`** |
| Số biên lai `RC-<cell>-<seq>` (PA-10) | Staff | Tự động trên **`PrintBill`** khi order paid |
| Offline indicator (PA-9) | Mọi user | **Banner vàng tự hiện** trong MainLayout khi cell mất WAN |

### 3.5 Accounting posting toggle (PA-11) — chi tiết

Flag canonical: `ShopFeatureSettings.Accounting_Sync_Enabled` — per-tenant, default `true`.

- **UI SystemAdmin**: `/admin/tenants` → Edit → checkbox → lưu → outbox `vanan.cloud.shop.feature.settings.changed` → cell tự cập nhật SQLite trong ~10s.
- **UI shop owner**: `/settings/shop-features` → checkbox "Đồng bộ kế toán" (hai chiều đều sync).
- **API (scripting)**: `PUT /api/v1/tenants/{id}/accounting-posting` body `{"enabled":false}`.
- OFF → order/completion/loyalty **vẫn ghi nhận + sync bình thường**, chỉ **0 `AccountingEntry` mới**. Bật lại **không đăng bù** backlog (documented policy).
- **Caveat**: cell đang offline lúc toggle thì miss event (core NATS leaf không buffer cloud→cell) — flag sẽ cập nhật ở lần up-sync settings tiếp theo hoặc restart cell.

### 3.6 Biên lai local (PA-10)

Format: `RC-<cellcode>-<seq>` — cấp trong cùng transaction `MarkPaidAsync` → **gap-free** (rollback không đốt số). Staff thấy trên `PrintBill`.

**Reconcile receipt ↔ voucher — UI**: `/admin/cells` → nút **"Biên lai"** trên dòng cell → card hiển thị summary (linked/pending/total) + bảng biên lai↔chứng từ. Endpoint relink-on-read: entries vừa heal tới sẽ được gắn voucher trước khi report.

**API (scripting)**:

```bash
curl -s -H "Authorization: Bearer $ADMIN_JWT" \
  https://api2.khachvip.online/api/v1/cells/cell-lab/receipts
# → {"cellCode":"cell-lab","totalReceipts":N,"linkedCount":M,"pendingCount":K,"rows":[...]}
```

---

## 4. Triển khai cell mới (PnP — zero SSH trên box)

Luồng chuẩn PA-5/PA-6 — đo được **~380s fresh→healthy**, zero SSH vào box (box tự announce):

```
box boot → cell-agent: gen WG keypair + fingerprint(machine-id+MAC)
  → POST announce → pending
  → admin approve (UI /admin/cells hoặc API)
  → box poll status → approved → POST claim → bundle
      {wgIp, hubPubkey, hubEndpoint, compose, .env.cell, sa.json}
  → render wg0.conf + .env.cell + secrets → wg-quick up → compose up
  → enrolled marker → heartbeat 5 phút
```

### 4.1 Tiền điều kiện

- Box Debian 12 + có `cell-agent.sh` + `cell-agent.service` (có sẵn trong **golden image** — xem §5.2).
- Site có outbound internet (box outbound-only, không cần inbound).
- `cells.json` entry + SystemAdmin để approve.

### 4.2 Thêm cell vào fleet registry

`cells.json` — source of truth cho CD matrix + admin UI:

```json
{
  "id": "cell-hanoi-01",
  "code": "cell-hanoi-01",
  "type": "edge",
  "siteId": "hanoi-store-01",
  "wgIp": "10.99.0.20",
  "gcpInstance": null,
  "gcpZone": null,
  "status": "provisioning",
  "dbId": "<guid-mới>",
  "ingressRoute": "api-hanoi01.khachvip.online",
  "deployUser": "deploy",
  "composeProject": "vanan-cell",
  "enabled": true
}
```

`wgIp` cấp từ pool `10.99.0.x` (tránh trùng — xem `wg show` trên hub). `gcpInstance/gcpZone=null` cho physical box (chỉ dùng cho lab VM trong drill scripts).

### 4.3 Approve + enroll

**UI (khuyên dùng):** `/admin/cells` → hàng pending → **Approve** → agent của box tự hoàn tất (~90s).

**API:**

```bash
TOKEN=<SystemAdmin JWT>
curl -X POST -H "Authorization: Bearer $TOKEN" \
  https://api2.khachvip.online/api/v1/cells/{cellId}/approve
curl -X POST -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -d '{"shopInstanceName":"Cell Hanoi 01"}' \
  https://api2.khachvip.online/api/v1/cells/{cellId}/enroll-instance
```

### 4.4 Xác nhận sau enroll

```bash
# Trên box: heartbeat + enrolled marker
ssh deploy@<box> 'sudo journalctl -u cell-agent -n 20; ls /opt/vanan-cell/.enrolled'

# Từ hub: WG peer có handshake + allowed-ips đúng
gcloud compute ssh vanan-wg-hub --zone=asia-southeast2-a --command='sudo wg show wg0'

# Sync chain
bash scripts/edge-lab/verify/pa-7-writepath.sh   # (với CELL_VM/override nếu lab)
```

### 4.5 Deploy image update qua CD (KHÔNG SSH tay)

```bash
gh workflow run cd-cell.yml -f cell_code=cell-hanoi-01 -f image_tag=<sha>
# hoặc cell_code=all — matrix động từ cells.json
```

Jump path: GH runner → `deploy@hub-ext` → `deploy@10.99.0.x` (WG). `deploy` user hardened — NOPASSWD chỉ docker/compose/health path.

---

## 5. Golden image & nhân bản phần cứng

### 5.1 Golden image `vanan-cell-golden-*` (family `vanan-cell`)

Scripts: `scripts/edge-lab/golden-image/`
- `cell-image-prep.sh` — 1 recipe 3 đường: GCE image / dd-clone / autoinstall USB.
- `build-gce-image.sh` — build image GCE từ VM template (pre-pull 6 images, reset machine-id).
- `flash-checklist.md` — checklist ghi USB/SSD cho box thật.

### 5.2 Box mới từ golden image

1. Flash image → boot. `cell-agent` chạy first-boot.
2. Fingerprint = `machine-id + MAC NIC vật lý` → clone image vẫn unique.
3. Box tự **announce** → admin approve → enrolled (§4.3).
4. `cell-agent` set `hostnamectl = CELL_CODE` → avahi publish `cell-<code>.local` (mDNS LAN — Phase C verify trên hardware thật; GCE VPC chặn multicast).

### 5.3 Drill kiểm chứng PnP (lab)

```bash
bash scripts/edge-lab/drill-pnp.sh
# Reset vanan-cell-lab về fresh → đo fresh→healthy. Gate: ≤600s.
# Lần chạy gần nhất: 122–140s. SSH chỉ dùng reset/observe — box thật không cần.
```

---

## 6. Backup & restore

- **Backup**: sidecar `deploy/cell/backup-sidecar.sh` — restic → `gs://vanan-prod-cell-backups` (retention-locked, SA `vanan-cell-backup@vanan-prod` objectAdmin-bucket-only, key `/opt/vanan-cell/secrets/sa.json` chmod 600 — bundle PnP tự render từ `EdgeCell__BackupSaJson`).
- **WAL archive**: `cell_wal_archive` volume → archive_command nội bộ → sidecar đẩy.
- **Restore drill**: `scripts/edge-lab/verify/drill-restore.sh`.
- **WAN-loss drill**: `scripts/edge-lab/verify/drill-wan-loss.sh` + `buffer-test-s2-8.sh` (JetStream buffer khi leaf down).

---

## 7. Troubleshooting

| Triệu chứng | Nguyên nhân điển hình | Cách xử lý |
|---|---|---|
| CD deploy fail "banner exchange" | `cells.json` `wgIp` stale sau re-provision box | `wg show` trên hub tìm IP thật → sửa cells.json → redeploy (đã xảy ra: `.10`→`.17`) |
| Outbox `pending` tăng không giảm | Leaf disconnect / central down | Check `vanan-cell-nats` log + `wg show` handshake; resend loop tự chạy 60s × 720 — KHÔNG xóa rows |
| `ProcessedSyncEvents` count >1 cùng EventId | Bug dedup — báo ngay, không tự vá | Check `DataSyncSubscriber` log gateway |
| Cell enrolled nhưng sync không chạy | `SHOP_INSTANCE_ID` sai/.env.cell thiếu | `grep SHOP_INSTANCE_ID /opt/vanan-cell/.env.cell` vs `ShopInstances` trên PG |
| Toggle accounting không xuống cell | Cell offline lúc event publish | Đợi up-sync settings tiếp theo hoặc `docker restart vanan-cell-shoperp` |
| SSH flap wave-pattern | Local→GCP packet loss (ISP), KHÔNG phải VM | Retry; serial console gateway không có sshd error = mạng local |
| `plocate`/IAP fail cùng wave | Cùng root cause mạng | `--tunnel-through-iap` cho gateway khi SSH direct flap |
| HTX backfill warning (đã fix `0e386b06`) | VO `.Value` trong `Contains` LINQ | Pattern Known Error #1 — nếu gặp tương tự: filter SQL trước, `.Value` in-memory |
| Cell fingerprint đổi sau clone | NIC ảo vào fingerprint | fingerprint chỉ lấy NIC vật lý — check `ls /sys/class/net` loại `br-/docker/veth/wg` |

### Lấy SystemAdmin JWT cho API ops (không lưu secret)

```bash
# Mint trên gateway VM — secret không rời box, chỉ token trả về (TTL 30 phút)
gcloud compute ssh vanan-gateway --zone=asia-southeast1-a --tunnel-through-iap --quiet \
  --command='sudo docker exec vanan-gateway-1 env | grep "^Jwt__Secret=" | python3 -c "
import sys,json,base64,hmac,hashlib,time
secret=sys.stdin.read().strip().split(\"=\",1)[1].encode()
b64=lambda d:base64.urlsafe_b64encode(d).rstrip(b\"=\").decode()
now=int(time.time())
h=b64(json.dumps({\"alg\":\"HS256\",\"typ\":\"JWT\"}).encode())
p=b64(json.dumps({\"sub\":\"ops\",\"http://schemas.microsoft.com/ws/2008/06/identity/claims/role\":\"SystemAdmin\",\"iss\":\"VanAnShopERP\",\"aud\":\"VanAnApi\",\"iat\":now,\"exp\":now+1800}).encode())
print(h+\".\"+p+\".\"+b64(hmac.new(secret,(h+\".\"+p).encode(),hashlib.sha256).digest()))"'
```

### Truy cập DB

```bash
# SQLite cell (đọc trên VM — EF ghi Guid UPPERCASE TEXT, queries phải uppercase)
sudo sqlite3 /var/lib/docker/volumes/vanan-cell_cell_shoperp_data/_data/vanan_shoperp.db

# PG cell
sudo docker exec -it vanan-cell-postgres psql -U vanan_admin -d VanAnCell

# PG central
sudo docker exec -it vanan-postgres-1 psql -U vanan_admin -d VanAnCoreHub
```

---

## 8. Checklist mở rộng fleet (tóm tắt)

- [ ] `cells.json`: thêm entry, cấp `wgIp` không trùng, `enabled:true`
- [ ] Golden image đã flash + `cell-agent.service` enabled
- [ ] Box boot → pending xuất hiện trên `/admin/cells` (hoặc `GET /api/v1/cells`)
- [ ] Approve + `enroll-instance` → chờ enrolled (~90s)
- [ ] `wg show` trên hub: peer mới có handshake
- [ ] `pa-7-writepath.sh` PASS trên cell mới
- [ ] `cd-cell.yml` deploy image mới nhất cho cell
- [ ] Tenant binding (`BoundTenants` trên `/admin/cells`) đúng site
- [ ] Backup SA `/opt/vanan-cell/secrets/sa.json` tồn tại (2312B, `vanan-cell-backup@`)
- [ ] Flag `Accounting_Sync_Enabled` đúng policy tenant (default ON)

---

## 9. Giới hạn đã biết & roadmap

| Giới hạn | Trạng thái |
|---|---|
| Cloud→cell events không buffered khi cell offline | Documented — catch-up qua up-sync; option startup-pull Phase B |
| mDNS `cell-<code>.local` chưa verify cross-VM | GCE chặn multicast — verify Phase C hardware |
| NATS TLS giữa leaf↔hub | Deferred S4 — đã encrypted trong WG tunnel |
| Loyalty roaming cross-cell | Pilot limitation documented |
| Cell-2 physical box | Phase B/C — S5 factory installer (USB zero-touch) là enabler |
| Tool migrate tenant cloud↔cell (move dữ liệu giữa 2 chế độ) | Chưa có — hiện chỉ bind lúc enroll (§1 hybrid fleet) |

**Trạng thái triển khai hiện tại (2026-12-07):** `cell-lab` (VM Jakarta `10.99.0.17`) chạy image `3cabe9b4`+ — toàn bộ PA-1→11 verified live: PnP 122s, WAN matrix T1–T6 green trên compose thật, sync chain dedup-proof, receipt numbering, posting toggle E2E.
