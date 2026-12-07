# TASK CARD: EDGE-CELL S0 — TDD SCAFFOLDING EXECUTION CARD v1

> **Status:** CLOSED — PASSED WITH CARRY-OVERS 2026-12-05
> **Parent:** `task_edge_cell_p0_foundation.md` §3.1 S0-3/S0-4
> **Execution plan:** `docs/AI/plans/edge-cell-s0-tdd-scaffolding-master-plan.md`
> **Branch:** `feature/edge-cell-s0`
> **Policy:** LOCAL-ONLY documentation — không push docs trừ khi PO đổi policy.
> **Hard scope:** test RED scaffolding + CI wiring only. KHÔNG production code, KHÔNG Domain, KHÔNG migration.

## 1. Objective

Hoàn thành S0-3: WAN-down matrix T1–T6 thành test suite compile-clean/runtime-RED, category `EdgeCellWanDown`, wired vào `ci-edge.yml`; đồng thời chuẩn bị evidence cho Gate S0 và câu hỏi Gate 5/D-6.

## 2. Non-negotiable constraints

- [x] Không sửa `1_Shared/Domain.cs`.
- [x] Không sửa production code trong `2_Gateway/`, `3_CoreHub/`, `5_WebApps/`.
- [x] Không migration/schema change.
- [x] Không thêm `Cell`, `Tenant.CellId`, `ShopInstance.CellId` — chỉ đưa vào report D-6.
- [x] Không Playwright.
- [x] Không commit/push các file lạ ngoài scope (`6_Testing/e2e-tests/customer-arrival-v6*.spec.ts`, `Tempvanan-edge-lab.tar`, file `nul`, docs local-only nếu push code).
- [x] Không dùng credentials thật; container credentials disposable only.

## 3. Implementation checklist theo file

### 3.1 Documentation/control
- [x] `docs/AI/plans/edge-cell-s0-tdd-scaffolding-master-plan.md` — execution contract + traceability.
- [x] `docs/AI/tasks/edge_cell_model/task_edge_cell_s0_tdd_scaffolding.md` — task card này.

### 3.2 Test harness
- [x] `6_Tests/VanAn.Integration.Tests/EdgeCell/EdgeCellAccountingWanFixture.cs`
  - [x] Testcontainers network riêng cho test suite.
  - [x] PostgreSQL container disposable.
  - [x] Toxiproxy container disposable.
  - [x] Helper `SetAccountingReachableAsync(bool)`.
  - [x] Helper tạo `AccountingDbContext` qua proxy connection.
  - [x] Helper schema setup (`EnsureCreatedAsync` hoặc equivalent cho test DB).
  - [x] Helper local SQLite business/outbox context nếu cần cho durable intent probes.
  - [x] Dispose đúng thứ tự, không leak containers.

### 3.3 xUnit collection/contracts
- [x] `6_Tests/VanAn.Integration.Tests/EdgeCell/EdgeCellWanDownCollection.cs`
  - [x] Collection definition dùng fixture chung.
  - [x] Category constant `EdgeCellWanDown`.
  - [x] Contract event/type names được ghi rõ là S0 proposed contract, không phải production implementation.

### 3.4 T1/T2 tests — `OrderPostingFailOpenTests.cs` + `OrderPostingWanDownTests.cs`
- [x] T1 method: `T1_OrderCompletedWhenAccountingUnreachable_QueuesDurablePendingPostingIntent`
  - [x] Arrange order chưa Paid + repositories cần thiết.
  - [x] Accounting write path unreachable qua proxy/fault injection.
  - [x] Act `ConfirmPaymentAsync`.
  - [x] Assert order vẫn Paid.
  - [x] Assert durable posting intent/logical Pending tồn tại.
  - [x] Correct-red hiện tại: không có intent.
- [x] T2 method: `T2_PartitionTwoHoursThenHeal_EventuallyPostsAllEntriesWithoutPermanentFailed`
  - [x] Seed accounting entry + `EntryPostingStatus=Failed`, attempts=5.
  - [x] Backdate stale ≥2h bằng compressed-time fixture; không sleep thật.
  - [x] Toggle proxy down/up để mô phỏng partition/heal.
  - [x] Chạy recovery batch hiện hữu qua worker/harness.
  - [x] Assert cuối cùng status Posted và không còn Failed stuck.
  - [x] Correct-red hiện tại: vẫn Failed vì `MaxAttempts=5`, không periodic requeue.

### 3.5 T3/T4 tests — `VoucherWanDownTests.cs` + `InvoiceObligationWanDownTests.cs`
- [x] T3 method: `T3_VoucherNumberingOffline_IsNotAllocatedLocally_AndRequiresDurableGapFreeReconnectQueue`
  - [x] Voucher numbering/write path unreachable.
  - [x] Assert không cấp số offline.
  - [x] Assert durable voucher queue intent/reconnect processor contract tồn tại.
  - [x] Assert reconnect expectation được encode: allocation cùng tx ghi chứng từ + gap-free.
  - [x] Correct-red hiện tại: không có durable queue/reconnect contract.
- [x] T4 method: `T4_InvoiceObligationOffline_RequiresIssuedAtSubmittedAtSplitAndOrderedSubmission`
  - [x] Assert `IssuedAt`/`SubmittedAt` contract tồn tại trên invoice obligation model.
  - [x] Assert processor/ordering seam tồn tại.
  - [x] Correct-red hiện tại: fields chưa có, processor stub.

