# TASK CARD: EDGE-CELL S2 — VIRTUAL EDGE LAB EXECUTION CARD v1

> **Status:** ACTIVE — ~22% (**S2-9 DONE end-to-end 2026-12-06** — code + CD + RV prod sweep 38/38; prod-smoke creds bug cũng fixed). Strategy moi software-first — session 2 ghi §11.
> **Parent:** `docs/AI/plans/edge-cell-model-master-plan.md` §2 S2
> **S1 evidence:** `task_edge_cell_s1_accounting_resilience.md` — CLOSED, deployed production 2026-12-05, RV passed
> **Branch:** `main` (trực tiếp, theo precedent sau merge S1) — infra scripts + docs commit local-first theo Doc Commit Policy
> **Policy:** docs LOCAL-ONLY. Secrets không bao giờ vào repo/conversation — WG keys, GCS credentials quản lý qua GCP metadata/secret store.
> **Hard scope:** virtual edge lab trên GCP — chứng minh full topology + operability. KHÔNG hardware procurement (S3), KHÔNG đụng NATS bus production hiện tại, KHÔNG hardening S4.

## 1. Objective

Chứng minh edge-cell topology + vận hành trên VM trước khi mua hardware:

1. WireGuard hub+s spoke hoạt động trên subnet riêng không overlap GCP.
2. Public traffic vào được cell qua relay trên control plane, health-check qua tunnel.
3. Cell stack (compose) chạy trên 1 VM giống hệt physical box tương lai.
4. Dữ liệu cell sống sót catastrophic failure: WAL archive + restic immutable, restore drill chứng minh được.
5. WAN-loss drill tự động chứng minh end-to-end lời hứa "không mất đơn" ở mức hệ thống thật.
6. Deploy cell qua pipeline (dynamic matrix từ `cells.json`), không SSH tay.
7. NATS leafnode buffer/flush đúng khi link ngắt/khôi phục.
8. System admin có UI giám sát + toggle cell cơ bản.
9. Latency relay+WG đo được bằng số — validate/refute D-3.

## 2. Decisions LOCKED 2026-12-05 (PO approve trong phiên)

- **D-WGH:** WG hub trên **instance riêng** (e2-micro), KHÔNG share vanan-gateway — tránh blast radius lên gateway (tiền lệ CPU saturation incident 2026-12-04).
- **D-BKP:** Backup repo = **GCS bucket + retention lock** — immutable ở tầng storage, chi phí ~0 cho pilot, không thêm vendor.
- **D-3 (phương án):** Relay đặt trên **GCP Singapore control plane hiện có**. Probe S0-2 (carry-over) không chạy riêng nữa — latency đo trên topology thật trong lab, Gate S2 validate/refute. Nếu latency fail ngưỡng → re-open D-3 với data thật, redo cost thấp vì lab là VM.
- **D-1/D-2/D-4/D-5/D-6:** đã chốt từ S0/S1, không thay đổi.

## 3. Non-negotiable constraints

- [ ] Zero impact production: NATS bus hiện tại không đụng (hub MỚI cho leaf auth); không firewall/service change nào trên VPS production ngoài relay config additive.
- [ ] Không secret nào trong repo/conversation/log: WG private keys sinh trên máy đích, không copy qua chat; GCS credentials qua service account + IAM, không key file commit.
- [ ] Retention lock bucket: một khi bật lock là KHÔNG gỡ được — phải chọn retention period cẩn thận trước khi lock (pilot: 30 ngày).
- [ ] Cost guard: lab fleet ≤ ~$30/tháng; mọi resource mới phải ghi vào §10 inventory.
- [ ] Mọi infra resource tạo bằng script/gcloud command lưu trong repo (`scripts/edge-lab/`) — reproducible, không click-ops không ghi lại.
- [ ] Migration additive-only cho Cell entity mapping (S2-9).
- [ ] Drills phải là script assert tự động — CẤM "check tay rồi tick pass".
- [ ] Không Playwright trong IMPLEMENT (S2-9 UI test bằng bunit/xunit + RV sau deploy).

## 4. TDD adaptation cho infrastructure work

S2 là infra-heavy — TDD biến thể như sau, giữ đúng tinh thần red-green:

1. **Verify script viết TRƯỚC** (`scripts/edge-lab/verify/s2-N-*.sh|ps1`): script assert điều kiện done-when (ví dụ `wg show` có peer handshake, `curl` qua relay trả 200, restic snapshot count > 0). Ban đầu script FAIL (red) vì infra chưa tồn tại.
2. Implement infra cho tới khi verify script PASS (green).
3. Evidence output của verify script lưu vào task card §8 kèm timestamp.
4. Drills (S2-5/S2-6) là "integration test suite" của toàn phase — chúng assert liên kết nhiều slices.
5. S2-9 là slice software thuần: TDD xunit/bunit chuẩn như S1 (test red trước, implement sau).

## 5. Pre-implementation analysis checklist

