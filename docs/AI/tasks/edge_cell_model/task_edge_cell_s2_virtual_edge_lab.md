# TASK CARD: EDGE-CELL S2 — VIRTUAL EDGE LAB EXECUTION CARD v1

> **Status:** ACTIVE — IMPLEMENT kickoff 2026-12-05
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

- [ ] Xác định GCP project/zone chuẩn xác cho lab resources (verify bằng `gcloud config` + fleet hiện hữu).
- [ ] Kiểm tra subnet internal hiện hữu (10.148.x.x) — xác nhận `10.99.0.0/24` cho WG không overlap.
- [ ] Inventory startup-script/metadata patterns của fleet VPS hiện tại để nhân bản cho lab VMs.
- [ ] Xác nhận SSH access từ dev box vào instance mới qua `gcloud compute ssh`.
- [ ] Đọc kỹ `docker-compose.edge.yml` hiện hữu — xác định diff cần thiết cho "cell flattened stack" (5 VM → 1 compose project).
- [ ] Xác nhận GCS bucket naming + IAM pattern hiện có của project trước khi tạo backup bucket.
- [ ] Xem cấu trúc nginx multi-VPS hiện hữu (`nginx/` entrypoints) để quyết định relay là config mở rộng hay service riêng.
- [ ] Xác định NATS version hiện tại prod — leafnode cần hub server version tương thích.

## 6. Implementation slices — traceability

### 6.1 S2-1 — WG hub trên instance riêng + subnet 10.99.0.0/24

- [ ] Verify script `verify-s2-1-wg-hub.sh` viết trước (RED): assert instance tồn tại, `wg show` interface up, UDP 51820 reachable, subnet không overlap.
- [ ] Provision `vanan-wg-hub` e2-micro (script `provision-wg-hub.sh`): Debian, IP forwarding, firewall rule UDP 51820 ingress.
- [ ] WireGuard install + hub config: listen 51820, subnet `10.99.0.0/24`, hub IP `10.99.0.1`.
- [ ] Keypair sinh trên hub, private key KHÔNG rời máy.
- [ ] Done-when: verify script GREEN + handshake test từ một peer thật (virtual cell ở S2-3 — nếu cell chưa có, chấp nhận hub-side evidence + handshake deferred tới S2-3 join).

### 6.2 S2-3 — Virtual cell: GCP e2-small đúng stack cell

*(Thứ tự thực thi ưu tiên sau S2-1 vì nhiều slice phụ thuộc — numbering giữ theo master plan.)*

- [ ] Verify script `verify-s2-3-virtual-cell.sh` (RED): instance up, compose services healthy, `/health` local trả 200, WG peer joined.
- [ ] Design task nhỏ: diff `docker-compose.edge.yml` hiện hữu → `docker-compose.cell.yml` — flatten đúng stack physical box sẽ chạy (postgres + nats-leaf + shoperp/gateway + seq nếu cần). Ghi diff rationale.
- [ ] Provision `vanan-cell-lab` e2-small (script `provision-cell.sh`), join WG làm peer `10.99.0.10`.
- [ ] Compose up trên cell; `/health` OK từ trong VM.
- [ ] **Cell enrollment → auto-register ShopInstance (PO approved 2026-12-05):** ShopInstance KHÔNG được gán tay vào cell như thao tác riêng — nó sinh ra cùng cell trong enrollment: 1 row ShopInstance đại diện ShopERP của cell với `CellId` set ngay, `BaseUrl` = relay route, `HealthCheckUrl` qua tunnel. Invariant pilot: 1 cell = 1 ShopInstance. Lab cell phải đi qua flow này — vừa là done-when vừa là rehearsal cho runbook S3-2.
- [ ] Done-when: verify script GREEN — cell stack healthy + WG handshake với hub + ShopInstance record tồn tại với CellId đúng.

### 6.3 S2-2 — Relay nginx trên control plane → WG IP cell

- [ ] Verify script `verify-s2-2-relay.sh` (RED): `curl -H "Host: api-labcell.khachvip.online"` (hoặc DNS thật nếu cấu hình) qua relay trả 200 từ cell `/health`; health-check upstream qua tunnel pass.
- [ ] Relay config trên control plane Singapore: upstream = `10.99.0.10`, TLS terminate, health-check path qua tunnel.
- [ ] Control plane join WG làm peer (hoặc route qua hub — quyết trong lúc implement, ghi rationale).
- [ ] Done-when: verify GREEN từ bên ngoài public internet.

