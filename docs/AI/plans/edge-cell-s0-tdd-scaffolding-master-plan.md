# EDGE-CELL S0 — TDD SCAFFOLDING EXECUTION MASTER PLAN v1

> **Status:** ACTIVE — IMPLEMENT (approved by PO: "duyệt, go S0")
> **Created:** 2026-12-05 session continuation
> **Parent refs:** `edge-cell-model-master-plan.md` v2 · `task_edge_cell_p0_foundation.md` · SRS `SRS_VanAn_EdgeCell_Model_v1.0.md`
> **Policy:** LOCAL-ONLY documentation — commit local only nếu cần, không push docs.
> **Purpose:** execution contract riêng cho S0-3/S0-4 để đối chiếu 100% yêu cầu, tránh sót test hoặc scope creep.

## 1. Objective của S0 implementation slice

Tạo test suite **compile-clean nhưng runtime-RED** cho WAN-down accounting resilience matrix T1–T6, chạy trong CI trên branch `feature/edge*`, đồng thời giữ nguyên mọi ràng buộc Domain/Gate 5.

**Kết quả mong đợi của slice này:**
- Test project build được.
- Mọi test T1–T6 đều chạy và fail vì **behavior/component chưa tồn tại**, không fail vì compile error hoặc infra error.
- CI job chạy được suite `Category=EdgeCellWanDown` và upload evidence TRX.
- Không có production code mới, không Domain change, không migration.

## 2. Scope / Non-goals

### In scope
1. Test harness WAN partition bằng Testcontainers PostgreSQL + Toxiproxy/network control.
2. Test category `EdgeCellWanDown`.
3. Runtime-RED tests T1–T6 theo matrix.
4. CI wiring trong `.github/workflows/ci-edge.yml`.
5. Evidence local/CI + report Gate S0/D-6.

### Explicitly out of scope
- Không implement S1 production behavior.
- Không sửa `1_Shared/Domain.cs`, không `Cell`, không `Tenant.CellId`, không `ShopInstance.CellId` cho tới khi D-6/Gate 5 approved.
- Không migration.
- Không Playwright.
- Không mua hardware, không probe thật S0-2 (ops/manual task).
- Không push nếu chưa xác nhận riêng.

## 3. Requirement traceability matrix — không sót yêu cầu

| Req | Hành vi cuối cùng cần chứng minh ở S1 | Dạng test RED ở S0 | Correct-red failure hiện tại |
|---|---|---|---|
| T1 | Order completed khi accounting unreachable; order vẫn OK; có durable posting intent/logical `Pending` để replay | Behavioral fault-injection/WAN test quanh `OrderService.ConfirmPaymentAsync` + local durable outbox probe | Order vẫn Paid nhưng không có durable `AccountingPostingRequested`/posting intent nào |
| T2 | Partition 2h giả lập → heal → 100% entries Posted; 0 kẹt Failed | Behavioral PG+toxiproxy compressed-time fixture: entry `Failed`, attempts=5, stale 2h; chạy recovery batch hiện hữu | Entry vẫn `Failed` vì `MaxAttempts=5`, không periodic requeue |
| T3 | Không cấp số chứng từ offline; queue; reconnect → cấp số trong cùng tx ghi chứng từ, gap-free | Behavioral/contract test: numbering/write path unreachable; assert no offline number + durable voucher queue intent; reconnect processor contract chưa có thì red rõ | Phiếu hoặc throw theo central write, hoặc lưu `VoucherNumber=null` không có durable queue/reconnect contract |
| T4 | Invoice obligation offline: `IssuedAt` thực tế, `SubmittedAt` khi post, đúng thứ tự | Contract probe + queue behavior scaffold: assert `IssuedAt`/`SubmittedAt` và processor/ordering seam tồn tại | `PendingInvoiceQueue` chưa có `IssuedAt`/`SubmittedAt`; processor còn stub |
| T5 | Detector phát hiện order không bút toán → requeue + alert | Divergence fixture + contract probe cho detector/requeue/alert seam | Không có detector job hoặc seam production nào để invoke |
| T6 | Reconcile daily per-cell: count/sum orders↔entries match; mismatch → report | Contract probe cho per-cell scope + reconcile runner/report; expose D-6 blocker | Không có `CellId` mapping và không có per-cell daily reconcile runner |

**Ghi chú kiến trúc quan trọng cho T1:** accounting DB là centralized; khi WAN down không thể ghi trực tiếp `EntryPostingStatus` central. Vì vậy S0 test phải diễn giải `Pending` ban đầu là **logical pending intent durable ở local outbox/queue**; khi reconnect, intent mới được materialize thành entry/status central. Đây là interpretation của test, không phải production change ở S0.

**Ghi chú T4–T6:** vì production seam chưa tồn tại, S0 dùng contract probes để đỏ đúng chỗ. Khi S1 implement seam, các probes phải được nâng cấp ngay thành behavioral assertions trước khi claim green.

## 4. File-level implementation plan

### Documentation/control files
1. `docs/AI/plans/edge-cell-s0-tdd-scaffolding-master-plan.md` — file này.
2. `docs/AI/tasks/edge_cell_model/task_edge_cell_s0_tdd_scaffolding.md` — checklist đối chiếu/evidence.

