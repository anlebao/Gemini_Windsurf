# SRS — VẠN AN EDGE-CELL MODEL (CELL-IN-A-BOX) v1.0

> **⚠️ SUPERSEDED by `SRS_VanAn_MicroEdge_Cell_v3.0.md` (2026-12-06)** — KHÔNG dùng làm spec.

**Phiên bản:** 1.0
**Trạng thái:** ~~DRAFT — chờ chủ dự án review/approve. CHƯA implement.~~ **SUPERSEDED**
**Ngày:** 2026-12-05 · **Thực hiện:** Devin
**Nguồn:** `docs/design/cell-based-regional-scale.md` v2.0 §18 (spec addendum) · `docs/AI/tasks/hybrid_cloud_audit/` (Phase-0 evidence) · codebase audit 2026-12-05 (bảng §10)
**Policy:** LOCAL-ONLY doc (Doc Commit Policy 2026-12-01) — commit local, không push

---

## 1. Bối cảnh & mục tiêu

Cell doc v1.x thiết kế **regional cell** (~1–1.5M tenants/cell trên VPS cloud) cho mục tiêu 4M tenants — điểm đến xa. Hiện trạng audit: PG 24MB, <1 order/s, ~1 tỉnh, team vận hành nhỏ (bottleneck = ops labor). Chủ dự án chọn deploy cell đầu tiên dạng **edge-cell**: mỗi cell = 1 mini PC Proxmox VE chở trọn stack cho **~100 tenants / ~1000 buyers**, đặt tại site (văn phòng/khu chợ/điểm tập trung tenants). Control plane giữ trên GCP/colo.

Mục tiêu của SRS này: định nghĩa đầy đủ yêu cầu để build edge-cell tier — phần mềm, hạ tầng, vận hành — với 2 ràng buộc bắt buộc từ chủ dự án:

1. **Ghi rõ impact ngược** lên các quyết định/thành phần hiện có (§7).
2. **Accounting phải chạy đúng** trong điều kiện box/WAN không ổn định (§5.4) — AccountingEntry immutable + gap-free per MST không được phá.

## 2. Định nghĩa

| Thuật ngữ | Nghĩa |
|---|---|
| Edge-cell | Cell `Type=edge` — partition theo SITE, ~100 tenants, chạy trên 1 box |
| Box | Mini PC + Proxmox VE tại site — disposable, thay thế được |
| Relay | Ingress reverse proxy trên control plane — terminate TLS + forward qua WireGuard tới box |
| Site | Địa điểm vật lý đặt box (có LAN cho staff POS/kitchen) |
| Regional cell | Cell `Type=regional` — partition theo tải (cell doc v1.x, KHÔNG đổi) |

## 3. Phạm vi

### 3.1 Trong phạm vi

- Tầng hạ tầng edge: box spec, Proxmox template, VM layout, WireGuard, relay, backup pipeline (WAL + restic), fleet monitoring.
- Thay đổi phần mềm cần thiết: `Cell` entity + `CellId` columns, env/config per cell, deploy pipeline cell-aware, posting resilience cho accounting qua WAN.
- Runbook provisioning (variant B — cell doc §18.10) + RV/DR drills.
- Pilot: 1 box (cell-002) cho site/tỉnh thứ 2 — đúng trigger P1 cell doc.

### 3.2 Ngoài phạm vi

- Regional cell build-out (vẫn theo roadmap v1.x).
- Shard accounting/metering theo cell — **CẤM** (cell doc §16.9/D14 giữ nguyên).
- Media/livestream/voice trên box (D18 — giữ control plane).
- Thay đổi business logic order/accounting/voucher ngoài posting resilience §5.4.
- Mua hardware / signing ISP — SRS này chỉ spec; mua sắm sau approve.

## 4. Nguyên tắc bắt buộc

