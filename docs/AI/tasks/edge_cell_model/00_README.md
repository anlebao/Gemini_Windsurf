# EDGE-CELL MODEL — Task Index

> **Trạng thái:** ACTIVE — S0 closed (PASSED WITH CARRY-OVERS); S1 ready có execution card riêng.
> **Ngày:** 2026-12-05 · **Policy:** LOCAL-ONLY — commit local, không push.

## Tài liệu nền

- **SRS:** `docs/requirements/SRS_VanAn_EdgeCell_Model_v1.0.md` — requirements R-BOX/NET/DATA/ACCT/NATS/OPS/CICD/DOM + impact ngược I-1..I-12
- **Master plan v2:** `docs/AI/plans/edge-cell-model-master-plan.md` — phases **S0→S5** (simulation-first, thin-slice pilot, TDD — S5 = cell factory installer zero-touch), gates, risks
- **Design addendum:** `docs/design/cell-based-regional-scale.md` §18 (v2.0) + decisions D15–D18
- **Evidence:** `docs/AI/tasks/hybrid_cloud_audit/` + codebase audit 2026-12-05 (SRS §10)

## Task cards

| Card | Phase | Trạng thái |
|---|---|---|
| `task_edge_cell_p0_foundation.md` | S0–S2 (decisions + TDD red → accounting resilience → virtual edge lab) — trước khi mua box | ACTIVE — S0 closed; S1 ready |
| `task_edge_cell_s0_tdd_scaffolding.md` | S0 TDD scaffolding execution card | CLOSED — PASSED WITH CARRY-OVERS 2026-12-05 |
| `task_edge_cell_s1_accounting_resilience.md` | S1 accounting posting resilience execution card | READY — implementation chưa bắt đầu |

## Gate tổng

- **G0:** PO approve SRS + master plan v2 + Gate 5 (R-DOM) → mới được implement bất kỳ item nào.
- **Không commit CAPEX** (mua box/site) cho tới khi Gate S2 pass — drills automated trên virtual lab ≥3 lần.
- Không ship box pilot khi accounting resilience chưa pass WAN-down simulation (Gate S1).