### Test files planned
3. `6_Tests/VanAn.Integration.Tests/EdgeCell/EdgeCellAccountingWanFixture.cs` — Testcontainers PostgreSQL + Toxiproxy helpers, connection strings, schema setup, SQLite local outbox helper nếu cần.
4. `6_Tests/VanAn.Integration.Tests/EdgeCell/EdgeCellWanDownCollection.cs` — xUnit collection fixture + category constants/contracts.
5. `6_Tests/VanAn.Integration.Tests/EdgeCell/OrderPostingFailOpenTests.cs` — T1 deterministic fail-open/fault-injection, chạy không cần Docker.
6. `6_Tests/VanAn.Integration.Tests/EdgeCell/OrderPostingWanDownTests.cs` — T2 partition/heal với PostgreSQL + Toxiproxy thật.
7. `6_Tests/VanAn.Integration.Tests/EdgeCell/VoucherWanDownTests.cs` — T3 deterministic fault-injection, chạy không cần Docker.
8. `6_Tests/VanAn.Integration.Tests/EdgeCell/InvoiceObligationWanDownTests.cs` — T4 deterministic contract probe, chạy không cần Docker.
9. `6_Tests/VanAn.Integration.Tests/EdgeCell/DetectionAndReconcileWanDownTests.cs` — T5 + T6 deterministic contract probes, chạy không cần Docker.

### Project/CI modifications
10. `6_Tests/VanAn.Integration.Tests/VanAn.Integration.Tests.csproj` — thêm package Testcontainers PostgreSQL module nếu cần.
11. `.github/workflows/ci-edge.yml` — thêm job EdgeCell WAN-down red suite + TRX artifact.

Tổng implementation surface: 9 code/config files + 2 docs. Không quá scope.

## 5. CI wiring contract

Thêm job trong `ci-edge.yml`:

- Trigger đã có sẵn trên branch `feature/edge*`.
- Runner `ubuntu-latest` có Docker → Testcontainers hoạt động.
- Command dự kiến:

```bash
dotnet test 6_Tests/VanAn.Integration.Tests/VanAn.Integration.Tests.csproj \
  --configuration Release \
  --filter "Category=EdgeCellWanDown" \
  --logger "trx;LogFileName=edge-cell-wan-down.trx" \
  --results-directory TestResults/EdgeCellWanDown
```

- Upload artifact TRX cả khi test fail.
- Không làm fail các job khác ngoài cơ chế workflow thông thường; kết quả đỏ của suite là evidence TDD, không phải infra failure.

## 6. Validation protocol

1. `dotnet build VanAn.sln` hoặc target test project build trước để bắt compile errors.
2. `dotnet test 6_Tests/VanAn.Integration.Tests/VanAn.Integration.Tests.csproj --filter "Category=EdgeCellWanDown"` local:
   - Docker-dependent tests có thể không chạy được vì Docker Desktop local đang offline.
   - Nếu Docker offline, phải chứng minh bằng build + static review + đánh dấu CI-required; không được giả vờ pass.
3. Nếu chạy được, xác nhận failure messages đúng Correct-red column ở §3.
4. Chạy `guard-check.ps1` theo governance nếu khả dụng.
5. Không push trừ khi xác nhận; nếu push branch code để lấy CI evidence, docs LOCAL-ONLY không được đưa vào commit push.

## 7. DoD riêng của slice S0 scaffolding

- [ ] Traceability T1–T6 có đủ test method tương ứng, không thiếu dòng nào.
- [ ] Mỗi test có trait `[Trait("Category", "EdgeCellWanDown")]`.
- [ ] Fixture không hardcode credential production; chỉ dùng disposable container credentials.
- [ ] Test fail vì missing behavior/contract, không fail vì compile/infra error.
- [ ] T2 dùng compressed-time fixture, không sleep 2h thật.
- [ ] T3 assert rõ không cấp số offline; không chấp nhận numbering local.
- [ ] T4 assert rõ tách `IssuedAt`/`SubmittedAt` và ordering contract.
- [ ] T5 assert rõ detector phải requeue + alert.
- [ ] T6 assert rõ per-cell scope + mismatch report; expose D-6 blocker.
- [ ] CI job có trong `ci-edge.yml` và upload TRX artifact.
- [ ] Không sửa Domain/production/migration.
- [ ] Report cuối nêu rõ phần nào verify local, phần nào cần CI do Docker Desktop offline.

## 8. Evidence table cần điền khi xong

| Evidence | Kết quả | Ghi chú |
|---|---|---|
| Branch | `feature/edge-cell-s0` | local/CI branch |
| Build test project | PASS Debug, 0 errors | `dotnet build ... -p:BuildProjectReferences=false -p:UseSharedCompilation=false -nr:false` |
| T1 runtime result | RED đúng local | missing durable posting intent; order vẫn Paid |
| T2 runtime result | CI-required | Docker Desktop local offline; test chưa chạy local |
| T3 runtime result | RED đúng local | missing voucher queue intent + reconnect processor contract |
| T4 runtime result | RED đúng local | missing `IssuedAt`/`SubmittedAt` + processor contract |
| T5 runtime result | RED đúng local | missing `IAccountingDivergenceDetector` |
| T6 runtime result | RED đúng local | missing CellId mapping + per-cell reconcile/report contracts |
| CI job wired | DONE | job `edge-cell-wan-down-tests` + TRX artifact |
| CI run/artifact | WAIVED by PO 2026-12-05 | local RED accepted; không cần push để close S0 |
| Gate 5/D-6 ask | APPROVED 2026-12-05 | full additive package: Cell/CellId + invoice IssuedAt/SubmittedAt |


## Closure decision — 2026-12-05

S0 closed as **PASSED WITH CARRY-OVERS**. Carry-overs: T2 runtime verification vào S1/S2 WAN drill; latency probe vào pre-S2 để chốt D-3. CI artifact waived; local RED accepted.