- Audit/spec trước, implement sau; mọi claim kỹ thuật gắn tag `[VF]/[INF]/[ASM]/[OQ]`.
- Cell luôn là **logical** (`Cell` row) — box chỉ là deployment unit; mapping cell↔box thay đổi được.
- Single-writer-per-cell giữ nguyên (D5); AccountingEntry immutable giữ nguyên (Gate 5).
- Mọi phụ thuộc sync-blocking của prod control plane TUYỆT ĐỐI không đặt trên box/WAN (rule hybrid doc: prod không phụ thuộc on-prem — cell đích thì phụ thuộc box, đúng blast-radius design).
- NATS TLS+auth+accounts mandatory ngay từ box-1 (leaf qua WAN ngay từ ngày 1 — §5.1 cell doc được đôn lên P0).

## 5. Yêu cầu chi tiết

### 5.1 R-BOX — Box & virtualization

| # | Yêu cầu |
|---|---|
| R-BOX-1 | BOM tối thiểu: mini PC N100/Ryzen-5 6C · 32–64GB RAM · 2×NVMe 1TB ZFS mirror · ~30–50W · UPS mini khuyến nghị `[ASM]` |
| R-BOX-2 | Proxmox VE + 5 VM template: `cell-gw` (4c/8G), `cell-pg` (4c/12G), `cell-nats` (1c/2G), `cell-app` (6c/16G), `cell-mon` (1c/2G) — layout §18.3 cell doc |
| R-BOX-3 | Mỗi VM = compose project riêng (không 1 compose gom tất cả) |
| R-BOX-4 | Full-disk encryption; FDE key fetch từ control plane lúc boot qua WG; ZERO secret lưu trên box ngoài FDE |
| R-BOX-5 | Proxmox mgmt (pveproxy/SSH) chỉ listen trên WG interface; không expose ra LAN site |
| R-BOX-6 | Box outbound-only — KHÔNG yêu cầu static IP/public inbound ở site (loại WAN gate SRS §8 cho box) |

### 5.2 R-NET — Connectivity & ingress

| # | Yêu cầu |
|---|---|
| R-NET-1 | WireGuard site-to-site: 1 peer/box → WG gateway trên control plane; box-initiated outbound-only |
| R-NET-2 | Relay (nginx/HAProxy/YARP) trên control plane: route `api-{cell}.domain` → WG IP box; TLS terminate tại relay + TLS trong WG |
| R-NET-3 | PWA/`region.json` KHÔNG đổi contract — `api-{cell}` vẫn là endpoint; 421 re-pin (§15.6) giữ nguyên semantics |
| R-NET-4 | Staff path: LAN site → cell-gw trực tiếp (local DNS hoặc IP) — không đi qua WAN/relay |
| R-NET-5 | Relay availability ≥ target buyer-path SLO; khi >5 box → relay ×2 + failover (spec P2) |

### 5.3 R-DATA — Durability trên box

| # | Yêu cầu |
|---|---|
| R-DATA-1 | PG trên box = source of truth cho orders/tenant data của cell — ZFS mirror tối thiểu |
| R-DATA-2 | `archive_mode=on` + WAL archive → control-plane repo qua WG (async) — **bắt buộc**; hiện prod `archive_mode=off` phải bật kèm `[VF — GCP audit §3]` |
| R-DATA-3 | restic incremental → repo immutable (delete-right tách) — theo BACKUP_DR_STRATEGY hybrid audit |
| R-DATA-4 | RPO cell = last shipped WAL segment; alert khi ship-gap >N phút (N spec ở master plan) |
| R-DATA-5 | Box-replace drill: ship box mới → restore PG từ WAL+restic → verify count/checksum → Active <24h |

### 5.4 R-ACCT — Accounting integrity qua WAN (HARD REQUIREMENT)

Bối cảnh verified: accounting DB **centralized trên control plane** (`AccountingDbContext` 18 entities, `ACCOUNTING_CONNECTION_STRING` — §16.9/D14 giữ nguyên, KHÔNG shard xuống box). Posting từ box → central accounting qua WG — WAN outage là tình huống thường, không phải edge case. Audit phát hiện các gap sau phải spec trước implement:

| # | Yêu cầu | Evidence/gap |
|---|---|---|
| R-ACCT-1 | **Posting fail-open tại write path:** order tx trên box KHÔNG được fail vì accounting DB unreachable — entry chuyển sang async posting (`EntryPostingStatus=Pending` + bridge retry). | OrderService hiện inject `IAccountingDbContext` optional và post trong cùng request path; WAN down → exception trên đường checkout nếu không bọc `[VF — OrderService.cs:41,92]` |
| R-ACCT-2 | **Retry policy sống được qua WAN outage hàng giờ:** `JournalPostingRetryWorker` hiện `MaxAttempts=5`, poll 60s → đốt hết attempts trong ~5 phút outage → entry kẹt `Failed` vĩnh viễn cho tới reconcile. Phải có: (a) requeue-on-reconnect (reset attempts khi detect link về) HOẶC (b) attempts vô hạn với backoff cap + alert, HOẶC (c) reconcile job bắt "Failed quá hạn" tự requeue. Chọn 1, spec trong task card. | `[VF — JournalPostingRetryWorker.cs:21-24,67-71]` |
| R-ACCT-3 | **Detector "order không bút toán":** job định kỳ trên box (hoặc control plane) đối soát orders hoàn tất chưa có `AccountingEntry`/`EntryPostingStatus` → tạo pending + alert. Đây là lớp phát hiện cuối khi cả retry lẫn reconcile miss. | §16.9 precondition-3 đã nêu — edge bắt buộc hóa |
| R-ACCT-4 | **Gap-free sequence giữ nguyên:** `VoucherSequence` allocator ở accounting DB tập trung; cấp số trong cùng tx ghi chứng từ (§16.2). Khi WAN down: chứng từ mới cần số → **queue local, không cấp số offline** (tránh gap); chứng từ phát sinh local được ghi `IssuedAt` giờ thực tế, `SubmittedAt` khi post được (§16.3). | `[VF — VoucherSequences trong accounting cluster §16.9]` |
| R-ACCT-5 | **HKD máy-tính-tiền offline:** invoice obligation queue nằm LOCAL trên box (`PendingInvoiceQueue` pattern / `OutboxEvent` retry) — submit provider khi WAN về trong thời hạn quy định; phân biệt `IssuedAt`/`SubmittedAt`. | `[VF — PendingInvoiceQueue Domain.cs:4752; OutboxEvent.RoutingKey Domain.cs:4492]` |
| R-ACCT-6 | **Reconcile định kỳ per-cell:** daily job đối chiếu count/sum orders↔entries per cell; mismatch → report admin. Reuse pattern reconciliation §13.4. | — |
| R-ACCT-7 | `AccountingEntry` immutable — mọi sửa sai qua Reversal Entry; replication chỉ copy không transform (§16.6). | Governance hard stop |

### 5.5 R-NATS — Federation

| # | Yêu cầu |
|---|---|
| R-NATS-1 | NATS hub cluster (JetStream) trên control plane; leaf node trên box (VM cell-nats) — buffer khi mất WAN, flush khi có lại |
| R-NATS-2 | TLS + creds + accounts từ box-1: account `CELL` giới hạn subjects `vanan.cloud.*`/`vanan.shoperp.*`; account `CTRL` cho JetStream control-plane — theo §5.1 cell doc. Hiện trạng: NATS 2.10-alpine, port 4222, **không auth/TLS** `[VF — docker-compose.gateway.yml:39-46]` |
| R-NATS-3 | Migration path: bật TLS+auth trên bus hiện tại TRƯỚC (rolling, nhờ reconnect), rồi mới dựng hub/leaf — không gộp 2 thay đổi vào 1 cutover (§5.1 note) |
| R-NATS-4 | Routed subjects `vanan.cloud.*.{shopInstanceId}` giữ nguyên — `OutboxEvent.RoutingKey` bake lúc enqueue `[VF — Domain.cs:4489-4492]`; interest-based delivery xử lý routing tới leaf đích |
| R-NATS-5 | Cell-local events (order.status.changed trong-cell, SignalR fanout) không lên hub — giảm WAN traffic |

### 5.6 R-OPS — Fleet & lifecycle