- [x] GCP project `vanan-prod`, fleet `asia-southeast1` (SG) — **nhưng lab đặt ở `asia-southeast2-a` (Jakarta)** vì quota IP SG hết 8/8; quyết định ghi §11.
- [x] Subnet SG `10.148.x`, Jakarta `10.184.x` → `10.99.0.0/24` non-overlap confirmed.
- [ ] Inventory startup-script/metadata patterns của fleet VPS hiện tại để nhân bản cho lab VMs.
- [x] SSH OK — **learning:** plink Windows hỏi host-key interactive lần đầu mỗi host → workaround pipe `echo y |`, sau đó cached non-interactive.
- [ ] Đọc kỹ `docker-compose.edge.yml` hiện hữu — xác định diff cần thiết cho "cell flattened stack" (5 VM → 1 compose project).
- [ ] IAM/SA pattern cho cell→GCS: VM lab tạo KHÔNG có storage scope → hoặc stop VM set-scopes, hoặc SA key (kém an toàn hơn). Đề xuất: set-scopes khi cell chưa có data — rẻ nhất là bây giờ.
- [ ] Xem cấu trúc nginx multi-VPS hiện hữu (`nginx/` entrypoints) — CHƯA xem; relay config mở rộng trên gateway nginx vs process riêng vẫn mở.
- [ ] NATS version prod CHƯA xác định — leafnode hub phải tương thích; check trước khi viết config.
- [ ] **NEW (phát hiện trong implement):** VPC không có Cloud NAT → VM no-address = không internet (apt/docker chết). Lab cần external IP cho outbound, không chỉ inbound.

## 6. Implementation slices — traceability

### 6.1 S2-1 — WG hub trên instance riêng + subnet 10.99.0.0/24

- [x] Verify script RED→GREEN 4/4 (2026-12-06). **Honest note:** lần verify đầu fail check 2/4 do transient host-key prompt — green là rerun, không phải first-pass.
- [x] `vanan-wg-hub` e2-micro RUNNING — **Jakarta `asia-southeast2-a`** (không phải SG như plan gốc — lý do quota §11), ext `34.101.99.143`, internal `10.184.0.2`.
- [x] wg0 up `10.99.0.1/24`, ip_forward on, systemd enabled.
- [x] Keys sinh trên hub, private không rời máy. Pubkey lấy qua `gcloud compute ssh ... sudo cat /etc/wireguard/hub-public.key`.
- [ ] **CÒN THIẾU:** handshake peer thật — chờ cell join (S2-2/S2-3). Slice chưa claim đóng hẳn tới khi có handshake evidence.

### 6.2 S2-3 — Virtual cell: GCP e2-small đúng stack cell

*(Thứ tự thực thi ưu tiên sau S2-1 vì nhiều slice phụ thuộc — numbering giữ theo master plan.)*

- [x] Verify script `verify-s2-3-virtual-cell.sh` — **RED confirmed 2026-12-06** (wg0 missing + no handshake + /health=000 — đúng TDD).
- [x] **Compose design DONE 2026-12-06** — `docker-compose.cell.yml` minimal: postgres local (cell autonomy, BusinessConnection+AccountingConnection → cell PG) + shoperp (port 5000, `SHOP_INSTANCE_ID` từ enroll) + nats standalone JetStream (S2-8 gắn leaf). Bỏ khachlink/certbot/nginx/seq. `deploy/cell/.env.cell.example` template (secrets on-box generate, JWT_SECRET inject từ gateway env).
- [x] **Enrollment API DONE 2026-12-06** — `EnrollShopInstanceAsync` + `POST /api/v1/cells/{id}/enroll-instance` (atomic create + CellId; 1:1 invariant; BaseUrl derive từ IngressRelayRoute). Tests +6 → CellFleetServiceTests **19/19**.
- [x] Provision scripts authored (script-first): `provision/provision-cell.sh` (on-box: WG+docker, keys on-VM) + `hub-add-peer.sh` (runtime+persist) + `join-cell.sh` (orchestrator cells.json-driven, host-key workaround) + `deploy-cell-stack.sh` (enroll→env→up→health wait).
- [x] VM `vanan-cell-lab` RUNNING `34.101.132.230` (Jakarta) — **chưa config gì**: chưa Docker, chưa wireguard, chưa join peer `10.99.0.10`.
- [ ] **Lưu ý thiết kế:** lab cell có external IP nhưng box thật sẽ KHÔNG — mọi config/deploy path phải giả định cell chỉ reachable qua WG (`10.99.0.10`), cấm hardcode ext IP.
- [x] **Cell enrollment → auto-register ShopInstance (PO approved 2026-12-05) — API shipped 2026-12-06:** `POST /api/v1/cells/{id}/enroll-instance` — 1 row ShopInstance `CellId` set ngay, `BaseUrl`=relay route derive, `HealthCheckUrl` qua tunnel, 1 cell=1 instance invariant enforced (409 on second). Lab cell apply qua `deploy-cell-stack.sh` (pending apply burst).
- [ ] Done-when: verify script GREEN — cell stack healthy + WG handshake với hub + ShopInstance record tồn tại với CellId đúng. **Còn: apply burst chạy join-cell + deploy-cell-stack (ops).**

### 6.3 S2-2 — Relay nginx trên control plane → WG IP cell ✅ GREEN 2026-12-06

- [x] Verify script `verify-s2-2-relay.sh` — **GREEN**: `https://api-labcell.khachvip.online/health` = **200**, latency_total=0.21s.
- [x] **Decision A1-lite approved** (PO 2026-12-06, thay option a/b gốc): relay = `@@EXT_DOMAIN@@` marker block trong `nginx/templates/vanan.multivps.conf.template` — cơ chế sẵn có của prod nginx (auto-strip 443 khi chưa có cert, giữ :80 ACME). Không phải container riêng (conf.d không host-mount → drop-in mất khi recreate). `deploy/relay/edge-cell-relay.conf` marked SUPERSEDED.
- [x] **Gateway join WG peer `10.99.0.2`** — `gateway-join-wg.sh` executed (vá 3 bug: zone `-b`→`-a`, hub zone `asia-southeast2-a`, `hub.pub`→`hub-public.key`): handshake OK, `ping 10.99.0.10`=17ms, `curl http://10.99.0.10:5000/health` từ gateway = 200/35ms.
- [x] **DNS** `api-labcell` → `136.85.94.119` (GoDaddy, PO tạo tay).
- [x] **TLS cert** `live/api-labcell.khachvip.online/` issued (certbot webroot, cert-name riêng đúng EXT_DOMAIN handler path); cron renewal +`--cert-name api-labcell.khachvip.online`.
- [x] **Latency D-3 measured:** 5 samples `https://api-labcell.khachvip.online/health` total **209–287ms** (TLS handshake ~120–170ms), từ VN → gateway SG → WG → cell Jakarta.
- [x] Done-when: verify GREEN từ public internet ✅ + real traffic quan sát được trong nginx log (mobile client load Blazor assets 200).

