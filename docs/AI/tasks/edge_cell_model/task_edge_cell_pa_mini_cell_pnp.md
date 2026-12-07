# TASK CARD: EDGE-CELL Phase A — MINI CELL PNP PROVISIONING + WRITE-PATH v1

> **Status:** ACTIVE — **PA-1→4 + drill-pnp GATE PASSED 2026-12-07** (PA-2: announce/approve/claim/reject API 35/35 tests, deployed prod; PA-1: cell-agent GREEN 9/9; PA-3: wg-peers + hub-agent reconcile GREEN 6/6, live on vanan-wg-hub; PA-4: pending approve/reject UI bUnit 7/7. **drill-pnp ×3 GREEN: 140/123/115s fresh→healthy** (gate ≤600s) — announce→pending ~50s → approve→enrolled ~75s → WG handshake ~85s → hub→cell /health ~120s. Bugs vá qua drill: hubPublicKey empty→default real key, Jwt:Secret config key, enrolled-marker only after net_apply, systemd-run launch. **Backup SA wired e2e 2026-12-07** (`EDGECELL_BACKUP_SA_JSON` GH secret→`.env.gateway`→`EdgeCell__BackupSaJson`→bundle `secrets.saJson`→`/opt/vanan-cell/secrets/sa.json` — verified drill run 4: 2312B, client_email vanan-cell-backup@vanan-prod, drill-pnp ×4 GREEN 122s). **PA-5 golden image DONE 2026-12-07** — `golden-image/cell-image-prep.sh` (1 recipe 3 paths: GCE/dd-clone/autoinstall) + `build-gce-image.sh` + `flash-checklist.md`; image `vanan-cell-golden-pa5-golden-v1` (family `vanan-cell`, 6 images pre-pulled, machine-id reset). **`pa-5-golden-image.sh` GREEN: 380s fresh-VM→healthy, ZERO SSH on box** (self-announce 254s → approve → enrolled 306s → peer-diff tunnel IP → hub /health 200). **PA-6 mDNS DONE 2026-12-07** — `cell-agent` sets `hostnamectl = CELL_CODE` post-enroll (+one-shot for pre-PA-6 fleet) → avahi publishes `cell-<code>.local`; `pa-6-mdns.sh` GREEN (hostname set, .local resolves, LAN /health 200 từ hub). **Limit:** GCE VPC chặn multicast → cross-VM mDNS resolution verify ở Phase C hardware. **PA-7 write-path F2 DONE 2026-12-07** — resend-until-ACK durable sync e2e LIVE trên prod: cell outbox (`SyncedAt`/`SyncResendCount` cols) → `NatsSyncWorker` stamp headers (`X-Event-Id`/`X-Routing-Key`) + resend unacked (`Sync__AwaitAck`, 60s×720) → hub leaf → central `nats-central.conf` leaf listener `10.99.0.2:7422` → `DataSyncSubscriber` dedup `ProcessedSyncEvents` → ACK `vanan.cloud.cell.synced.{rk}` → `CellSyncAckSubscriber` → `MarkSyncedAsync`. **Evidence (probe 9C6BD9A7):** full loop ~40s; lost-ACK→resend (SyncResendCount=1)→re-ACK→PSE dedup held=1. Commits `4cf295d8`/`8080589a`/`fc224f82`/`d0ed9135`; 3598/3598 tests. Bugs vá: `Sync__AwaitAck` env→config dual-read, subject trailing-guid strip, SQLite Guid uppercase TEXT. **PA-8 DONE 2026-12-07** — `pa-8-t16-cell-stack.sh` GREEN **8/8 trên cell stack thật**: fixture external-target mode (`EDGECELL_TOXIPROXY_API`+`EDGECELL_ACCOUNTING_CS`) → toxiproxy container trên `vanan-cell_vanan-cell-network` → `vanan-cell-postgres` (real cell PG, 15-alpine, `edgecell_accounting` db); partition/heal toggles qua real proxy; migrations chạy trên cell PG; business=SQLite (=ShopERP provider). **PA-9 DONE 2026-12-08** — offline staff auth (nền có sẵn: `UserSyncSubscriber`→SQLite `PasswordHash`+bcrypt login, `TokenVersionApiClient` fail-open) + **self-service change-password**: `UserSelfService` chạy cả 2 phía (verify BCrypt → hash → SaveChanges → `user.password.changed` outbox event qua PA-7 resend-until-ACK + direct `vanan.cloud.user.upserted`); `UserManagementService` admin reset giờ propagate (vá gap central-reset không xuống cell); `DataSyncSubscriber` ingest `user.password.changed` → PG hash + `BumpTokenVersion` + republish upserted → mọi cell mirror refresh; `POST /api/users/me/password`; UI: `/account/change-password` page + `CellConnectivityService` (probe `{Gateway:BaseUrl}/health` 30s) + `OfflineBanner` amber trong MainLayout + Login offline notice + UserHeader key icon. **19/19 Core + 11/11 new bUnit + 497/497 ShopERP.Tests + 1388 Core regression.** Commit `9ac26052`. **PA-10 DONE 2026-12-08** — local receipt numbering `RC-<cellcode>-<seq>` (FR-9): `Order.LocalReceiptNumber` cấp trong `MarkPaidAsync` trước SaveChanges (sequence increment staged cùng ShopERPDbContext → atomic → gap-free); `CellReceiptSequences` SQLite-only; `LocalReceiptNumberService` no-op khi `Cell:Code` trống; payload `OrderPaymentConfirmed`/`OrderPaymentStatusChanged` mang `localReceiptNumber`+`cellCode`; central `CellReceipts` PG mirror upsert tại `SyncPaymentStatusAsync` (dedup CellCode+LRN unique); `CellReceiptReconcileService` link receipt↔entry (`Reference {orderId}-PMT-*`, tenant-scoped + client prefix); `GET /api/v1/cells/{code}/receipts` relink-on-read; PrintBill hiển thị số. **15/15 targeted + 502/502 ShopERP.Tests + 1396/1396 Core filtered.** Commit `d3856e6a`. **PA-11 DONE 2026-12-08** — accounting posting toggle: implement BẰNG flag canonical có sẵn `ShopFeatureSettingsEntity.Accounting_Sync_Enabled` (mapping cho `Tenant.AccountingPostingEnabled` trong spec — flag này ĐÃ là per-tenant + default true + tenant-settings sync; thêm flag Tenant mới = duplicate toggle). Gate đặt TRONG `OrderService.GenerateForPaymentAsync` + `GenerateAccountingEntriesAsync` (choke point — cover mọi caller kể cả `AccountingPostingIntentWorker` replay → drop = no retro-post đúng policy); down-sync MỚI: `vanan.cloud.shop.feature.settings.changed` → `TenantSyncSubscriber.SyncFeatureSettingsAsync` → `UpsertSyncedSettingsAsync` trên cell SQLite (vá gap "no subscriber" có sẵn); admin API `GET/PUT /api/v1/tenants/{id}/accounting-posting` (SystemAdmin) + toggle trong `TenantManagement.razor` edit modal + hint text `ShopFeatures.razor`. **10/10 new tests + 115/115 filtered + 502/502 ShopERP.Tests.** Còn: —)
> **Parent:** `docs/requirements/SRS_VanAn_MicroEdge_Cell_v3.0.md` §12 Phase A · `docs/AI/plans/edge-cell-model-master-plan.md`
> **Predecessor:** `task_edge_cell_s2_virtual_edge_lab.md` — CLOSED, gate 6/6 (2026-12-06)
> **Branch:** `main` — docs LOCAL-ONLY theo Doc Commit Policy; secrets không vào repo/conversation
> **Hard scope:** software + flow trên lab VMs (S2 fleet tái dùng). KHÔNG mua hardware (Phase C), KHÔNG đụng NATS bus production, KHÔNG hardening S4.
> **Target SRS:** fanless N100/4GB/128GB · 5–10 tenants · 50–100 buyers · **plug-and-play** (shop cắm 2 dây, không SSH/console/OS-setup tại shop)

