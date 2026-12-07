# TASK CARD: EDGE-CELL PRE-PILOT FOUNDATION (S0–S2) — v2

> Created: 2026-12-05 (edge-cell master plan **v2** — simulation-first, thin-slice pilot)
> Status: **PLANNED — await approval** (G0: SRS + master plan + Gate 5)
> **Blocker cho:** S3 hardware pilot — không mua box, không đụng prod ngoài phạm vi nêu rõ cho tới khi card này pass gates
> **Refs:** master plan v2 `edge-cell-model-master-plan.md` · SRS `SRS_VanAn_EdgeCell_Model_v1.0.md` · cell doc §18

## 1. GOAL & CONTEXT

Chứng minh edge-cell recipe end-to-end **trong virtual lab** (không hardware) + accounting resilience đạt WAN-down matrix bằng TDD — trước khi commit bất kỳ CAPEX nào.

**Đã verify code (audit 2026-12-05):**
- `IAccountingDbContext` + `AccountingDbContext` (18 entities) — `3_CoreHub/Infrastructure/AccountingDbContext.cs`
- `ACCOUNTING_CONNECTION_STRING` — `5_WebApps/ShopERP/Program.cs:160`
- `EntryPostingStatusEntity` + `JournalPostingRetryWorker` — **MaxAttempts=5, poll 60s → kẹt Failed vĩnh viễn sau ~5 phút outage** (gap cả trên GCP hiện tại — fix này là impact ngược TÍCH CỰC) — `3_CoreHub/Services/Journal/JournalPostingRetryWorker.cs:21-24`
- `OutboxEvent.RoutingKey` — `1_Shared/Domain.cs:4492` (`OutboxMessage` KHÔNG có) · `PendingInvoiceQueue` — `Domain.cs:4752`
- `ShopInstance` (platform entity, TenantId=Empty, chưa có CellId) — `1_Shared/Domain/ShopInstance.cs`
- `Outlet` + `Order.OutletId` đã implement 12-01 · `Cell` entity CHƯA có → Gate 5
- NATS prod no auth/TLS — **không cần harden cho pilot** (leaf trong WG đã mã hóa transport — S4 mới TLS proper)
- Prod PG `archive_mode=off` (GCP audit §3)

## 2. WORKFLOW ROUTING

- **Workflow:** `newfeaturebuild.md` (ANALYZE → IMPLEMENT) — Domain changes chỉ sau Gate 5 approval
- **Skills:** `domain-integrity-validation` + `nats-sqlite-deployment-validation` + `outbox-pattern-implementation` + `test-system-upgrade`
- **TDD:** test RED viết trước (S0), implementation theo sau (S1) — không code trước test

## 3. SCOPE — checklists theo phase

### 3.1 S0 — Decisions + TDD scaffolding (KHÔNG production code)

- [x] S0-1 PO chốt decisions — D-1/D-2/D-4/D-5 đã chốt 2026-12-05 (SRS §9.1); **D-6/Gate 5 đã chốt 2026-12-05** — D-3 quyết sau probe, không block S0/S1
- [ ] S0-2 Latency probe (~2h): WG tunnel internet VN → GCP Singapore, đo RTT/loss/jitter giờ cao điểm → data cho D-3 — **CARRY-OVER pre-S2, không block S1**
- [x] S0-3 **Test RED/scaffolding**: WAN-down matrix T1–T6 trong `6_Tests/VanAn.Integration.Tests/EdgeCell/` — commit local `9effb280`; T1/T3/T4/T5/T6 RED local đúng, T2 runtime carry-over. PO waived CI artifact 2026-12-05
- [x] S0-4 Gate 5 approved 2026-12-05: `Cell` + `Tenant.CellId` + `ShopInstance.CellId` nullable additive-only **và** invoice additive `PendingInvoiceQueue.IssuedAt`/`SubmittedAt` cho T4

**Gate S0:** ✅ PASSED WITH CARRY-OVERS 2026-12-05 — decisions signed + local RED evidence accepted by PO; CI artifact waived; T2 runtime + latency probe carried forward.

### 3.2 S1 — Accounting posting resilience (TDD — zero infra dependency)

- [ ] S1-1 Posting fail-open: accounting unreachable → `EntryPostingStatus(Pending)`, order vẫn thành công → **T1 green**
- [ ] S1-2 Periodic requeue job: cứ X phút requeue `Failed`→`Pending` (attempts <20; ≥20 = poison → stay Failed + alert) — KHÔNG làm connectivity-watchdog → **T2 green**
- [ ] S1-3 Detector "order không bút toán" → enqueue Pending + alert → **T5 green**
- [ ] S1-4 Invoice obligation offline: queue local; `IssuedAt`/`SubmittedAt` tách; submit đúng thứ tự → **T4 green**
- [ ] S1-5 Voucher sequence offline: KHÔNG cấp số khi unreachable — queue; reconnect → cấp số trong cùng tx ghi CT, gap-free → **T3 green**
- [ ] S1-6 Reconcile daily per-cell: orders↔entries count/sum + sequence gap audit → **T6 green**

**Gate S1:** WAN-down matrix green (partition 2h giả lập); guard-check + build + Core.Tests pass.

### 3.3 S2 — Virtual edge lab (KHÔNG hardware — song song S1)