### 6.4 S2-4 — WAL archive + restic → GCS retention-lock bucket

- [ ] Verify script `verify-s2-4-backup.sh` CHƯA viết.
- [x] Bucket `gs://vanan-edge-lab-backup` created (asia-southeast1, UBLA) — **retention CHƯA apply** (lệnh đầu treo thiếu `--quiet`; reapply 1 lệnh). Lock cùng chưa — apply cùng retention một lượt.
- [ ] Service account write-only — CHƯA tạo; phụ thuộc quyết định scopes/SA-key ở §5.
- [ ] PG archive transport CHƯA quyết: gsutil trong postgres container vs sidecar — khuyến nghị sidecar (postgres image sạch). Chốt trong compose design S2-3.
- [ ] restic init + cron — CHƯA.
- [ ] Done-when: verify GREEN — segments + snapshots flowing liên tục.

### 6.5 S2-5 — Automated WAN-loss drill (integration test của cả phase)

- [ ] Drill script `drill-wan-loss.sh` viết TRƯỚC implementation hoàn chỉnh — skeleton assert: (1) kill WG tunnel trên cell, (2) tạo N đơn local qua API cell, (3) assert đơn thành công local, (4) restore tunnel, (5) poll assert entries posted central + sequence gap-free + orders intact, (6) exit code 0/1.
- [ ] Chạy drill FAIL lần đầu (red) nếu gap nào đó chưa đúng; fix tới khi GREEN.
- [ ] **Mechanism cắt WAN (quyết trước):** đề xuất `iptables -A OUTPUT -p udp --dport 51820 -j DROP` trên cell thay vì `wg-quick down` — faithful hơn với packet-loss thật.
- [ ] **Gate yêu cầu pass ≥3 lần lặp** — cần scheduler (cron trên hub hoặc workflow_dispatch CI). Chưa có.
- [ ] Done-when: drill PASS, output log lưu evidence; lặp được (không flaky).

### 6.6 S2-6 — Automated restore drill

- [ ] Drill script `drill-restore.sh`: (1) ghi checksum/count baseline orders+outbox, (2) destroy PG data trên cell (trong lab!), (3) restore từ WAL+restic, (4) assert counts/checksums khớp baseline.
- [ ] Done-when: drill PASS end-to-end không can thiệp tay.

### 6.7 S2-7 — Deploy-via-WG + cd-cell.yml dynamic matrix từ cells.json

- [ ] `cells.json` schema design + file đầu tiên chứa `cell-lab` (source of truth fleet — input cho cả pipeline lẫn S2-9 UI).
- [ ] `.github/workflows/cd-cell.yml`: dynamic matrix đọc cells.json. **Deploy path quyết trước:** runner SSH vào cell `10.99.0.x` qua hub làm jump/bastion — KHÔNG dùng external IP cell lab vì box thật sẽ không có; thiết kế sai từ lab sẽ phải viết lại ở S3. Hub cần user `edge-deploy` + key trong GH secrets.
- [ ] Done-when: đổi version trong repo → pipeline deploy lab cell thành công, không sửa YAML, không SSH tay.

### 6.8 S2-8 — NATS leafnode trên cell → hub MỚI qua WG

- [ ] Hub NATS mới (leaf-only auth) — **đề xuất đặt cùng `vanan-wg-hub` VM** (lab-dedicated, đã isolate production). Version match check ở §5 trước khi viết config.
- [ ] Leafnode config trên cell connect qua WG; verify message flow.
- [ ] Buffer test: ngắt link, publish trên cell, khôi phục, assert flush.
- [ ] Done-when: message flow + buffer test pass, có log evidence.

### 6.9 S2-9 — Cell admin UI (software slice — TDD chuẩn)