### 6.4 S2-4 — WAL archive + restic → GCS retention-lock bucket

- [ ] Verify script `verify-s2-4-backup.sh` (RED): WAL segments flowing (list bucket có file mới trong X phút), restic snapshots count > 0, retention lock enabled trên bucket.
- [ ] Tạo bucket `vanan-edge-lab-backup` với retention policy 30 ngày + LOCK (cẩn thận: irreversible — confirm period trước lock).
- [ ] Service account cho cell: quyền write/append, KHÔNG quyền delete.
- [ ] PG trên cell: `archive_mode=on`, archive_command đẩy WAL lên GCS (gsutil/gcsfuse — chọn trong lúc implement).
- [ ] restic init + cron snapshot config trên cell.
- [ ] Done-when: verify GREEN — segments + snapshots flowing liên tục.

### 6.5 S2-5 — Automated WAN-loss drill (integration test của cả phase)

- [ ] Drill script `drill-wan-loss.sh` viết TRƯỚC implementation hoàn chỉnh — skeleton assert: (1) kill WG tunnel trên cell, (2) tạo N đơn local qua API cell, (3) assert đơn thành công local, (4) restore tunnel, (5) poll assert entries posted central + sequence gap-free + orders intact, (6) exit code 0/1.
- [ ] Chạy drill FAIL lần đầu (red) nếu gap nào đó chưa đúng; fix tới khi GREEN.
- [ ] Done-when: drill PASS, output log lưu evidence; lặp được (không flaky).

### 6.6 S2-6 — Automated restore drill

- [ ] Drill script `drill-restore.sh`: (1) ghi checksum/count baseline orders+outbox, (2) destroy PG data trên cell (trong lab!), (3) restore từ WAL+restic, (4) assert counts/checksums khớp baseline.
- [ ] Done-when: drill PASS end-to-end không can thiệp tay.

### 6.7 S2-7 — Deploy-via-WG + cd-cell.yml dynamic matrix từ cells.json

- [ ] `cells.json` schema design + file đầu tiên chứa `cell-lab` (source of truth fleet — input cho cả pipeline lẫn S2-9 UI).
- [ ] `.github/workflows/cd-cell.yml`: dynamic matrix đọc cells.json, deploy qua WG tunnel (SSH vào 10.99.0.x từ runner qua hub hoặc relay jump — quyết trong lúc implement).
- [ ] Done-when: đổi version trong repo → pipeline deploy lab cell thành công, không sửa YAML, không SSH tay.

### 6.8 S2-8 — NATS leafnode trên cell → hub MỚI qua WG

- [ ] Hub NATS mới (leaf-only auth) — tuyệt đối không đụng bus production.
- [ ] Leafnode config trên cell connect qua WG; verify message flow.
- [ ] Buffer test: ngắt link, publish trên cell, khôi phục, assert flush.
- [ ] Done-when: message flow + buffer test pass, có log evidence.

### 6.9 S2-9 — Cell admin UI (software slice — TDD chuẩn)

- [ ] Test red trước: xunit cho Cell mapping/registry service + bunit/component test cho `Cells.razor` nếu framework sẵn có trong repo (check precedent trước).
- [ ] Migration additive: map `Cell` entity vào DbContext + bảng `Cells` (đúng D-6 wiring deferred sang S2).
- [ ] `Cells.razor` clone pattern `ShopInstances.razor`: fleet list (Code/Type/Status/SiteId), toggle Activate/Decommission, health badge từ relay probe (S2-2), source of truth `cells.json` registry.
- [ ] **Nav registration (bắt buộc theo repo pattern):** đăng ký link `Cells` vào `Sitemap.razor` (nơi ShopInstances/TenantManagement đang link) + admin menu section tương ứng — trang admin không có link là unreachable. Verify bằng cách navigate từ UI thật trong RV, không chỉ direct URL.
- [ ] **Tenant placement semantics (PO approved 2026-12-05):** tenant không gán thẳng vào cell độc lập — chuỗi source of truth là `Tenant → ShopInstance → Cell`; `Tenant.CellId` là denormalized copy phục vụ aggregation (T6) và PHẢI derive từ `Tenant.ShopInstance.CellId` mỗi khi assign/reassign, không cho set độc lập (chống drift — reconcile T6 là detector dự phòng). Placement là operator decision theo địa lý qua dropdown ShopInstance hiện hữu; không auto-placement algorithm trong pilot (S4+). UI dropdown/Cells.razor phải hiển thị rõ instance nào cloud (CellId=null) vs cell nào để operator không gán nhầm.
- [ ] KHÔNG làm fleet dashboard đầy đủ — WAL-gap/backup-age/update-drift/RMA vẫn S4-3.
- [ ] Done-when: admin xem/toggle được lab cell trong UI trên production sau deploy; health badge reflect tunnel probe.