## 1. Objective

Biến cell từ "engineer provision bằng tay" (S2 đã làm trên lab) thành **appliance plug-and-play**:

1. Box flash golden image → cắm nguồn+ethernet → tự announce → admin approve 1 click → stack green ≤10 phút, **0 lệnh SSH/console tại shop**.
2. Staff truy cập `http://cell-<code>.local:5000` qua mDNS — không cần biết IP.
3. Mini cell **không public ingress mặc định** (D-INGRESS): staff=LAN, admin=WG, buyers=Cloud. Relay opt-in.
4. Cell write-path (F2) wire end-to-end: order tạo trên cell → outbox → leaf → hub → central ingest + durable ACK (S1 assets carry-over vào cell context).
5. Offline staff auth + local receipt numbering — giữ USP "mất mạng vẫn bán".
6. **Accounting posting toggle** — SystemAdmin/shop owner bật-tắt việc sinh bút toán; tắt vẫn ghi nhận nghiệp vụ (order/loyalty), bật = hiện trạng.

## 2. Decisions LOCKED (từ SRS v3.0 §15 — PO approve khi approve card này)

- **D-PNP:** Provision = announce→approve qua HTTPS; golden image; 0 SSH tại shop.
- **D-INGRESS:** Mini cell không public ingress mặc định; relay `@@EXT_DOMAIN@@` là opt-in per-cell.
- **D-TR:** Sync = NATS leaf + JetStream (không HTTPS-outbox song song).
- **D-DB:** Cell DB = PostgreSQL.
- **D-AUTH:** Offline staff auth = cached credentials trong cell DB (`PlatformUsers` — pattern `rv-sysadmin`).
- **D-ENC:** Không LUKS v1 — auto-boot sau mất điện; revoke+rotate thay thế.