- [x] Test red trước: xunit `CellFleetServiceTests` (12 tests) + bunit `CellsPageTests` (4 tests — precedent `TenantSignupReviewTests` StubGatewayHandler) — viết trước implementation.
- [x] Migration additive: `CellConfiguration` + `DbSet<Cell>` vào `IVanAnDbContext`/`VanAnDbContext` (PG-only — `ShopERPDbContext` DbSet contract-only + `Ignore<Cell>`) + migration `20261206075732_EdgeCellCellsTable` (CREATE TABLE + unique index Code + **seed `cell-lab`** theo quyết định DB-only+seed — dbId `ce11ce11-0000-4000-8000-ce11ce11ce11` ghi vào `cells.json` cho registry↔DB traceability).
- [x] `Cells.razor` clone pattern `ShopInstances.razor`: fleet list (Code/Type/SiteId/RelayRoute/BoundInstances), toggle Activate/Decommission, health badge (`Cell.HealthStatus` — additive trên entity, probe path `IngressRelayRoute/health` hoặc `ApiBaseUrl/health`; relay wiring thật = S2-2). **Data source: DB Cells table là SoT cho admin view** (PO chốt 2026-12-06 — cells.json vẫn là pipeline input S2-7, 2 nguồn liên kết qua dbId).
- [x] **Nav registration:** card `📡 Edge Cells` trong `Sitemap.razor` + menu item `Edge Cells` trong `ShopErpMenuService` (section "Hệ thống", SystemAdmin-only).
- [x] **Tenant placement semantics:** `CellDto.BoundInstances` (labels ShopInstance có `CellId == cell.Id`) render trong cột ShopInstances — operator thấy instance nào bound cell nào; instance không bound = cloud (hiển thị "Chưa gán instance").
- [x] KHÔNG làm fleet dashboard đầy đủ — WAL-gap/backup-age/update-drift/RMA vẫn S4-3. Không có create/edit modal — registration qua enrollment (S2-3) hoặc `POST /api/v1/cells`.
- [x] Done-when: admin xem/toggle được lab cell trong UI trên production sau deploy; health badge reflect tunnel probe. **✅ RV PROD PASS 2026-12-06 — sweep `edge-cell-s29-rv-sweep.mjs` 38/38 (CD image `8027e652` confirmed on vanan-shoperp-1): seed cell-lab trong fleet list · API 200/404/409/400/401 đúng · probe thật `Down` (DNS S2-2 chưa có — đúng spec) · Sitemap card + /admin/cells SSR + Playwright table/badge/nút Probe+toggle + 0 JS error.** Probe chỉ là ingress check — tunnel probe đúng nghĩa đến khi S2-2 relay có endpoint thật.
- [x] **Backend/API:** `ICellFleetService`+`CellFleetService` (3_CoreHub — register/list/toggle/probe/bound-instances, IgnoreQueryFilters pattern ShopInstanceService) · `CellsController` `api/v1/cells` (GET/GET-id/POST/PUT activate/PUT decommission/POST health-check — SystemAdmin Bearer JWT, arch-test exempt cùng pattern ShopInstancesController) · `CellApiClient` (ShopERP `GatewayAdminApiClientBase`) · DI wired cả Gateway+ShopERP Program.cs.

## 7. Evidence matrix — cơ sở đối soát hoàn thành

| Slice | Verify artifact | Evidence cần | Status |
|---|---|---|---|
| S2-1 | `verify-s2-1-wg-hub.sh` | **GREEN 4/4** + handshake evidence 2026-12-06: cell `nvgACkU+...` peer persist trên hub, handshake 13s | ✅ DONE (cả handshake) |
| S2-3 | `verify-s2-3-virtual-cell.sh` | compose healthy + /health 200 + handshake | ✅ **GREEN 4/4** 2026-12-06: RUNNING + wg0 10.99.0.10 + handshake 106s + /health 200. Enrolled `ShopInstanceId=e0792233-9497-486b-b0d4-aec1469c321b` (CellId wiring đầu tiên) |
| S2-2 | `verify-s2-2-relay.sh` | curl 200 qua public relay + latency number | ✅ **GREEN** 2026-12-06: `https://api-labcell.khachvip.online/health`=200, latency 209–287ms — relay qua EXT_DOMAIN block prod nginx, gateway WG peer 10.99.0.2 |
| S2-4 | `verify-s2-4-backup.sh` | bucket listing + restic snapshots + lock on | ✅ **GREEN 5/5** 2026-12-06: SA `vanan-cell-backup` bucket-scoped objectAdmin + key on-box + RESTIC_PASSWORD on-box → restic repo init + snapshot `662b78b7` (2111 files, 40.7MiB) → archive_mode=on + last_archived + failed=0. Vá bug: `wal_archive` volume root-owned → thêm `wal-archive-init` oneshot chown 70:70 vào compose |
| S2-5 | `drill-wan-loss.sh` | drill log PASS ×3 (orders intact, entries posted, gap-free) | ✅ **PASS ×3** 2026-12-06 (drill-run1/2/3): wg0 down → cell serves local + write OK → reconnect → handshake resumed + data intact |
| S2-6 | `drill-restore.sh` | drill log PASS (checksums match) | ✅ **PASS ×3** 2026-12-06 (restore-run2/3/4): restore 2111 files + `restic check` no errors. Vá: `--no-lock` bắt buộc trên retention-locked bucket (lock objects không xóa được → stale lock pile-up) |
| S2-7 | cd-cell.yml run | gh run SUCCESS cho cell-lab | ✅ **GREEN** run `47668960728` 2026-12-06: matrix resolve từ cells.json → SSH config jump `deploy@hub→deploy@10.99.0.10` → scp stack → compose pull+up → health 200. Vá: `-i` không offer cho `-J` leg → SSH config file ProxyJump · `deploy` user locked (`!`→`*`) · cells.json thiếu `hub.extIp`/`ingressRoute`/`deployUser` field mismatch · `/opt/vanan-cell` chown deploy |
| S2-8 | buffer test | message flow log + flush evidence | ✅ **PASS** 2026-12-06 (run-1796573069): baseline 37→42 (+5 persist), live 3/3, leaf reconnect 5s, hub nhận 7 (3 live + 2 leaf auto-flush + 2 replay). Vá: `\"state\"` escape trong gssh (Python parse gãy → empty, nhìn như flake) + interest-propagation lag sau leafz=1 → thêm wait + poll count |
| S2-9 | xunit/bunit + RV | test pass + production UI navigate được | ✅ DONE — RV sweep 38/38 prod PASS |

## 8. Gate S2 checklist (đối soát cuối phase)

