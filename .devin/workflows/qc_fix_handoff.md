---
description: QC_TEST ↔ FIX_ONLY handoff loop — triage QC findings, fix bounded, re-verify, Go/No-Go
---

# QC ↔ Fix Handoff Workflow

> Handoff protocol giữa `qc_spine_test.md` (QC_TEST) và `Fix_Errors.md` (FIX_ONLY).
> Methodology: `.devin/skills/qc-lead-testing/SKILL.md` — đọc trước khi chạy.
> Kích hoạt khi: đợt QC end-to-end phát sinh findings cần fix, hoặc user yêu cầu "fix bugs từ QC".

## NGUYÊN TẮC NỀN

1. **QC_TEST = đo lường, FIX_ONLY = sửa. Không bao giờ trộn mode.** Mỗi lần chuyển mode phải explicit + re-anchor context.
2. **Finding ≠ bug.** Triage 3 loại trước (skill §6): code bug → fix · guide bug → patch guide ngay trong đợt · design friction → known-issue + workaround.
3. **Gate duy nhất dừng QC giữa chừng:** spine-blocker. Mọi code bug khác ghi ledger, test tiếp.

## FINDINGS LEDGER (bắt buộc mở ngay khi finding đầu tiên xuất hiện)

Format mỗi dòng: `bug-id · seam · severity (P0/P1/P2) · classification · evidence link · status`

Ledger sống trong Test Execution Report (`docs/AI/reports/<flow>-qc-report-<date>.md`) — không tạo file riêng.

## HANDOFF A — Spine-blocker giữa đợt QC

1. Ghi trạng thái đợt: đã test đến case nào, evidence capture đến đâu → suspend QC.
2. Chuyển FIX_ONLY: fix **đúng bug chặn spine**, không đụng gì khác. Giữ nguyên guardrails Fix_Errors: max 3 files/batch, rebuild sau mỗi batch.
3. Hard Stop nếu fix cần đụng Domain/AccountingEntry → escalate user, KHÔNG tự fix.
4. Rebuild pass → **resume QC từ đầu section bị ảnh hưởng** (không chạy lại toàn đợt).

## HANDOFF B — Batch triage sau Phase 6 (kết thúc ma trận)

1. Gom code bugs trong ledger **theo pattern/layer** — nhiều runtime symptom thường cùng 1 root cause.
2. Fix theo thứ tự P0 → P1 → P2, mỗi nhóm 1 batch FIX_ONLY.
3. Mỗi batch → rebuild → **RV re-test chỉ các case bị ảnh hưởng** (positive-data assert, T4 — không tin `200 []`).
4. Update report: dòng FAIL → PASS kèm evidence mới + commit fix. **Giữ nguyên dòng FAIL gốc** (audit trail).

## CLOSURE

- Go/No-Go **chỉ** đánh giá sau khi mọi P0/P1 fix đã RV pass — đối chiếu criteria chốt ở QC Phase 0, không xô lệch.
- Case vừa fix tự động vào regression candidates list.
- **3-Round Rule:** cùng 1 bug fix→verify fail 3 lần → STOP, chuyển root-cause investigation, report user. Cấm trial-and-error tiếp.

## ANTI-PATTERNS (cấm)

- Sửa code ngay khi thấy bug trong QC_TEST mà chưa suspend + chuyển mode
- Tick PASS lại sau fix mà thiếu evidence mới
- Mở rộng phạm vi fix sang refactor/cleanup không liên quan bug trong ledger
- Kết luận GO khi còn P0/P1 chưa RV pass
- Fix nhiều bug không cùng pattern trong 1 batch