| # | Yêu cầu |
|---|---|
| R-OPS-1 | `cell-mon` agent: metrics/heartbeat/disk/WAL-gap/backup-age → fleet dashboard; alert box-offline >N phút |
| R-OPS-2 | Remote recovery strategy: mini PC không IPMI → chọn AMT/vPro-capable BOM hoặc ship-replace `[OQ]` |
| R-OPS-3 | Update train: deploy theo batch (max-parallel 1–2), box offline → skip+retry, không block train |
| R-OPS-4 | Scale ceiling: edge tier tới ~vài trăm box; consolidation → regional cell theo §9 Draining khi density đủ (§18.8) |
| R-OPS-5 | Physical: site checklist (điện, UPS, LAN tách mgmt); box bị lấy ≠ mất data (FDE) |
| R-OPS-6 | **Cell factory installer (S5):** bare PC + USB → provisioning hands-off (PVE answer-file + first-boot enrollment); FDE key per-box mới mỗi lần cài — CẤM golden image chứa fleet-shared key; enrollment one-time token không reuse; installer media ZERO secret; target hands-on ≤15 phút, time-to-Active ≤2h — enabler ship-replace RMA + deploy tỉnh xa không cần IT đi cùng |

### 5.7 R-CICD — Pipeline

| # | Yêu cầu |
|---|---|
| R-CICD-1 | `cd-cell.yml` reusable workflow + dynamic matrix từ Cells registry/cells.json — thêm cell = insert row, không sửa workflow (§14.2/D9) |
| R-CICD-2 | Secrets convention `VPS_CELL_{CODE}_*` + `CELL_{CODE}_ENV_BUNDLE` (§14.4); HOST = WG-IP cho edge |
| R-CICD-3 | Migration-first per cell + schema-parity gate (§14.5); rollback per-cell = re-deploy tag cũ |
| R-CICD-4 | Deploy target edge = SSH qua WG tunnel — runner phải route tới WG (self-hosted runner trên control plane hoặc WG-capable) |

### 5.8 R-DOMAIN — Data model (Gate 5 — cần approve)

| # | Yêu cầu |
|---|---|
| R-DOM-1 | `Cell : BaseEntity` (TenantId=Empty, platform entity — pattern `ShopInstance` `[VF — Domain/ShopInstance.cs:40]`): `Code`, `Type` (edge\|regional), `NatsLeafUrl`, `ApiBaseUrl`, `IngressRelayRoute`, `SiteId`/location note, `Status` |
| R-DOM-2 | `Tenant.CellId` (FK, indexed) — home cell của pháp nhân (D12 giữ: CellId = cell của MST) |
| R-DOM-3 | `ShopInstance.CellId` (FK) — instance thuộc cell nào; `Cell` EF config ignore business-key theo Single-Identity Pattern nếu có VO |
| R-DOM-4 | Migration additive: CellId nullable default → backfill cell-0 "national" cho dữ liệu hiện có |

## 6. Offline semantics (contract)

| Tình huống | Staff POS tại site | Buyer remote | Accounting/Metering |
|---|---|---|---|
| Mất WAN box↔CP | ✅ tạo đơn local (GW+PG trên box) — fix gap §9 cell doc | ❌ relay không tới box | entries/usage queue → post khi WAN về |
| Mất điện site | ❌ (UPS mini giảm window) | ❌ | — |
| Relay/CP sập | ✅ staff path local | ❌ | buffered ở leaf |
| Box chết | ❌ tới khi replace | ❌ | restore từ WAL+restic (RPO = last segment) |

## 7. Impact ngược (errata tường minh lên hiện trạng)