## 7. Evidence matrix — cơ sở đối soát hoàn thành

| Slice | Verify artifact | Evidence cần | Status |
|---|---|---|---|
| S2-1 | `verify-s2-1-wg-hub.sh` | **GREEN 4/4** 2026-12-06: RUNNING + natIP 34.101.99.143 + wg0 up 10.99.0.1 + firewall rule — handshake peer chờ S2-3 cell join | 🟢 core done, handshake deferred |
| S2-3 | `verify-s2-3-virtual-cell.sh` | compose ps healthy + /health 200 | ⬜ |
| S2-2 | `verify-s2-2-relay.sh` | curl 200 qua public relay | ⬜ |
| S2-4 | `verify-s2-4-backup.sh` | bucket listing + restic snapshots | ⬜ |
| S2-5 | `drill-wan-loss.sh` | drill log PASS (orders intact, entries posted, gap-free) | ⬜ |
| S2-6 | `drill-restore.sh` | drill log PASS (checksums match) | ⬜ |
| S2-7 | cd-cell.yml run | gh run SUCCESS cho cell-lab | ⬜ |
| S2-8 | buffer test | message flow log + flush evidence | ⬜ |
| S2-9 | xunit/bunit + RV | test pass + production UI screenshot/verify | ⬜ |

## 8. Gate S2 checklist (đối soát cuối phase)

- [ ] Drills automated pass lặp lại ≥3 lần (log từng lần).
- [ ] Deploy qua pipeline thành công ít nhất 1 lần.
- [ ] Latency relay+WG có số đo ghi nhận → kết luận D-3 (validate/refute).
- [ ] Lab cell visible + toggleable trong admin UI.
- [ ] §10 inventory đầy đủ — mọi GCP resource có label/purpose/cost.
- [ ] Không còn verify artifact nào RED.

## 9. Out-of-scope register (không quên, không làm trong S2)

- Hardware procurement, box burn-in — S3.
- NATS TLS proper, hub quorum, relay HA, fleet dashboard full, loyalty cross-cell — S4.
- Installer zero-touch — S5.
- POS-side offline invoice obligation capture wiring — e-invoice edge design (noted từ S1).
- metering/voice health anomalies phát hiện trong RV S1 — xử lý riêng.

## 10. Lab resource inventory (cập nhật khi tạo)

| Resource | Type | Purpose | Est. cost/tháng | Created |
|---|---|---|---|---|
| `vanan-wg-hub` | e2-micro asia-southeast2-a | WG hub 10.99.0.1, ext 34.101.99.143 | ~$7 | ✅ RUNNING |
| `vanan-cell-lab` | e2-small asia-southeast2-a | virtual cell 10.99.0.10, ext 34.101.132.230 — chưa config | ~$14 | ✅ VM RUNNING |
| `vanan-edge-lab-backup` | GCS bucket asia-southeast1 | restic+WAL repo — retention-lock CHƯA apply (reapply next session) | ~$0–2 | ✅ CREATED |

## 11. Session progress log