## 3. Non-negotiable constraints

- [ ] Golden image **không chứa secret nào** — identity + secrets sinh tại first-boot/approve-time, per-cell.
- [ ] Announce endpoint unauthenticated nhưng **không cấp credential/secret nào** — chỉ ghi pending record; secrets chỉ truyền sau admin approve.
- [ ] `mem_limit` bắt buộc trong compose khi ship image (4GB trần cứng — SRS §11.2).
- [ ] Zero impact production: announce API additive; không đụng NATS bus prod; migration additive-only (`Cell.DeviceFingerprint`, `Cell.ProvisionState`, `Cell.Generation`).
- [ ] Verify scripts viết TRƯỚC cho mọi slice (red→green, theo S2 TDD-infra pattern); drills assert tự động.
- [ ] `cells.json` vẫn là pipeline SoT; `Cell` DB row link qua `dbId` — PnP flow phải cập nhật cả hai (approve → ghi cells.json entry).
- [ ] Không Playwright trong IMPLEMENT; UI test bunit/xunit + RV sau deploy.

## 4. Slices

| ID | Slice | Done-when (assert) |
|---|---|---|
| PA-1 | **`cell-agent` first-boot service** (shell+systemd, trong repo `deploy/cell/`): detect no-identity → gen WG keypair + đọc machine-id → POST `/cells/announce` → poll `GET .../status` 30s → apply bundle (wg0.conf/env.cell/secrets) → `wg-quick up` → `compose up` → heartbeat loop | Script chạy trên lab VM fresh-clone: từ zero → stack `/health` 200, log stages rõ; idempotent khi re-run (đã enroll → skip) |
| PA-2 | **Announce API** (CellsController + CellFleetService): `POST /api/v1/cells/announce` (fingerprint+pubkey+imageVersion → tạo pending), `GET /api/v1/cells/announce/{fp}/status` (pending→approved trả bundle, pending trả 202); `Cell.DeviceFingerprint`+`ProvisionState`+`Generation` migration additive | xunit: announce→pending; approve→bundle đủ fields; unauth announce không leak gì; rate-limit test |
| PA-3 | **Bundle render server-side** (approve action): gen WG IP kế tiếp (cells.json subnet map), `wg0.conf`, `env.cell` render (pattern `deploy-cell-stack.sh`), `RESTIC_PASSWORD` + SA json per-cell; `hub-add-peer.sh` equivalent chạy server-side (hub API hoặc hub agent — KHÔNG SSH tay) | Approve 1 pending → peer xuất hiện trên hub `wg show`; bundle decrypt/apply được bởi PA-1 |
| PA-4 | **Admin UI pending devices** (`Cells.razor`): section "Pending devices" (fingerprint/imageVersion/announced-at), nút Approve (chọn Cell target hoặc tạo mới) + Reject; nút **Revoke** trên enrolled cell | bunit: list render, approve gọi service, revoke set status; RV trên prod sau deploy |
| PA-5 | **Golden image build script** (`scripts/edge-lab/golden-image/`): Ubuntu autoinstall ISO build HOẶC dd-clone recipe — pre-pull 6 images, install cell-agent+avahi+unattended-upgrades, compose files, BIOS checklist output | Script build được image; VM mới boot từ image → announce tới hub (e2e với PA-1/PA-2 trên lab fleet) |
| PA-6 | **mDNS LAN access**: avahi advertise `cell-<code>.local` trong image + compose port 5000 bind LAN | Từ máy cùng LAN (lab internal subnet): `curl http://cell-labcell.local:5000/health` = 200 không cần IP |
| PA-7 | **Cell write-path F2 e2e**: business tx + outbox atomic (cell PG) → publisher (reuse `SimpleOutboxProcessor`/`NatsSyncWorker` pattern) → subject `vanan.cell.{code}.events` → hub → central ingest → ACK xuống cell → mark synced | Integration test: tạo order trên cell → event tới hub → ACK → outbox marked; duplicate delivery không dup (idempotent eventId) |
| PA-8 | **T1–T6 matrix trên cell stack** (`VanAn.Integration.Tests/EdgeCell/`): pending/posted/status/reconcile paths chạy trên compose cell | T1–T6 green trên cell stack (không chỉ unit-level) |
| ~~PA-9~~ ✅ | **Offline staff auth + change-password** (FR-8): session hiện hữu sống tiếp khi WAN down; login fallback bằng cached credential trong cell DB; self-service đổi mật khẩu + propagate central↔cell | Test: WAN down → existing session thao tác POS được; staff login bằng credential đã sync |
| ~~PA-10~~ ✅ | **Local receipt numbering** (FR-9): sequence `RC-<cellcode>-<seq>` trong cell PG, tách khỏi voucher sequence; reconcile map receipt↔voucher sau heal | Receipts offline có số local unique, không gap; sau heal voucher cấp đúng (AC-2) |
| ~~PA-11~~ ✅ DEPLOYED `3cabe9b4` + RV LIVE VERIFIED 2026-12-07 | **Accounting posting toggle** — **DESIGN PIVOT vs spec gốc:** reuse flag canonical `ShopFeatureSettings.Accounting_Sync_Enabled` (đã là per-tenant toggle + sync channel sẵn có) THAY `Tenant.AccountingPostingEnabled` mới. OFF → order/completion/loyalty events **vẫn ghi nhận + sync** nhưng posting skip → **0 `AccountingEntry` mới**; ON → hiện trạng; **không retro-post** backlog. Gate đặt TRONG `GenerateForPaymentAsync`+`GenerateAccountingEntriesAsync` (choke point — cover cả `AccountingPostingIntentWorker` replay). Toggle: SystemAdmin `GET/PUT /api/v1/tenants/{id}/accounting-posting` + checkbox `TenantManagement`; shop owner checkbox `ShopFeatures` hiện hữu. **Down-sync mới:** `TenantSyncSubscriber` subscribe `vanan.cloud.shop.feature.settings.changed` → `UpsertSyncedSettingsAsync` cell SQLite | xunit/integration: flag OFF → order hoàn tất + loyalty issued + 0 entry; flag ON → entry như cũ; off→on **không retro-post** backlog (documented policy); unauthorized role không toggle được |