| # | Thành phần/quyết định hiện có | Ảnh hưởng | Hành động |
|---|---|---|---|
| I-1 | `JournalPostingRetryWorker` MaxAttempts=5/poll-60s | WAN outage giờ → entries kẹt Failed | R-ACCT-2 — sửa policy hoặc requeue job (task card) |
| I-2 | Order→entry same-request-path | WAN down → checkout fail nếu không bọc | R-ACCT-1 — async posting fail-open |
| I-3 | NATS no auth/TLS trên prod | Edge bắt buộc TLS+accounts → prod bus phải harden TRƯỚC | R-NATS-3 — workstream P0, rolling |
| I-4 | `archive_mode=off` trên prod PG | Edge bắt buộc WAL archive — bật cả prod gateway PG (khớp BACKUP_DR) | R-DATA-2 |
| I-5 | `Cell` entity chưa tồn tại | Domain work — Gate 5, cần PO approve trước implement | R-DOM-1..4 |
| I-6 | `Tenant`/`ShopInstance` chưa có CellId | Migration additive | R-DOM-2/3 |
| I-7 | apiBase resolution KhachLink | `api-{cell}` đổi backend thành relay — contract PWA giữ nguyên; cần verify apiBase resolution động đã có chưa `[OQ]` | R-NET-3 |
| I-8 | `cd-multivps.yml` hardcode job per-VPS | Edge bắt buộc dynamic matrix — thêm cell = sửa YAML là vi phạm plug-in | R-CICD-1 |
| I-9 | §16.7 residency (data plane GCP) | Edge đảo: data plane VN trên box; PII transit relay GCP — accept hoặc relay VN | Open decision D-3 |
| I-10 | §9 cell doc "POS offline chưa chứng minh" | Resolved-by-design cho staff tại site | §6 |
| I-11 | ShopInstance.HealthCheck* fields | Tái dùng cho cell/box health — thêm health cho Cell hoặc reuse | R-OPS-1 |
| I-12 | Deploy runner access | CI phải SSH qua WG — runner placement | R-CICD-4 |

## 8. Acceptance criteria (gates)

- **G0 — Approve:** SRS + master plan được PO duyệt; Gate 5 cho R-DOM; BOM + site pilot chốt.
- **G1 — P0-edge done:** relay + WG chạy; NATS TLS+accounts trên hub; backup repo nhận WAL+restic; accounting posting resilience (R-ACCT-1..3) xong + test; CI deploy tới box lab qua WG.
- **G2 — Pilot done (box-001 Active):** RV 5-layer qua relay; WAN-loss drill PASS (staff tạo đơn offline, flush khi có lại, entry posted, không mất/ghép sai số chứng từ); restore-onto-new-box drill <24h PASS.
- **G3 — Scale:** >5 box → relay HA; >10 box → fleet dashboard đầy đủ; consolidation runbook exercised 1 lần.

## 9. Open decisions (chủ dự án quyết)

| # | Câu hỏi | Trạng thái |
|---|---|---|
| D-1 | BOM box + ai mua/lắp/vận hành tại site (ops owner — R16 audit) | ✅ **CHỐT 2026-12-05** — xem 9.1 |
| D-2 | Site pilot đầu tiên (tỉnh/khu nào, tenants nào, ISP tại site) | ✅ **CHỐT 2026-12-05** — xem 9.1 |
| D-3 | Relay đặt GCP Singapore hay VPS/colo VN (residency nuance I-9, latency buyer) | ⏳ OPEN — quyết sau probe S0-2 |
| D-4 | Remote-recovery: AMT/vPro BOM hay ship-replace | ✅ **CHỐT cho pilot** (vPro — xem 9.1); fleet defer sau pilot data |
| D-5 | Retry policy accounting: chọn (a)/(b)/(c) ở R-ACCT-2 | ✅ **CHỐT 2026-12-05** — periodic requeue (a), đơn giản/deterministic; watchdog chỉ là optimization S4 |

### 9.1. Quyết định đã chốt (2026-12-05)

**D-1a BOM pilot:** 1× business mini PC có vPro/AMT (class Lenovo ThinkCentre M75q / HP EliteDesk 805 Mini / Dell OptiPlex Micro — Ryzen Pro hoặc Intel vPro), 32–64GB RAM, 2×NVMe 1TB mirror + UPS mini ~1.5tr — tổng ~18–20tr/box. Lý do: pilot 1 box ở site xa, remote power-cycle/KVM đáng giá hơn 6–8tr chênh so với consumer N100; đồng thời trả lời luôn D-4 cho pilot. **Fleet BOM KHÔNG chốt bây giờ** — sau pilot có data (số lần treo cần can thiệp vật lý/tháng) mới quyết: box ổn định → fleet consumer-grade + ship-replace; hay treo → fleet vPro. Tránh commit CAPEX fleet sớm.