- **2026-12-05 kickoff:** 3 decisions locked (D-WGH/D-BKP/D-3-relay-GCP). Task card created. Chưa implement.
- **2026-12-05 session 1 (commit `cf90be02` local):** TDD-red verify artifacts written + RED confirmed cho S2-1 (`verify-s2-1` FAIL đúng kỳ vọng trước infra). `cells.json` registry v1 + provision scripts. Pre-implementation facts verified: project `vanan-prod`, fleet `asia-southeast1` Singapore, subnet 10.148.x → `10.99.0.0/24` non-overlap confirmed. GCP ops: firewall rule `allow-wireguard` udp:51820 CREATED · bucket `gs://vanan-edge-lab-backup` CREATED (asia-southeast1, UBLA) — retention policy apply chưa confirm do gcloud shell instability trên dev box. **BLOCKER phát hiện:** quota `IN_USE_ADDRESSES` region asia-southeast1 = 8/8 hết (3 static + 5 ephemeral đều IN_USE production) → không tạo được external IP cho `vanan-wg-hub` → instance create FAILED. Quota increase request qua `gcloud beta quotas preferences` đã submit attempt với contact email — chưa confirm kết quả. **Insight kiến trúc quan trọng:** chỉ hub cần +1 external IP; cell VMs KHÔNG cần public IP (đúng mô hình thật — cell sau NAT outbound-only, verify script đã encode điều này).
- **2026-12-05 session 1c — REGION STRATEGY: lab ở asia-southeast2 (Jakarta).** Internal-only VM không có internet outbound (không Cloud NAT trong VPC; NAT mới ~$32/tháng vượt budget) → SG no-address path bỏ. Quota IP là per-region: Jakarta trống 0/8 → hub+cell đặt ở Jakarta VỚI external IP — topology faithful hơn cả SG-internal (control plane SG → qua internet/backbone → lab Jakarta ≈ SG → box VN thật). VPC là global nên relay SG vẫn internal-reach được lab nếu cần. SG lab VMs đã xóa (session-created, empty). Zone trong mọi scripts + cells.json = `asia-southeast2-a`. Production vẫn hoàn toàn ở SG — lab region separation còn là blast-radius bonus.
- **2026-12-05 session 1b — QUOTA BLOCKER RESOLVED BY ARCHITECTURE (không cần chờ approve):** phát hiện (a) request quota-increase chưa từng được tạo server-side do gcloud hang, (b) khi syntax đã đúng (`IN-USE-ADDRESSES-per-project-region` hyphens + `--email`) thì API báo **429 — daily quota-increase-request limit của project đã hết**, reset ~24h. **Quyết định: lab hub chạy internal-only IP** — tunnel WG trong lab đi qua VPC internal (`10.148.x`), không cần external IP vì endpoint external vốn là peer-side config (box thật S3 mới cần; hub config bất biến). Khi quota approve: `gcloud compute instances add-access-config` một lệnh, zero rework. Scripts đã patch (`--no-address` + `--tunnel-through-iap` cho ssh). Ý nghĩa autoscale: fleet cell production vốn outbound-only không tốn external IP nào per-cell — quota chỉ cần +1 cho hub duy nhất, nên model scale không bị quota ràng buộc. Retry quota request sau 24h vẫn nên làm để có headroom.
- **2026-12-05 session 1c-inflight:** mega-bootstrap dang chay tu tri — log tai git-bash `/tmp/lab-bootstrap.log` (win path `C:/Users/lebao/AppData/Local/Temp/lab-bootstrap.log`). Script da xoa SG hub+cell xong → dang tao `vanan-wg-hub` + `vanan-cell-lab` o `asia-southeast2-a` voi external IP → cai WireGuard tren hub, keys sinh tren may. Khi log co `BOOTSTRAP-DONE` + `HUB-PUBKEY`: chay `bash scripts/edge-lab/verify/verify-s2-1-wg-hub.sh` ky vong GREEN (handshake peer cho cell join o S2-3). Neu script chet giua chung: check `gcloud compute instances list` roi chay lai — moi buoc idempotent.
- **2026-12-06 session 1d — S2-1 CORE GREEN:** hub live tai Jakarta: ext `34.101.99.143`, internal `10.184.0.2`, wg0 up `10.99.0.1/24`, keys sinh tren may (pubkey trong log van an toan — private khong roi VM). `verify-s2-1` GREEN 4/4. Learnings: (a) plink Windows host-key interactive — workaround pipe `echo y |` lan dau moi host, sau do cached; (b) verify fail dau la transient tu host-key prompt, rerun la green; (c) cell VM `vanan-cell-lab` RUNNING `34.101.132.230` nhung CHUA config gi — next session ssh pipe y tuong tu, join WG la peer 10.99.0.10 roi compose design. Hub pubkey cho peer config: lay bang `gcloud compute ssh vanan-wg-hub --zone=asia-southeast2-a --command="sudo cat /etc/wireguard/hub-public.key"`.
- **Next-session entry point:** (1) xác nhận quota 12 đã approve chưa (`gcloud compute regions describe asia-southeast1 --format="yaml(quotas)"` | nếu chưa, PO tăng tay trong Console: IAM & Admin → Quotas → IN_USE_ADDRESSES asia-southeast1 → 12 — thường auto-approve phút); (2) re-apply retention+lock bucket với `--quiet` (lệnh đầu bị kill do thiếu --quiet hang ở prompt); (3) chạy `bash scripts/edge-lab/provision-wg-hub.sh` — idempotent, skip phần đã có; (4) verify-s2-1 GREEN → sang S2-3 compose design (diff từ `docker-compose.edge.yml` — cell KHÔNG chứa khachlink/certbot; cần nats-leafnode + backup sidecar + WAL config).