## 5. TDD adaptation

- PA-2/PA-4: xunit/bunit red trước (pattern S1/S2-9).
- PA-1/PA-5/PA-6: verify script red trước (`scripts/edge-lab/verify/pa-N-*.sh`) — chạy trên lab fleet (clone `vanan-cell-lab` thành VM fresh để test first-boot).
- PA-7/PA-8: integration test red trước trên cell stack.
- **E2E PnP drill** (gate): `drill-pnp.sh` — reset lab clone về fresh → agent chạy → announce → approve (API call) → assert stack green ≤10 phút → assert không SSH nào được dùng trong flow (log audit).

## 6. Gate Phase A (done-when)

1. `drill-pnp` PASS ×3 trên lab clone: fresh → green ≤10 phút, zero SSH.
2. WAN-loss drill **transaction level**: order tạo lúc offline → sync sau heal → entries posted, sequence gap-free.
3. Duplicate delivery + ACK-loss idempotent (PA-7 test).
4. `cells.json` + `Cell` DB consistent sau mọi approve/revoke.
5. Build + full test suite green; `/admin/cells` RV pass với pending-device flow.
6. Inventory §7 cập nhật; mọi script/flow trong repo.

## 7. Inventory (cập nhật khi chạy)

- Lab clone `vanan-cell-lab` → `vanan-cell-pnp-test` (same e2-small ~$14/tháng, chụp snapshot trước khi test fresh-boot).
- Golden image artifacts lưu đâu: GCS bucket riêng `gs://vanan-cell-images` (quyết khi build PA-5 — estimate <$1/tháng).
- Không resource prod mới ngoài: Cell fields migration + API endpoints.

## 8. Notes / learnings log

- **PA-11 design LOCKED (PO approve 2026-12-07):** (a) scope = **per-tenant flag** `Tenant.AccountingPostingEnabled` (default true, additive); (b) **KHÔNG retro-post** backlog khi bật lại (documented policy); (c) flag propagate xuống cell qua **tenant-settings sync hiện có**. Enforcement = gate tại điểm gọi posting strategy — events (order/completion/loyalty) vẫn persist + sync, chỉ `AccountingEntry` không sinh.