**D-1b buyer/procurement:** pilot tự mua + tự burn-in theo runbook §18.10-variant-B (P-1..P-10). Fleet procurement (vendor lắp sẵn + ship thẳng site) defer S4.

**D-1c ops-owner:** hybrid — remote ops = owner hiện tại (qua WG/AMT), hands-on = nhân viên tại site theo runbook **"3 việc cơ học"** (rút-cắm điện · bấm nút nguồn · đóng gói ship box) viết bằng tiếng Việt đơn giản kèm ảnh. Design no-local-secrets + ship-replace vốn giả định không cần IT tại site. **Metric gate pilot: ≤2 lần can thiệp vật lý/2 tuần** — vượt ngưỡng = xem lại mô hình trước khi nhân bản.

**D-2 site pilot:** **Vạn An Cafe** (tenant pilot sẵn có — dogfooding, kiểm soát hoàn toàn, order flow thật, feedback loop ngắn). Cohort pilot = 1 tenant thật (Vạn An Cafe) + merchant quen gần đó nếu có + synthetic tenants generate load mô phỏng (không cần đợi kiếm đủ merchant thật). S2 virtual lab đã lo chứng minh kỹ thuật → box vật lý đầu tiên chứng minh **vận hành** (runbook cơ học, điện/internet site thật, staff bán offline). Box-2 đặt ở tỉnh xa sau khi pilot pass để test RMA logistics + WAN xa thật.

## 10. Traceability — seams đã verify trong codebase (2026-12-05)

| Seam | Trạng thái | Evidence |
|---|---|---|
| `IAccountingDbContext` + `AccountingDbContext` (18 entities) | ✅ Có | `3_CoreHub/Infrastructure/AccountingDbContext.cs:24,48` |
| `ACCOUNTING_CONNECTION_STRING` | ✅ Có — ShopERP đã trỏ DB riêng | `5_WebApps/ShopERP/Program.cs:160`, `appsettings.Production.json:13` |
| `EntryPostingStatusEntity` + `JournalPostingRetryWorker` | ✅ Có — Pending/Posted/Skipped/Failed, poll 60s, max 5 attempts | `3_CoreHub/Services/Journal/JournalPostingRetryWorker.cs`, `Infrastructure/Entities/EntryPostingStatusEntity.cs` |
| `PendingInvoiceQueue` | ✅ Có | `1_Shared/Domain.cs:4752` |
| `OutboxEvent.RoutingKey` + `CorrelationId` | ✅ Có (lưu ý: `OutboxMessage` KHÔNG có RoutingKey — đính chính lần nữa so văn bản v1.x) | `1_Shared/Domain.cs:4492,4497` vs `1_Shared/Domain/OutboxMessage.cs` |
| `ShopInstance` platform entity | ✅ Có — chưa có `CellId` | `1_Shared/Domain/ShopInstance.cs` |
| `Cell` entity | ❌ Chưa có — Gate 5 | chỉ trong design doc |
| `Outlet` + `Order.OutletId` | ✅ **ĐÃ implement** (migration `AddOutletAndOrderOutletId` 2026-12-01) — §16.10 prerequisite xong | `1_Shared/Domain.cs:2486,8239` |
| NATS production | ⚠️ no auth/TLS, port 4222 expose | `docker-compose.gateway.yml:39-46` |
| Prod PG `archive_mode` | ⚠️ OFF — phải bật | `GCP_INFRASTRUCTURE_AUDIT.md` §3 |
| Backup `vps-backup.sh` + `acc_backup.sh`→GCS | ✅ Có (2026-12-05) | GCP audit §2/§3 |
| Redis SignalR backplane | ❌ Net-new (cell doc v1.7) — edge 1 instance chưa cần | — |
| apiBase dynamic resolution (PWA) | `Unknown / Not verified` | `[OQ]` |

---

**Quyết định cuối cùng thuộc về chủ dự án Vạn An.** Implement chỉ sau khi SRS + master plan được approve (Gate G0).
