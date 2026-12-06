# TASK CARD: EDGE-CELL S2 — VIRTUAL EDGE LAB EXECUTION CARD v1

> **Status:** ACTIVE — ~15% (nen ha tang dung, phan kho chua bat dau). Review trung thuc 2026-12-06: drills/compose/pipeline — phan quyet dinh gate — deu con nguyen.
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

- [ ] Verify script `verify-s2-3-virtual-cell.sh` đã viết (chưa chạy RED — cần chạy để có red-evidence đúng TDD).
- [ ] **Compose design = work item undefined lớn nhất của phase.** Diff từ `docker-compose.edge.yml`: bỏ khachlink/certbot/nginx (central phục vụ), thêm nats-leafnode + backup sidecar + PG `archive_mode`. Cell chạy ShopERP+postgres+nats(+seq?). Chưa bắt đầu — cần review riêng trước khi viết.
- [x] VM `vanan-cell-lab` RUNNING `34.101.132.230` (Jakarta) — **chưa config gì**: chưa Docker, chưa wireguard, chưa join peer `10.99.0.10`.
- [ ] **Lưu ý thiết kế:** lab cell có external IP nhưng box thật sẽ KHÔNG — mọi config/deploy path phải giả định cell chỉ reachable qua WG (`10.99.0.10`), cấm hardcode ext IP.
- [ ] **Cell enrollment → auto-register ShopInstance (PO approved 2026-12-05):** ShopInstance KHÔNG được gán tay vào cell như thao tác riêng — nó sinh ra cùng cell trong enrollment: 1 row ShopInstance đại diện ShopERP của cell với `CellId` set ngay, `BaseUrl` = relay route, `HealthCheckUrl` qua tunnel. Invariant pilot: 1 cell = 1 ShopInstance. Lab cell phải đi qua flow này — vừa là done-when vừa là rehearsal cho runbook S3-2.
- [ ] Done-when: verify script GREEN — cell stack healthy + WG handshake với hub + ShopInstance record tồn tại với CellId đúng.

### 6.3 S2-2 — Relay nginx trên control plane → WG IP cell

- [ ] Verify script `verify-s2-2-relay.sh` (RED): `curl -H "Host: api-labcell.khachvip.online"` (hoặc DNS thật nếu cấu hình) qua relay trả 200 từ cell `/health`; health-check upstream qua tunnel pass.
- [ ] **DNS `api-labcell.khachvip.online` CHƯA TỒN TẠI** — phải tạo record trỏ control plane IP (`136.85.94.119`) trước khi verify public được.
- [ ] Relay config: upstream = `10.99.0.10` qua tunnel. **Open decision:** (a) server block additive trên nginx gateway — rẻ nhưng đụng config production có restart; (b) proxy process riêng trên gateway VPS — sạch blast-radius. Đề xuất (b) nếu effort chấp nhận được.
- [ ] Control plane join WG làm peer `10.99.0.2` (đề xuất — đơn giản hơn route-qua-hub) — chưa implement, gateway cần wireguard package.
- [ ] Done-when: verify GREEN từ bên ngoài public internet.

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
| S2-3 | `verify-s2-3-virtual-cell.sh` | compose healthy + /health 200 + handshake | ⬜ script có, VM có, config chưa |
| S2-2 | `verify-s2-2-relay.sh` | curl 200 qua public relay + latency number | ⬜ script có, DNS+relay chưa |
| S2-4 | `verify-s2-4-backup.sh` | bucket listing + restic snapshots + lock on | ⬜ script CHƯA viết, bucket trống chưa lock |
| S2-5 | `drill-wan-loss.sh` | drill log PASS ×3 (orders intact, entries posted, gap-free) | ⬜ CHƯA viết |
| S2-6 | `drill-restore.sh` | drill log PASS (checksums match) | ⬜ CHƯA viết |
| S2-7 | cd-cell.yml run | gh run SUCCESS cho cell-lab | ⬜ cells.json có, pipeline chưa |
| S2-8 | buffer test | message flow log + flush evidence | ⬜ CHƯA |
| S2-9 | xunit/bunit + RV | test pass + production UI navigate được | ⬜ spec đủ, code chưa |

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
- Quota-increase SG retry sau 24h cho headroom (không blocking — lab đã ở Jakarta).
- 7+ commits local unpushed — timing push do PO quyết.
- Lab đang burn ~$21/tháng (2 VM RUNNING) — nếu pause implement dài nên stop instances thay vì để chạy.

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
- **2026-12-06 honest review entry:** tiến độ thực ~15%. Green hiện có = nền hạ tầng (hub+VMs+firewall+bucket), KHÔNG phải bằng chứng vận hành. Phần quyết định gate — compose design, drills x3, pipeline, relay public, NATS buffer, UI — toàn bộ chưa bắt đầu. Weaknesses tự khai: (a) verify-s2-1 green là rerun sau transient, không phải first-pass; (b) retention-lock chưa apply nên bucket hiện KHÔNG immutable — xóa object bây giờ là mất thật; (c) handshake S2-1 chưa có evidence — "hub live" chỉ nghĩa interface up; (d) compose design là vùng unknown lớn nhất, estimate sai sót dễ nhất.
## 12. HANDOFF — session mới đọc block này để tiếp tục S2 tới 100%

