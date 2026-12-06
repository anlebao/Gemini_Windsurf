# EDGE-CELL MODEL — MASTER PLAN v2 (cell-in-a-box) — "Simulation-first, thin-slice pilot"

> **Trạng thái:** DRAFT v2 — chờ PO approve cùng SRS. CHƯA implement.
> **Ngày:** 2026-12-05 (v2: thay E0–E4 bằng S0–S4 sau review phản biện — an toàn hơn, nhanh hơn, ít impact prod hơn, TDD-first)
> **SRS:** `docs/requirements/SRS_VanAn_EdgeCell_Model_v1.0.md` · **Design:** `docs/design/cell-based-regional-scale.md` §18 (v2.0)
> **Phạm vi:** đưa edge-cell từ spec → pilot box-001 production (site/tỉnh thứ 2). Không gồm regional cell build-out.
> **Policy:** LOCAL-ONLY (Doc Commit Policy) — commit local, không push.

## 0. Audit facts nền (verified 2026-12-05 — chi tiết SRS §10)

- Accounting đã tách DB (`IAccountingDbContext`, 18 entities, `ACCOUNTING_CONNECTION_STRING` trên ShopERP); posting machinery `EntryPostingStatus` + `JournalPostingRetryWorker` (60s poll, **max 5 attempts** → gap R-ACCT-2 — hiện cả GCP cũng kẹt Failed vĩnh viễn nếu accounting VPS flap); `PendingInvoiceQueue`, `OutboxEvent.RoutingKey` có sẵn.
- `Outlet`/`Order.OutletId` đã implement (12-01) — prerequisite compliance xong.
- `Cell` entity + `Tenant.CellId`/`ShopInstance.CellId` **chưa tồn tại** → Gate 5 (ask tối thiểu, additive-only).
- NATS prod: no auth/TLS — nhưng edge leaf↔hub chạy TRONG WireGuard (đã mã hóa transport) → TLS hardening **defer được sang S4**, không blocking pilot.
- Prod PG `archive_mode=off` → bật WAL archive là việc bắt buộc, hưởng lợi kèm hybrid audit.
- GCP fleet: 9 VPS, ~$150–170/tháng; control plane giữ nguyên.

## 1. Chiến lược tổng thể — 3 nguyên tắc

1. **Simulation-first:** không mua hardware, không chờ site, không đụng prod cho tới khi recipe chứng minh được trong **virtual edge lab** (GCP VM đóng vai box + toxiproxy WAN-partition). Mọi rủi ro lớn kill bằng test trước khi tốn 1 đồng CAPEX.
2. **TDD theo tính testable:** Track A (accounting resilience) là thuần software → làm ĐẦU TIÊN với test red viết trước; hạ tầng theo sau. Lợi ích phụ: accounting resilience fix luôn gap hiện có của hệ GCP (impact ngược = cải thiện, không phải rủi ro).
3. **Thin-slice pilot:** federation-lite — order flow local hoàn toàn (vốn đã vậy trên box), loyalty single-cell-consistent như hôm nay, tenant seeding qua provisioning export. Hardening (NATS TLS proper, relay HA, fleet dashboard, loyalty cross-cell) defer S4.

```
S0 (w0–1)   Decisions + TDD red — viết test FAIL trước, đo latency thật cho D-3
S1 (w1–3)   Track A: accounting resilience — pure software, CI partition-simulation
S2 (w1–4)   Virtual edge lab trên GCP — chứng minh full topology, drills automated
S3 (w4–6)   Chốt recipe → MỚI mua box → pilot 10 tenants → 2 tuần → 100 tenants
S4 (post)   Hardening: NATS TLS proper, hub quorum, relay HA, fleet, loyalty replication
S5 (post)   Cell factory: installer ISO/USB zero-touch — bare PC → Active cell không SSH tay
```

S1 ∥ S2 chạy song song (độc lập hoàn toàn). S3 chỉ start khi S1+S2 pass gates.

## 2. Phases chi tiết

### S0 — Decisions + TDD scaffolding (không viết production code)

| # | Task | Done-when |
|---|---|---|
| S0-1 | PO chốt D-1..D-6 (BOM/ops owner · site pilot · relay placement · remote-recovery · retry option · Gate 5) | signed-off |
| S0-2 | **Latency probe cho D-3** (~2h): dựng WG tunnel từ internet nhà/văn phòng VN → GCP Singapore, đo RTT/loss/jitter trong giờ cao điểm | có số đo → chọn relay placement bằng data |
| S0-3 | Viết test FAIL cho WAN-down matrix (§3) — toxiproxy trước accounting connection trong integration test env | suite đỏ, commit vào CI |
| S0-4 | Gate 5 ask gói tối thiểu: `Cell` entity + `Tenant.CellId`/`ShopInstance.CellId` nullable — additive-only, backfill cell-0 | PO approve |