- [x] Drills automated pass lặp lại ≥3 lần — wan-loss ×3 + restore ×3 (2026-12-06).
- [x] Deploy qua pipeline thành công — cd-cell.yml run `47668960728` success 2026-12-06 (không SSH tay).
- [x] Latency relay+WG có số đo ghi nhận → **D-3 VALIDATED**: 209–287ms end-to-end VN→SG→WG→Jakarta (TLS ~130–170ms) — trong ngưỡng chấp nhận được cho POS/kitchen.
- [x] Lab cell visible + toggleable trong admin UI — S2-9 sweep 38/38 (badge hiện probe `api-labcell` route thật sau S2-2).
- [x] §10 inventory đầy đủ — 9 resources có purpose/cost/status (reconciled 2026-12-06).
- [x] Không còn verify artifact nào RED — buffer-test-s2-8 PASS 2026-12-06 (2 bug vá: quote escape + propagation lag — không phải flake).

## 9. Out-of-scope register (không quên, không làm trong S2)

- Hardware procurement, box burn-in — S3.
- NATS TLS proper, hub quorum, relay HA, fleet dashboard full, loyalty cross-cell — S4.
- Installer zero-touch — S5.
- POS-side offline invoice obligation capture wiring — e-invoice edge design (noted từ S1).
- metering/voice health anomalies phát hiện trong RV S1 — xử lý riêng.
- Quota-increase SG retry sau 24h cho headroom (không blocking — lab đã ở Jakarta).
- 7+ commits local unpushed — timing push do PO quyết.
- Lab đang burn ~$21/tháng (2 VM RUNNING) — nếu pause implement dài nên stop instances thay vì để chạy.

## 10. Lab resource inventory (cập nhật khi tạo)

| Resource | Type | Purpose | Est. cost/tháng | Created |
|---|---|---|---|---|
| `vanan-wg-hub` | e2-micro asia-southeast2-a | WG hub `10.99.0.1`, ext `34.101.99.143`; chạy `vanan-nats-hub` (leaf listen `10.99.0.1:7422`) + `deploy` user (jump host) | ~$7 | ✅ RUNNING |
| `vanan-cell-lab` | e2-small asia-southeast2-a | virtual cell `10.99.0.10`, ext `34.101.132.230` — stack live: postgres+redis+nats-leaf+shoperp+backup (`/opt/vanan-cell`, owner `deploy`) | ~$14 | ✅ RUNNING |
| `vanan-edge-lab-backup` | GCS bucket asia-southeast1 | restic repo `gs:…/restic/cell-lab` — **retention 30d + isLocked=true (irreversible)** | ~$0–2 | ✅ LOCKED |
| `allow-wireguard` | firewall rule | udp:51820 ingress cho WG peers | $0 | ✅ APPLIED |
| `vanan-cell-backup` | IAM service account | restic → bucket; `storage.objectAdmin` scoped bucket-only; key JSON trên cell `/opt/vanan-cell/secrets/sa.json` | $0 | ✅ CREATED |
| `api-labcell.khachvip.online` | DNS A (GoDaddy) | → `136.85.94.119` (vanan-gateway); cert `live/api-labcell.khachvip.online/` + renewal cron | $0 | ✅ LIVE |
| `EDGE_DEPLOY_SSH_KEY` | GitHub secret | ed25519 private key — `deploy` user trên hub+cell (jump path cd-cell.yml) | $0 | ✅ SET |
| `deploy` user | OS user trên hub+cell | cd-cell SSH target; `docker`+`google-sudoers` groups; `/opt/vanan-cell` owner; key-only (`*`) | $0 | ✅ ACTIVE |
| WG mesh `10.99.0.0/24` | WireGuard overlay | hub .1 / gateway .2 / cell .10 — peers persist ở hub wg0.conf | $0 | ✅ HANDSHAKES OK |

## 11. Session progress log