### Ground truth hiện tại (2026-12-06)

- Lab ở **Jakarta `asia-southeast2-a`**, project `vanan-prod` (KHÔNG phải SG — lý do quota §11).
- `vanan-wg-hub`: RUNNING, ext `34.101.99.143`, internal `10.184.0.2`, wg0 up `10.99.0.1/24` — **verify-s2-1 GREEN 4/4** (handshake chờ cell).
- `vanan-cell-lab`: RUNNING, ext `34.101.132.230`, internal `10.184.0.3` — **trống hoàn**: chưa docker, chưa wireguard, chưa compose.
- `gs://vanan-edge-lab-backup` tồn tại nhưng **chưa immutable** (retention chưa apply).
- Firewall `allow-wireguard` udp:51820 applied. `cells.json` v1 committed.
- Commits local unpushed: `cf90be02` `331bd296` `ec0b6e8c` `c149b2de` `4ccfad43` `53fb8bd5` + vài docs commit — push timing do PO quyết.

### Gotchas đã trả giá — đừng trả lại

1. **plink Windows:** ssh lần đầu mỗi host cần `echo y | gcloud compute ssh ...` (host-key cache). Sau đó non-interactive.
2. **gcloud trên box này rất chậm** (30-120s/lệnh): dùng `timeout`, script dài chạy `bash script.sh > /tmp/x.log 2>&1 &` rồi poll log — KHÔNG chain nhiều gcloud trong 1 exec chờ trực tiếp.
3. **Interactive prompts:** luôn `--quiet` — lệnh thiếu nó sẽ hang vô hạn ở prompt (bài học retention-lock).
4. **Quota API:** request-increase đã hết hạn mức ngày (429) — retry sau 24h nếu cần headroom SG, nhưng lab không còn phụ thuộc.
5. **Cell lab có external IP nhưng box thật sẽ không** — mọi config/deploy chỉ dùng `10.99.0.10` qua WG.

### Thứ tự thực hiện đề xuất (theo critical path §6)

1. **Quick wins trước (30 phút):** reapply retention+lock bucket `gcloud storage buckets update gs://vanan-edge-lab-backup --retention-period=2592000 --quiet` rồi `--lock-retention-period --quiet` → bucket immutable thật. Set scopes cho cell VM nếu chọn keyless GCS path (§5 item — quyết khi cell còn trống, rẻ nhất).
2. **S2-3 cell join + stack:** `echo y | gcloud compute ssh vanan-cell-lab --zone=asia-southeast2-a` → cài docker + wireguard → wg0.conf peer: `[Interface] Address=10.99.0.10/32`, `[Peer] PublicKey=<hub pubkey>, Endpoint=34.101.99.143:51820, AllowedIPs=10.99.0.0/24, PersistentKeepalive=25` → add peer vào hub wg0.conf (hub: `sudo wg set wg0 peer <cellpub> allowed-ips 10.99.0.10/32` + persist config) → chạy `verify-s2-3` + `verify-s2-1` (handshake green → S2-1 đóng hẳn).
3. **Compose design (unknown lớn nhất — review trước khi code):** diff `docker-compose.edge.yml` → `docker-compose.cell.yml`: postgres+WAL config, nats(+leafnode), shoperp (+gateway?), seq optional, backup sidecar. Bỏ khachlink/certbot/nginx. Ghi rationale vào card.
4. **Song song sau cell up:** S2-2 (tạo DNS record `api-labcell.khachvip.online` → `136.85.94.119` TRƯỚC, gateway join WG peer `10.99.0.2`, relay process riêng khuyến nghị) · S2-4 (SA + archive sidecar + restic) · S2-8 (NATS hub co-locate wg-hub, check version prod trước) · S2-9 (software slice độc lập, TDD xunit — có thể làm bất cứ lúc nào).
5. **Drills cuối** (cần mọi thứ trên): S2-5 wan-loss (iptables DROP udp/51820 trên cell, KHÔNG wg-quick down) + S2-6 restore; scheduler cron/CI cho ×3 lặp.
6. **S2-7 pipeline:** `cd-cell.yml` dynamic-matrix từ cells.json, SSH `-J` qua hub.

### Gate S2 đối soát cuối (§8 trong card)

Drills pass ×3 · deploy qua pipeline · latency số đo → kết luận D-3 · cell visible+toggle trong admin UI · inventory đầy đủ · không verify nào RED.