- [ ] S2-1 WG hub control plane + subnet `10.99.x.0/24` (không overlap `10.148.0.0/20`)
- [ ] S2-2 Relay: `api-labcell.*` → WG IP virtual box; TLS terminate + health qua tunnel
- [ ] S2-3 Virtual box: 1 GCP e2-small cài đúng stack cell (compose như physical box sẽ chạy)
- [ ] S2-4 WAL archive + restic → backup repo immutable (đồng thời bật `archive_mode` prod PG — impact ngược I-4)
- [ ] S2-5 **Automated WAN-loss drill**: script kill tunnel → order local → heal → assert orders intact + entries posted + sequence gap-free (script verify, lặp được ≥3 lần)
- [ ] S2-6 **Automated restore drill**: destroy PG data → restore WAL+restic → count/checksum assert
- [ ] S2-7 `cd-cell.yml` skeleton dynamic-matrix từ cells.json + deploy qua WG
- [ ] S2-8 NATS leaf → hub qua WG (không TLS — leaf-only auth trên hub mới; **bus hiện tại không đụng**); buffer test khi ngắt link

**Gate S2:** drills automated pass ≥3 lần; deploy qua pipeline; latency relay+WG ghi nhận bằng số.

### 3.4 Domain (trong S1/S2 — sau Gate 5 approve)

- [ ] `Cell : BaseEntity` (TenantId=Empty — pattern `ShopInstance`): `Code`, `Type`(edge|regional), `NatsLeafUrl`, `ApiBaseUrl`, `IngressRelayRoute`, `SiteId`, `Status`
- [ ] `Tenant.CellId` + `ShopInstance.CellId` nullable FK + index + backfill `cell-0 "national"` — **additive-only, expand-only migration**
- [ ] `CELL_ID` env bootstrap → connstring/leaf URL resolve (same image, khác env)

## 4. TDD TEST MATRIX (red ở S0 — green ở S1)

| # | Test | Kỳ vọng |
|---|---|---|
| T1 | Order completed khi accounting unreachable | Order OK; `EntryPostingStatus=Pending` |
| T2 | Partition 2h → heal | 100% entries Posted; 0 kẹt Failed |
| T3 | Cấp số CT khi offline | Không cấp; reconnect → gap-free, cấp số cùng tx ghi CT |
| T4 | Invoice obligation offline | `IssuedAt` thực tế; `SubmittedAt` khi post; đúng thứ tự |
| T5 | Detector job | Divergence fixture bị phát hiện + requeue + alert |
| T6 | Reconcile daily | count/sum match; mismatch → report |

## 5. IMPACT NGƯỢC — đụng prod hiện tại, liệt kê tường minh

| Item | Việc | Impact | Phase |
|---|---|---|---|
| I-4 | `archive_mode=on` + WAL archive prod PG | Config PG + restart nhẹ — làm trong window bảo trì | S2-4 |
| I-6 | CellId backfill cell-0 | Migration additive — zero downtime | Domain |
| I-1/I-2 | Retry policy + fail-open write path accounting | Code change write path — **mitigate bằng TDD matrix** | S1 |
| I-3 (NATS TLS prod bus) | **LOẠI khỏi pilot** — leaf trong WG đã encrypted; TLS proper ở S4 | ZERO prod impact cho pilot | — |
| I-8/I-12 | `cd-cell.yml` skeleton + runner WG | Additive pipeline mới — không sửa `cd-multivps.yml` hiện hành | S2-7 |

## 6. CONSTRAINTS — không được phá

- AccountingEntry immutable — resilience chỉ quanh `EntryPostingStatus` infra entity
- Accounting DB GIỮ centralized — cấm shard xuống box
- **Không cấp số chứng từ offline** — queue là câu trả lời duy nhất
- Migration additive/expand-only — không đổi semantics cột hiện có
- Federation-lite là **pilot limitation documented** — không âm thầm thành spec (loyalty roaming replication → S4-4)
- Không mua hardware / không commit CAPEX cho tới khi Gate S2 pass

## 7. DoD

- [ ] Gate S0 + S1 + S2 pass đủ, có evidence
- [ ] WAN-down matrix T1–T6 green trong CI
- [ ] WAN-loss drill + restore drill automated pass ≥3 lần trên virtual lab
- [ ] guard-check + build + Core.Tests pass
- [ ] Master plan tick; SRS §10 traceability refresh nếu code đổi
- [ ] ZERO thay đổi production ngoài danh sách I-table đã approve

## 8. DECISIONS STATUS

| # | Câu hỏi | Trạng thái |
|---|---|---|
| D-1 | BOM + buyer + ops-owner | ✅ CHỐT 2026-12-05 (SRS §9.1): pilot = 1× business mini PC vPro ~18tr + UPS ~1.5tr, tự mua/burn-in; ops = hybrid remote-owner + site-staff runbook "3 việc cơ học"; fleet BOM defer sau pilot data |
| D-2 | Site pilot | ✅ CHỐT: **Vạn An Cafe** — cohort 1 thật + merchant quen + synthetic load; box-2 tỉnh xa sau pilot |
| D-3 | Relay placement | ⏳ OPEN — quyết SAU probe S0-2 |
| D-4 | Remote-recovery | ✅ CHỐT cho pilot (vPro/AMT — theo BOM D-1); fleet defer |
| D-5 | Retry policy | ✅ CHỐT: **periodic requeue** (S1-2); connectivity-watchdog chỉ là optimization S4 |
| D-6 | Gate 5 approve R-DOM additive | ✅ CHỐT 2026-12-05: approve `Cell` + nullable `Tenant.CellId`/`ShopInstance.CellId` + invoice additive `PendingInvoiceQueue.IssuedAt`/`SubmittedAt`; vẫn cấm sửa AccountingEntry immutability và cấm destructive migration |

**Block start:** không còn blocker cho S1. D-3 không block S0/S1 — probe latency chạy pre-S2; chỉ block chốt relay architecture ở S2.