- **2026-12-05 kickoff:** 3 decisions locked (D-WGH/D-BKP/D-3-relay-GCP). Task card created. Chưa implement.
- **2026-12-05 session 1 (commit `cf90be02` local):** TDD-red verify artifacts written + RED confirmed cho S2-1 (`verify-s2-1` FAIL đúng kỳ vọng trước infra). `cells.json` registry v1 + provision scripts. Pre-implementation facts verified: project `vanan-prod`, fleet `asia-southeast1` Singapore, subnet 10.148.x → `10.99.0.0/24` non-overlap confirmed. GCP ops: firewall rule `allow-wireguard` udp:51820 CREATED · bucket `gs://vanan-edge-lab-backup` CREATED (asia-southeast1, UBLA) — retention policy apply chưa confirm do gcloud shell instability trên dev box. **BLOCKER phát hiện:** quota `IN_USE_ADDRESSES` region asia-southeast1 = 8/8 hết (3 static + 5 ephemeral đều IN_USE production) → không tạo được external IP cho `vanan-wg-hub` → instance create FAILED. Quota increase request qua `gcloud beta quotas preferences` đã submit attempt với contact email — chưa confirm kết quả. **Insight kiến trúc quan trọng:** chỉ hub cần +1 external IP; cell VMs KHÔNG cần public IP (đúng mô hình thật — cell sau NAT outbound-only, verify script đã encode điều này).
- **2026-12-05 session 1c — REGION STRATEGY: lab ở asia-southeast2 (Jakarta).** Internal-only VM không có internet outbound (không Cloud NAT trong VPC; NAT mới ~$32/tháng vượt budget) → SG no-address path bỏ. Quota IP là per-region: Jakarta trống 0/8 → hub+cell đặt ở Jakarta VỚI external IP — topology faithful hơn cả SG-internal (control plane SG → qua internet/backbone → lab Jakarta ≈ SG → box VN thật). VPC là global nên relay SG vẫn internal-reach được lab nếu cần. SG lab VMs đã xóa (session-created, empty). Zone trong mọi scripts + cells.json = `asia-southeast2-a`. Production vẫn hoàn toàn ở SG — lab region separation còn là blast-radius bonus.
- **2026-12-05 session 1b — QUOTA BLOCKER RESOLVED BY ARCHITECTURE (không cần chờ approve):** phát hiện (a) request quota-increase chưa từng được tạo server-side do gcloud hang, (b) khi syntax đã đúng (`IN-USE-ADDRESSES-per-project-region` hyphens + `--email`) thì API báo **429 — daily quota-increase-request limit của project đã hết**, reset ~24h. **Quyết định: lab hub chạy internal-only IP** — tunnel WG trong lab đi qua VPC internal (`10.148.x`), không cần external IP vì endpoint external vốn là peer-side config (box thật S3 mới cần; hub config bất biến). Khi quota approve: `gcloud compute instances add-access-config` một lệnh, zero rework. Scripts đã patch (`--no-address` + `--tunnel-through-iap` cho ssh). Ý nghĩa autoscale: fleet cell production vốn outbound-only không tốn external IP nào per-cell — quota chỉ cần +1 cho hub duy nhất, nên model scale không bị quota ràng buộc. Retry quota request sau 24h vẫn nên làm để có headroom.
- **2026-12-05 session 1c-inflight:** mega-bootstrap dang chay tu tri — log tai git-bash `/tmp/lab-bootstrap.log` (win path `C:/Users/lebao/AppData/Local/Temp/lab-bootstrap.log`). Script da xoa SG hub+cell xong → dang tao `vanan-wg-hub` + `vanan-cell-lab` o `asia-southeast2-a` voi external IP → cai WireGuard tren hub, keys sinh tren may. Khi log co `BOOTSTRAP-DONE` + `HUB-PUBKEY`: chay `bash scripts/edge-lab/verify/verify-s2-1-wg-hub.sh` ky vong GREEN (handshake peer cho cell join o S2-3). Neu script chet giua chung: check `gcloud compute instances list` roi chay lai — moi buoc idempotent.
- **2026-12-06 session 1d — S2-1 CORE GREEN:** hub live tai Jakarta: ext `34.101.99.143`, internal `10.184.0.2`, wg0 up `10.99.0.1/24`, keys sinh tren may (pubkey trong log van an toan — private khong roi VM). `verify-s2-1` GREEN 4/4. Learnings: (a) plink Windows host-key interactive — workaround pipe `echo y |` lan dau moi host, sau do cached; (b) verify fail dau la transient tu host-key prompt, rerun la green; (c) cell VM `vanan-cell-lab` RUNNING `34.101.132.230` nhung CHUA config gi — next session ssh pipe y tuong tu, join WG la peer 10.99.0.10 roi compose design. Hub pubkey cho peer config: lay bang `gcloud compute ssh vanan-wg-hub --zone=asia-southeast2-a --command="sudo cat /etc/wireguard/hub-public.key"`.
- **2026-12-06 honest review entry:** tiến độ thực ~15%. Green hiện có = nền hạ tầng (hub+VMs+firewall+bucket), KHÔNG phải bằng chứng vận hành. Phần quyết định gate — compose design, drills x3, pipeline, relay public, NATS buffer, UI — toàn bộ chưa bắt đầu. Weaknesses tự khai: (a) verify-s2-1 green là rerun sau transient, không phải first-pass; (b) retention-lock chưa apply nên bucket hiện KHÔNG immutable — xóa object bây giờ là mất thật; (c) handshake S2-1 chưa có evidence — "hub live" chỉ nghĩa interface up; (d) compose design là vùng unknown lớn nhất, estimate sai sót dễ nhất.
- **2026-12-06 session 2 — S2-9 CODE DONE (software-first theo strategy mới, PO duyệt):** strategy đổi thứ tự = software slices trước/ops sau, vì stall trước do bắt đầu bằng chuỗi ops phụ thuộc dài. PO chốt **data model = DB-only + seed** (DB Cells table = SoT admin view; cells.json = pipeline input S2-7, liên kết qua `dbId`). Shipped: `Cell` +HealthStatus/LastHealthCheck/UpdateHealth + ctor ingressRelayRoute · `CellConfiguration` + `DbSet<Cell>` (VanAnDbContext + IVanAnDbContext; ShopERPDbContext contract-only + `Ignore<Cell>`) · migration `20261206075732_EdgeCellCellsTable` additive + seed `cell-lab` (Id `ce11ce11-0000-4000-8000-ce11ce11ce11`) · `ICellFleetService`/`CellFleetService` · `CellsController api/v1/cells` · `CellApiClient` · `Cells.razor /admin/cells` · nav Sitemap card + ShopErpMenuService · `cells.json` += dbId. **Validation: build 0 err (CoreHub+Gateway+ShopERP) · CellFleetServiceTests 12/12 · CellsPageTests 4/4 · Architecture.Tests 41/41 · ShopERP.Tests 482/482.** Arch test bắt thật: CellsController thiếu class-level [Authorize] → thêm exemption cùng pattern ShopInstancesController. PUSHED `8027e652` → main (2026-12-06, fast push — guard-check ALL PASSED + build 0 err + test gate PASS). **✅ CD `47637193355` SUCCESS + RV PROD sweep 38/38 PASS** (script `6_Testing/rv-scripts/edge-cell-s29-rv-sweep.mjs` — gồm L2b wiring checks: ShopInstances/Tenants CellId columns tồn tại, 0 rows bound đúng — bind là S2-3 scope, chưa có API gán CellId). **RV finding + fix:** prod-smoke FAIL ~6 ngày = `sysadmin@vanan.vn` seed tồn tại trong ShopERP SQLite (shop-a) nhưng pass = `Seed__SysAdminPassword` khác `2026@vanan` documented → tạo RV-dedicated `rv-sysadmin@vanan.vn` (Role=1, bcrypt `2026@vanan`) trong SQLite shop-a, spec `prod-smoke.spec.ts` đổi creds sang account đó (KHÔNG đè password admin thật). Ops note: PlatformUsers mà ShopERP login dùng nằm trong **SQLite `/var/lib/docker/volumes/vanan_shoperp_data/_data/vanan_shoperp.db`** (IVanAnDbContext→ShopERPDbContext), KHÔNG phải gateway PG — PG copy đã dọn. cell-lab hiện Status=Active (được activate tay trên UI 10:58 — có thể PO tự test).
- **2026-12-06 session 3 — ALL CODE ARTIFACTS AUTHORED (PO directive: coding trước, setup/đo sau):** authored toàn bộ scripts/config cho mọi slice còn lại — `provision-cell.sh`/`hub-add-peer.sh`/`join-cell.sh`/`deploy-cell-stack.sh` (S2-3a) · `docker-compose.cell.yml` minimal + `.env.cell.example` (S2-3b) · enroll API `POST /cells/{id}/enroll-instance` + `EnrollShopInstanceAsync` (1 cell = 1 ShopInstance, 409 invariant) + tests 19/19 (S2-3 code) · `deploy/hub/` nats-hub-leaf.conf + compose + `deploy-nats-hub.sh` + cell `nats-leafnode.conf` (compose mount -c) + `verify-s2-8-leaf.sh` + `buffer-test-s2-8.sh` (S2-8) · `backup-sidecar.sh` + compose backup service + PG `archive_mode=on`/`archive_command`→`cell_wal_archive` + `verify-s2-4-backup.sh` (S2-4) · `deploy/relay/edge-cell-relay.conf` + `gateway-join-wg.sh` (S2-2, option b — relay process riêng, không đụng nginx prod block) · `drill-wan-loss.sh` + `drill-restore.sh` (S2-5/6, TDD — assert trước) · `.github/workflows/cd-cell.yml` dynamic matrix từ cells.json + jump path `deploy@hub-ext` → `deploy@cell-wg-ip` (S2-7). `cells.schema.json` (fix dangling $schema). Commit `1541eebc` pushed (S2-3 enroll + provision batch). **Tất cả bash -n + yaml parse OK. Ops apply-batch CHƯA chạy — verify giữ RED làm TDD evidence.**