### 3.6 T5/T6 tests — `DetectionAndReconcileWanDownTests.cs`
- [x] T5 method: `T5_DetectorJob_FindsOrderWithoutAccountingEntry_RequeuesAndAlerts`
  - [x] Seed/fixture divergence order-without-entry hoặc arrange fixture descriptor.
  - [x] Assert detector production seam tồn tại và có thể invoke.
  - [x] Assert expected outputs: requeue + alert.
  - [x] Correct-red hiện tại: detector seam absent.
- [x] T6 method: `T6_PerCellDailyReconcile_ComparesOrderAndEntryCountSum_AndReportsMismatch`
  - [x] Assert per-cell mapping contract (`CellId` hoặc approved equivalent) tồn tại.
  - [x] Assert per-cell reconcile runner/report seam tồn tại.
  - [x] Assert mismatch report contract.
  - [x] Correct-red hiện tại: no cell mapping + no per-cell reconcile runner; expose D-6 blocker.

## 4. Project/CI checklist

- [x] `VanAn.Integration.Tests.csproj` có package cần thiết cho PostgreSQL Testcontainers (version centralized nếu repo dùng `Directory.Packages.props`).
- [x] `.github/workflows/ci-edge.yml` có job EdgeCell WAN-down:
  - [x] runs-on `ubuntu-latest`.
  - [x] build/restore đủ.
  - [x] command filter `Category=EdgeCellWanDown`.
  - [x] TRX results directory riêng.
  - [x] upload artifact `if: always()`.
- [x] Không thay đổi jobs hiện hữu ngoài thêm job mới.

## 5. Validation checklist

- [x] `dotnet build VanAn.sln --no-restore` PASS, 0 errors (sau `dotnet restore VanAn.sln`).
- [x] Deterministic subset chạy được; T2 chưa verify local vì Docker Desktop offline (`dockerDesktopLinuxEngine` missing).
- [x] T1/T3/T4/T5/T6 RED đúng missing behavior/contract; T2 CI-required.
- [x] Build pass + T2 CI-required note rõ ràng.
- [x] `guard-check.ps1` PASS — all checks passed; warning count pre-existing high nhưng 0 critical.
- [x] Commit `9effb280` chỉ gồm test scaffolding + csproj + ci-edge.yml; unrelated untracked files không stage.

## 6. Evidence matrix — điền sau implementation

| Req | Test method | Expected RED reason | Actual local result | Actual CI result | Status |
|---|---|---|---|---|---|
| T1 | `T1_OrderCompletedWhenAccountingUnreachable_QueuesDurablePendingPostingIntent` | missing durable posting intent | RED đúng: `postingIntent` null — order vẫn Paid | pending CI | local-verified RED |
| T2 | `T2_PartitionTwoHoursThenHeal_EventuallyPostsAllEntriesWithoutPermanentFailed` | Failed terminal after attempts=5/no periodic requeue | chưa chạy local — Docker daemon offline; production gap verified by code inspection (`MaxAttempts=5`, no periodic requeue) | waived by PO 2026-12-05 — local RED sufficient, no CI artifact required | carry-over runtime verification to S1/S2 WAN drill |
| T3 | `T3_VoucherNumberingOffline_IsNotAllocatedLocally_AndRequiresDurableGapFreeReconnectQueue` | missing durable voucher queue/reconnect tx contract | RED đúng: thiếu queue intent + `IVoucherNumberingQueueProcessor` | pending CI | local-verified RED |
| T4 | `T4_InvoiceObligationOffline_RequiresIssuedAtSubmittedAtSplitAndOrderedSubmission` | missing timestamp split/processor ordering seam | RED đúng: thiếu `IssuedAt`/`SubmittedAt` + processor contract | pending CI | local-verified RED |
| T5 | `T5_DetectorJob_FindsOrderWithoutAccountingEntry_RequeuesAndAlerts` | detector seam absent | RED đúng: thiếu `IAccountingDivergenceDetector` | pending CI | local-verified RED |
| T6 | `T6_PerCellDailyReconcile_ComparesOrderAndEntryCountSum_AndReportsMismatch` | no cell mapping/per-cell reconcile seam | RED đúng: thiếu `Tenant.CellId`/`ShopInstance.CellId` + reconcile/report contracts | pending CI | local-verified RED |

## 7. Final report requirements

Cuối phase phải báo rõ:
1. File đã tạo/sửa.
2. Build/test commands + kết quả.
3. T1–T6 red evidence hoặc lý do không verify local.
4. Trạng thái Gate S0: decisions signed? suite red in CI?
5. Câu hỏi D-6/Gate 5: approve hay không approve gói tối thiểu `Cell` + nullable `Tenant.CellId`/`ShopInstance.CellId` additive-only.
6. Câu hỏi push branch code để lấy CI evidence, vì docs là LOCAL-ONLY.


## 8. Closure decision — 2026-12-05

**S0 closed as PASSED WITH CARRY-OVERS** theo PO approval:

- D-6/Gate 5 approved cho full additive package:
  - `Cell` + nullable `Tenant.CellId` + nullable `ShopInstance.CellId`.
  - `PendingInvoiceQueue.IssuedAt` + nullable `PendingInvoiceQueue.SubmittedAt`.
- CI RED artifact không còn là điều kiện close S0; PO xác nhận local RED evidence là đủ cho scaffolding.
- T2 runtime verification chưa chạy do Docker Desktop local offline; carry-over vào S1/S2 WAN drill. Production gap đã được xác nhận bằng code inspection (`JournalPostingRetryWorker.MaxAttempts=5`, không periodic requeue).
- S0-2 latency probe chưa chạy; carry-over thành pre-S2 infra probe để chốt D-3 relay placement. Không block S1.
- Code scaffolding commit: `9effb280` trên `feature/edge-cell-s0`.