- **Tenancy visibility DONE 2026-12-07 (commit f31acad4):** `GetBoundTenantsAsync` + `CellDto.BoundTenants` + Tenants column `/admin/cells` — admin thấy tenant→cell→instance.
- **Tenant migration analysis (2026-12-07):** placement = `Tenant.CellId`+`ShopInstanceId` trên gateway PG; cell data = TenantId-scoped rows trong PG chung `VanAnCell`. **Case A (chưa kế toán): dễ** — `AssignCell`+`AssignToShopInstance`, chỉ thiếu endpoint `POST /tenants/{id}/move-cell` (~nửa session, backlog). **Case B (đã kế toán): khó** — outbox drain theo ShopInstanceId routing, tenant-scoped export (chung DB), RC sequence collision, freeze window; tooling ~1–2 session, Phase B/C. **Khuyến nghị:** Case B dùng SUCCESSOR pattern (`Tenant.CreateFromConversion` + `Predecessor/SuccessorTenantId` đã có sẵn) — đóng tenant cũ read-only, mở tenant mới trên cell mới theo period-close boundary; rẻ + đúng nghiệp vụ hơn in-place move.

- **PA-7 learnings (2026-12-07):** (a) `Sync__AwaitAck` env→config: env provider maps `__`→`:` nhưng `GetValue<bool>("Sync__AwaitAck")` lookup literal — phải đọc `Sync:AwaitAck` (hoặc dual-read). (b) SQLite EF serializes Guid → **UPPERCASE TEXT** — raw SQL probe phải insert uppercase. (c) Central NATS leaf listener: `deploy/gateway/nats-central.conf` (leafnode 0.0.0.0:7422) + hub `nats-hub-leaf.conf` remote `nats://10.99.0.2:7422` — `reconnect_time_wait` KHÔNG phải field hợp lệ (crash hub). (d) `GW_ZONE` default sai trong verify script = "SSH flap" giả — stderr bị nuốt nên không phân biệt được; luôn capture stderr cho diagnostic. Gateway SSH flap thật (wave-pattern) là local-network→GCP issue: serial log gateway ZERO sshd errors trong failure windows → connection không tới được sshd; deploys từ GH runner ổn định. (e) Header `X-Routing-Key`: cell events không có RoutingKey → worker fallback stamp từ `ShopInstance:Id` config; `DataSyncSubscriber` strip trailing-guid segment khi extract eventType.
- **PA-1 bug thật vá được:** `pub="$(ensure_keypair)"` bắt cả log line (log → stdout) → JSON body chứa control char → announce fail. Fix: `log()` → stderr (stdout chỉ cho return values). Classic bash pitfall — agent giờ mọi log đi stderr.
- **Fingerprint = machine-id + MAC NIC** — composite vì golden image clone sẽ trùng machine-id; **lưu ý PA-5:** phải reset `/etc/machine-id` khi build image (defense in depth vẫn có MAC). Caveat: `sort` picks docker bridge trước ens4 trên lab — trên bare-metal không có docker bridge lúc first-boot (docker cài trước, bridge tạo sau) — MAC bridge đổi mỗi boot → fingerprint drift! **Cần chọn NIC vật lý cụ thể hơn** — TODO PA-1 hardening: prefer `en*`/`eth*` interfaces, exclude `br-*`/`docker*`/`veth*`/`wg*`.
- Bundle mở rộng: `jwtSecretKey` (config `EdgeCell:JwtSecretKey` hoặc env `JWT_SECRET_KEY`), `saJson` (config `EdgeCell:BackupSaJson` — fleet-shared v1, retention lock bảo vệ; per-cell SA = Phase B), `resticRepository` (auto từ cellCode).
- Heartbeat = re-announce (server update AnnouncedAt = last-seen) — không cần endpoint riêng.
- `cell-agent` nên là shell script + systemd (không Go binary) — giữ stack 100% script như hiện trạng, dễ audit.
- mDNS cần reflector nếu shop dùng nhiều VLAN — pilot scope giả định flat LAN; ghi vào runbook limitation.
- Hub peer-add khi approve: hub chạy agent nhỏ (`hub-agent`) hoặc approve job SSH từ gateway — quyết ở PA-3 (lean: hub-agent systemd timer poll announce DB? — KHÔNG, hub không có DB access; chọn approve-triggered signed request tới hub endpoint nhỏ).
- S2 learnings kế thừa: `-i`+`-J` quirk (dùng SSH config file), `--no-lock` restic, wal-archive-init, deploy user `*`.