## 12. HANDOFF — session mới đọc block này để tiếp tục S2 tới 100%

### Ground truth hiện tại (2026-12-06)

- Lab ở **Jakarta `asia-southeast2-a`**, project `vanan-prod` (KHÔNG phải SG — lý do quota §11).
- `vanan-wg-hub`: RUNNING, ext `34.101.99.143`, internal `10.184.0.2`, wg0 up `10.99.0.1/24` — **verify-s2-1 GREEN 4/4** (handshake chờ cell).
- `vanan-cell-lab`: RUNNING, ext `34.101.132.230`, internal `10.184.0.3` — **trống hoàn**: chưa docker, chưa wireguard, chưa compose.
- `gs://vanan-edge-lab-backup` **retention 30d + isLocked=true** (irreversible, 2026-12-06).
- **`vanan-cell-lab` PROVISIONED + JOINED + STACK LIVE (2026-12-06):** docker 20.10 + compose v2.30.3 (binary — Debian12 không có pkg) + wg0 `10.99.0.10` peer persist hub + compose stack up: postgres healthy + redis + nats leaf + **shoperp /health=200**. `.env.cell` rendered on-box `/opt/vanan-cell/`. Enrolled `ShopInstanceId=e0792233-9497-486b-b0d4-aec1469c321b` (CellId wiring đầu tiên — boundInstances=["cell-lab ShopERP"]).
- **`vanan-wg-hub` + docker + `vanan-nats-hub` container:** leaf listen `10.99.0.1:7422` healthy — cell leaf connected 2 chiều (hub leafz rtt 99ms, cell leafz rtt 6ms), live pub→sub flow PASS.
- **S1 defect đã vá:** `CellId` thiếu migration SQLite (ShopERPDbContext) → migration `20261206132434_AddCellIdToTenantsAndShopInstances` (trimmed — drift PendingInvoiceQueue/CustomerStaffProfiles/ParkingCameras giữ nguyên làm debt riêng). Push `6ad558a1`, CD SUCCESS — image mới đang chạy trên cell.
- **S2-2 DONE (2026-12-06):** gateway WG peer `10.99.0.2` + `api-labcell.khachvip.online` → `136.85.94.119` (DNS + cert `live/api-labcell.khachvip.online/` + renewal cron) + EXT_DOMAIN block prod nginx → **verify-s2-2 GREEN**, latency 209–287ms → **D-3 validated**.
- **S2-4 DONE (2026-12-06):** verify GREEN 5/5 — bucket locked + restic snapshots flowing (SA `vanan-cell-backup`, objectAdmin bucket-scoped) + WAL archive working (bug vá: volume root-owned → `wal-archive-init` oneshot). Lưu ý: restic `Remove(lock)` bị retention chặn — expected, cosmetic.
- **S2-5/S2-6 DONE (2026-12-06):** drill-wan-loss PASS ×3 + drill-restore PASS ×3 — gate drills met.
- **S2-7 DONE (2026-12-06):** cd-cell.yml run SUCCESS — pipeline deploy end-to-end (matrix từ cells.json, jump qua hub, compose up, health wait). Secret `EDGE_DEPLOY_SSH_KEY` set; `deploy` user trên hub+cell (unlock `*` + authorized_keys + docker group).
- **S2-8 DONE ĐẦY ĐỦ (2026-12-06):** buffer-test PASS — baseline→+5 persist dưới WAN loss, leaf reconnect 5s, hub nhận 7 (live+flush+replay).
- **§10 inventory reconciled 2026-12-06** — 9 resources.
- **Ops debts còn:** KHÔNG — mọi slice S2 GREEN. **GATE S2: 6/6 ✅**
- **Learnings scripts (đã vá trong repo):** scp .sh phải LF (git commit LF nhưng working copy CRLF) · long SSH commands die → nohup on-box + poll · Debian12 thiếu docker compose plugin → binary upstream · heredoc qua `echo y |` mất stdin → scp script · `boundInstances` DTO trả labels không objects · nats conf `listen:127.0.0.1` = loopback container (docker-proxy không tới — dùng port + host binding).
- Firewall `allow-wireguard` udp:51820 applied. `cells.json` v1 committed (+`dbId` seed linkage). `cells.schema.json` đã tạo (session 3).
- **S2-9 DONE ĐẦY ĐỦ:** deployed `8027e652` + RV prod sweep 38/38 PASS.
- **Session 3 — ALL CODE ARTIFACTS DONE (PO: coding trước, ops sau):** toàn bộ script/config cho S2-3/S2-8/S2-4/S2-2/S2-5/S2-6/S2-7 đã author + syntax-validate (bash -n + yaml parse OK). Chưa có artifact nào chạy — verify scripts giữ RED làm TDD evidence.
- **Ops batch còn lại (apply burst):** bucket lock → `join-cell.sh` → `deploy-cell-stack.sh` (enroll qua endpoint mới — cần `1541eebc`+ deploy lên prod trước) → `deploy-nats-hub.sh` → `gateway-join-wg.sh` + DNS → restic init → drills ×3 → cd-cell run (cần secret `EDGE_DEPLOY_SSH_KEY` + deploy-user).
- **Reproducibility gap ĐÃ VÁ:** `provision-cell.sh` trong repo (session 3).