**Gate S0:** decisions chốt + test suite đỏ trong CI.

### S1 — Track A: accounting posting resilience (TDD thuần, zero infra dependency)

| # | Task | Done-when | TDD pair |
|---|---|---|---|
| S1-1 | Posting fail-open: bọc order→entry path — accounting unreachable → `EntryPostingStatus(Pending)`, order vẫn thành công | test T1 green | T1 |
| S1-2 | **Periodic requeue job** (đơn giản hóa connectivity-watchdog): cứ X phút requeue `Failed`→`Pending` (attempts < 20; ≥20 = poison → stay Failed + alert) | test T2 green | T2 |
| S1-3 | Detector "order không bút toán": orders Completed thiếu entry/status → enqueue Pending + alert | test T5 green | T5 |
| S1-4 | Invoice obligation offline: queue local; `IssuedAt` vs `SubmittedAt` tách rõ; submit đúng thứ tự khi reconnect | test T4 green | T4 |
| S1-5 | Voucher sequence offline: KHÔNG cấp số khi accounting unreachable — queue chứng từ; reconnect → cấp số trong cùng tx ghi chứng từ, gap-free | test T3 green | T3 |
| S1-6 | Reconcile daily per-cell: orders↔entries count/sum + sequence gap audit | test T6 green | T6 |

**Gate S1:** full WAN-down matrix green trong CI (partition giả lập 2h); `guard-check.ps1` + `dotnet build` + Core.Tests pass. **Impact ngược tích cực:** fix luôn gap accounting-flap của hệ GCP hiện tại.

### S2 — Virtual edge lab (KHÔNG hardware — song song S1)

| # | Task | Done-when |
|---|---|---|
| S2-1 | WG hub trên control plane + subnet `10.99.x.0/24` không overlap GCP | handshake OK |
| S2-2 | Relay (nginx/YARP): `api-labcell.*` → WG IP virtual box; TLS terminate + health-check qua tunnel | curl 200 qua relay |
| S2-3 | Virtual box: 1 GCP e2-small cài **đúng stack cell** (compose y như physical box sẽ chạy — 5 VM flattened thành compose project trên 1 VM) | cell stack up, /health local OK |
| S2-4 | WAL archive + restic từ virtual box → backup repo (immutable, delete-right tách) | segment + snapshot flowing |
| S2-5 | **Automated WAN-loss drill**: kill tunnel (script) → tạo đơn local → restore → verify script assert: orders intact + entries posted + sequence gap-free — KHÔNG check tay | drill script pass trong CI hoặc cron lab |
| S2-6 | **Automated restore drill**: destroy PG data → restore từ WAL+restic → count/checksum assert | drill script pass |
| S2-7 | Deploy-via-WG từ CI runner + `cd-cell.yml` skeleton dynamic-matrix từ cells.json | deploy lab cell bằng pipeline, không sửa YAML |
| S2-8 | NATS leaf trên virtual box → hub qua WG (**không TLS — WG đã mã hóa; leaf-only auth trên hub MỚI, bus hiện tại không đụng**); verify buffer khi ngắt link → flush | message flow + buffer test pass |
| S2-9 | **Cell admin UI (basic) cho system admin** — map `Cell` entity vào DbContext + migration additive; clone pattern `ShopInstances.razor` thành `Cells.razor`: fleet list (Code/Type/Status/SiteId), toggle Activate/Decommission, health badge probe qua relay tunnel (S2-2), link cells.json registry (S2-7) làm source of truth. KHÔNG phải fleet dashboard đầy đủ (WAL-gap/backup-age/update-drift/RMA vẫn là S4-3) — phạm vi chỉ là registry + toggle + health probe hiển thị | admin xem được lab cell trong UI, toggle đổi Status trong DB, health badge reflect tunnel probe |

**Decisions LOCKED 2026-12-05 (PO):** WG hub trên instance riêng e2-micro (D-WGH) · backup repo = GCS bucket + retention lock (D-BKP) · relay trên GCP Singapore control plane — latency đo trong lab, gate validate/refute D-3 · execution card: `docs/AI/tasks/edge_cell_model/task_edge_cell_s2_virtual_edge_lab.md`.

**Gate S2:** drills automated pass lặp lại được (≥3 lần); deploy qua pipeline; latency relay+WG đo được và ghi nhận; lab cell visible + toggleable trong admin UI.

### S3 — Hardware pilot (chỉ sau Gate S1+S2)

