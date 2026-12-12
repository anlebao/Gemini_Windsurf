---
description: "Mandatory session context loading for ShopERP/VanAn project"
trigger: always_on
---

# LIGHTWEIGHT CONTEXT LOADING (LAZY-LOADING)

At the START of every session, you MUST ONLY read:
1. `docs/AI/project_state.md` (To synchronize the current objective & next actions)
2. `.devin/rules/governance.md` (To align with core constraints)

CRITICAL RULES:
- DO NOT read `docs/knowledge-base/00-core/PROJECT_CONTEXT.md` or any architectural knowledge-base files by default for micro-tasks, system configuration changes, environment updates, or bug-fixing batches.
- `PROJECT_CONTEXT.md` is strictly LAZY-LOADED. Only read it when explicitly triggered by the user or during Phase 1-3 of a major Feature Build (`newfeaturebuild.md`).
```
Context Loaded
- Current Objective: <from project_state.md section 2>
- Active Mode: ANALYZE | IMPLEMENT | FIX_ONLY | REVIEW_ONLY
- Current Branch: <git branch>
- Next Actions: <from project_state.md section 4>
```

## EXCEPTIONS (skip loading)
- Trivial read-only questions (single file read, grep, "what does X do")
- User explicitly says "skip context"
- Pure documentation/CLI lookups unrelated to the codebase

## UPDATING STATE
When the user says "update state" / "save progress", or when a milestone/objective is completed, update `docs/AI/project_state.md`:
- Section 2 (Current Objective): update status; move finished objective into history
- Section 3 (Current Status): add completed items
- Section 4 (Next Actions): remove done, add new
- Section 11 (Maintenance Log): update Last Updated + current branch

Follow the Maintenance Rules in Section 0 of project_state.md (no duplicate sections, no contradictions, verify paths/branches against the real repo).

## FULL GOVERNANCE
The complete VanAn governance (Domain rules, workflow modes, UI Platform, hard stops) is in `.devin/rules/governance.md` and is always-on.

## SUBSYSTEM RULES (lazy-load on demand)
- **Test & CI Discipline:** `.devin/rules/test-ci-discipline.md` — read BEFORE writing tests, touching CI workflows, running RV, or authoring task cards. T1 suite→CI same commit · T2 `[Inject]`→base-class mock · T3 flake≥2=bug · T4 RV positive-data assert · T5 format→consumers checklist.
- **Capability Map (anti-duplication):** `docs/capability-map.md` — "feature → owner file" index. Tra trước khi viết service/component/search/matcher mới trong ANALYZE; thêm 1 dòng khi feature mới được merge. Enforced thêm bởi `AntiDuplicationTests` (Architecture.Tests).
- **Metering "Phí nền tảng":** `.devin/rules/metering.md` — read BEFORE any task touching `8_Metering/`, `MeteringApiClient`, `IMeteringClient`, `/v1/wallets`, `/v1/topups`, rate-cards, deny gate, wallet banner, or VietQR top-up. Contains API contract, append-only semantics, SQLite decimal pitfalls, caller secrets handling.