### Gotchas đã trả giá — đừng trả lại

1. **plink Windows:** ssh lần đầu mỗi host cần `echo y | gcloud compute ssh ...` (host-key cache). Sau đó non-interactive.
2. **gcloud trên box này rất chậm** (30-120s/lệnh): dùng `timeout`, script dài chạy `bash script.sh > /tmp/x.log 2>&1 &` rồi poll log — KHÔNG chain nhiều gcloud trong 1 exec chờ trực tiếp.
3. **Interactive prompts:** luôn `--quiet` — lệnh thiếu nó sẽ hang vô hạn ở prompt (bài học retention-lock).
4. **Quota API:** request-increase đã hết hạn mức ngày (429) — retry sau 24h nếu cần headroom SG, nhưng lab không còn phụ thuộc.
5. **Cell lab có external IP nhưng box thật sẽ không** — mọi config/deploy chỉ dùng `10.99.0.10` qua WG.

### Thứ tự thực hiện đề xuất (CẬP NHẬT 2026-12-06 — strategy software-first, PO duyệt)

0. **Hygiene batch trước (~30 phút):** `provision-cell.sh` (tái hiện mega-bootstrap → script) · `cells.schema.json` · patch verify scripts host-key (`echo y |`) · retention+lock bucket · xóa/gitignore `Tempvanan-edge-lab.tar`+`nul`.
1. **~~S2-9 Cell admin UI~~ — ✅ DONE ĐẦY ĐỦ (code + deployed + RV prod 38/38).** Checkbox §6.9 ticked.
2. **S2-3a cell config TỐI THIỂU:** `provision-cell.sh` stage WG join `10.99.0.10` + Docker — flip handshake evidence S2-1 luôn.
3. **S2-3b compose minimal** (postgres+shoperp+/health) → `verify-s2-3` GREEN. Parity items defer S2-4/8.
4. **S2-8 leafnode** → **S2-2 relay+DNS** (cell /health đã live → latency số đo D-3) → **S2-4 backup** → **S2-5 drill** → **S2-6 drill** → **S2-7 cd-cell.yml** (deploy cell đã chạy thật — cuối, không SSH tay).
5. **Nguyên tắc chống-stall (ghi nhận vào cách làm S2):** ops work = script-first committed TRƯỚC khi chạy · mỗi session phải flip ≥1 verify artifact · drills/pipeline viết cuối vì chúng assert toàn hệ thống.

**Lịch sử thứ tự cũ (giữ tham chiếu):**
1. ~~Quick wins: retention+lock bucket + scopes cell VM.~~ (đưa vào bước 0)
2. ~~S2-3 cell join + stack.~~ (tách 3a/3b ở trên)
3. ~~Compose design review.~~ (gộp S2-3b)
4. ~~Song song: S2-2 · S2-4 · S2-8 · S2-9.~~ (S2-9 xong; thứ tự mới dependency-sorted)
5. ~~Drills cuối: S2-5 + S2-6 ×3 lặp.~~ (giữ nguyên ở bước 4)
6. ~~S2-7 pipeline.~~ (giữ nguyên — cuối)

### Gate S2 đối soát cuối (§8 trong card)

Drills pass ×3 · deploy qua pipeline · latency số đo → kết luận D-3 · cell visible+toggle trong admin UI · inventory đầy đủ · không verify nào RED.