| # | Task | Done-when |
|---|---|---|
| S3-1 | Procurement theo BOM đã chốt (SRS §9.1: vPro mini PC ~18tr + UPS ~1.5tr, tự mua/burn-in) + spare box — recipe đã proven ở S2, chỉ clone | box về Vạn An Cafe |
| S3-2 | Provision theo runbook §18.10-variant-B: FDE, template clone, WG join, relay route, secrets, registry insert | Status=Provisioning |
| S3-3 | Drill lại trên hardware thật: WAN-loss (rút dây) + box-replace (box spare) — cùng script verify của S2 | drill log pass |
| S3-4 | RV 5-layer qua relay + buyer latency thật (validate/refute D-3) | RV pass |
| S3-5 | Onboard **10 tenants** (cohort: Vạn An Cafe thật + merchant quen + synthetic load) → đo 2 tuần → lên 100 | Active, 0 P1-incident |
| S3-6 | Viết + bàn giao runbook **"3 việc cơ học"** cho nhân viên site (rút-cắm điện · bấm nguồn · đóng gói ship box — kèm ảnh box thật); log mọi lần can thiệp vật lý | runbook tại site, log bắt đầu ghi |

**Gate S3:** box-001 Active ≥2 tuần không P1-incident; drills có log; latency có số; **≤2 lần can thiệp vật lý/2 tuần** (vượt = xem lại mô hình trước khi nhân bản — validate giả định ops-owner hybrid).

### S4 — Hardening khi scale (sau pilot pass — KHÔNG làm trước)

| # | Task | Trigger |
|---|---|---|
| S4-1 | NATS TLS proper + hub quorum 3-node (migration rolling như §5.1) | >1 box |
| S4-2 | Relay ×2 + failover; re-visit relay VN | >5 box |
| S4-3 | Fleet dashboard (cell-mon): box-offline/WAL-gap/backup-age/update-drift + spare pool + RMA runbook | >10 box |
| S4-4 | Loyalty cross-cell replication thật (§15 spec) | khi pilot tenants có roaming buyers đáng kể |
| S4-5 | Consolidation → regional cell (§9 Draining+fencing+dual-run) | density ngưỡng §18.8 |

### S5 — Cell factory: installer zero-touch (bare PC → Active cell — sau pilot pass, trước khi nhân bản)

Mục tiêu: biến provisioning thành **sản phẩm** — nhân viên site chỉ làm đúng "3 việc cơ học" (cắm USB + mạng + điện), box tự provision hoàn toàn. Đây cũng là nền của ship-replace RMA và là enabler deploy box-2 ở tỉnh xa **không cần đi cùng** (D-2: box-2 = consumer đầu tiên của S5).

| # | Task | Done-when |
|---|---|---|
| S5-1 | Golden recipe freeze: pin versions (PVE x.y, VM template images, compose tags) — installer chỉ build từ recipe đã proven ở S3/S4 | recipe file versioned trong repo |
| S5-2 | Automated PVE install: answer-file ISO/USB unattended (PVE ≥8.1 hỗ trợ) + **FDE key mới mỗi box** — CẤM clone golden image chứa sẵn key (fleet-shared key = vi phạm R-BOX-4); key escrow lên control plane | USB boot → PVE cài xong hands-off |
| S5-3 | First-boot bootstrap agent: box tự sinh hardware identity → gọi enrollment API control plane (**one-time token/box, không reuse**) → nhận WG keys + cell assignment → clone templates + deploy cell stack → tự insert Cells registry Provisioning→Active | box tự xuất hiện trong registry + fleet dashboard |
| S5-4 | Installer build pipeline trong CI: versioned ISO/USB artifact + release notes; rollback = flash bản cũ | CI artifact downloadable |
| S5-5 | **Bare-metal drill**: PC mới chưa từng provision → cắm USB+mạng+điện → Active cell; đo time-to-Active (target: hands-on ≤15 phút, hands-off ≤2h) + validate luôn ship-replace flow (box mới + restore backup từ control plane) | drill pass trên bare PC thật |

**Nguyên tắc security S5:** installer media chứa ZERO secret — mọi credential per-box cấp lúc enrollment; FDE key escrow verify bằng restore drill; token one-time — lộ USB đã dùng ≠ compromise.

**Gate S5:** bare PC chưa từng đụng → Active cell KHÔNG cần SSH tay; box-2 tỉnh xa deploy được bằng cách ship trần PC + USB cho nhân viên site.

## 3. TDD test matrix (WAN-down — viết RED ở S0, GREEN ở S1)

| # | Test | Hành vi kỳ vọng |
|---|---|---|
| T1 | Order completed khi accounting DB unreachable | Order thành công; `EntryPostingStatus=Pending` |
| T2 | Partition 2h giả lập → heal | 100% entries Posted sau reconnect; 0 kẹt Failed |
| T3 | Cấp số chứng từ khi offline | KHÔNG cấp số; queue; reconnect → gap-free, cấp số trong cùng tx ghi CT |
| T4 | Invoice obligation khi offline | `IssuedAt` = giờ thực tế; `SubmittedAt` khi post; thứ tự đúng |
| T5 | Detector job | Inject divergence fixture → phát hiện + requeue + alert |
| T6 | Reconcile daily | count/sum orders↔entries match; mismatch → report |

Kỹ thuật: **toxiproxy** (hoặc docker network control) chặn trước accounting connection trong integration test — WAN flap thành test case deterministic, không cần hardware.

## 4. Impact ngược — so sánh trước/sau re-plan

| Item | Plan v1 (E0–E4) | Plan v2 (S0–S4) |
|---|---|---|
| NATS TLS rolling trên prod bus | Tuần 1, blocking | **Không cần cho pilot** (leaf trong WG) — S4 |
| Giá trị đo được đầu tiên | Sau ~5–6 tuần | ~3 tuần (S1 fix luôn accounting-flap gap của GCP) |
| CAPEX commit | Trước khi chứng minh recipe | **Sau khi lab pass drill** — rủi ro mua sai ≈ 0 |
| Rủi ro accounting write path | Cao | Giảm — TDD partition-simulation + periodic requeue đơn giản |
| Cost của thin-slice | — | Loyalty roaming replication chưa có ở pilot (documented limitation); NATS plaintext-trong-WG tạm thời (transport đã mã hóa) |
| Việc trên prod giữ nguyên | — | `archive_mode=on` + WAL archive prod PG (làm trong S2-4 chung stream backup); CellId migration additive (S1-song song hoặc S2) |

## 5. Risks

| Risk | L×I | Mitigation |
|---|---|---|
| Accounting divergence ngầm khi WAN flap | M×H | TDD matrix + Gate S1 cứng; reconcile daily; detector S1-3 |
| Box theft/mất tại site | M×H | FDE + key-at-boot + backup repo (loss ≤ last WAL segment) |
| Ops logistics phần cứng phân tán | H×M | Simulation-first trì hoãn vấn đề tới khi recipe proven; ship-replace; fleet floor ở S4 |
| Buyer latency qua relay+WG | M×M | Probe ở S0-2 bằng data trước khi chốt D-3; đo lại S3-4 |
| Federation-lite âm thầm thành spec | M×M | Documented là pilot-limitation; trigger upgrade rõ ở S4-4 |
| Site ISP đứt dài → WAL gap lớn | M×M | Alert gap >N phút; SLO degrade documented SRS §6 |

## 6. Estimate & dependencies

- **CAPEX pilot:** 1 box vPro ~18tr + UPS mini ~1.5tr + spare box (cho drill, reuse làm box-002 sau) — commit **sau Gate S2** `[ASM]`; BOM chi tiết SRS §9.1.
- **GCP incremental:** 1 e2-small lab (~$13/tháng, xóa sau pilot) + relay/hub nhỏ (~$20–40/tháng).
- **Effort (rough):** S0 ~2–4d · S1 ~1.5–2w · S2 ~1.5–2w (song song S1) · S3 ~1–2w (kể drills + 2 tuần observe). Tới Active ~5–6 tuần nhưng **giá trị đầu tiên ở tuần 3** và CAPEX risk hoãn tới tuần 4.
- **Dependencies chéo:** BACKUP_DR strategy (hybrid audit) — reuse restic/WAL design; NATS security spec §5.1 — thực thi ở S4, không phải S0.

## 7. Decisions status

**✅ CHỐT 2026-12-05 (SRS §9.1):** D-1 BOM pilot = business mini PC vPro ~18tr + UPS ~1.5tr (fleet BOM defer sau pilot data) · buyer = tự mua/burn-in pilot, fleet procurement defer S4 · ops-owner = hybrid remote-owner + site-staff runbook "3 việc cơ học" (gate metric: ≤2 can thiệp vật lý/2 tuần) · D-2 site pilot = **Vạn An Cafe**, cohort = 1 thật + merchant quen + synthetic load, box-2 tỉnh xa sau pilot · D-4 = vPro cho pilot, fleet defer · D-5 = **periodic requeue** (S1-2), watchdog chỉ là optimization S4.

**⏳ Còn lại:** D-3 relay placement (quyết sau probe S0-2 bằng data) · D-6 Gate 5 approve R-DOM tối thiểu additive.
