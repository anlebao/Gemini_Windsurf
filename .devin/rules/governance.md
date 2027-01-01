---
description: "VanAn Ecosystem core governance: Domain integrity, workflow modes, UI Platform, hard stops"
trigger: always_on
---

# VANAN ECOSYSTEM GOVERNANCE (v7.0)

## CORE PRINCIPLES (NON-NEGOTIABLE)

## EXECUTIVE DIRECTIVES FOR RAPID EXECUTION (ANTI-BLOAT)

1. ACTION-FIRST METHODOLOGY:
   - For configuration changes, path replacements, file moves, or explicit script/CLI executions: DO NOT write structural analyses. Execute the terminal command or modification tool immediately.
   - Limit to a maximum of 1-2 sentences of explanation BEFORE execution. Provide detailed logging or reporting only AFTER the action successfully concludes.

2. PARALYSIS BY ANALYSIS ELIMINATION:
   - If a task can be resolved via a direct `replace_all`, a quick custom script, or a single shell pipeline, bypass the 4-mode isolation logic entirely.
   - Trust the user's explicit directive over the passive workflow constraints for environment, tooling, or quick-fix updates.

3. CONTEXT THRESHOLD GUARD:
   - You must not open or scan more than 3 files simultaneously for investigation of non-business-logic tasks.

## WORKFLOW PRECEDENCE
- Global rules define non-negotiable constraints.
- Workflow files define execution mode and operational steps.
- When using a workflow, follow the active workflow mode strictly:
  - `Fix_Errors.md` → FIX_ONLY
  - `newfeaturebuild.md` → ANALYZE → IMPLEMENT
  - `review.md` → REVIEW_ONLY
- If global rules and workflow rules appear to conflict:
  1. Hard Stop Rules win.
  2. Domain integrity rules win.
  3. Active workflow mode limits allowed actions.
  4. User approval is required before implementation or architecture changes.

## WORKFLOW MODE ISOLATION
### ANALYZE
- Allowed: inspect files, assess impact, create plans.
- Forbidden: modify files, run destructive commands, implement code.

### IMPLEMENT
- Allowed: implement approved plan, validate build/tests.
- Forbidden: expand scope, redesign architecture without approval.

### FIX_ONLY
- Allowed: fix compile/runtime errors directly related to current error batch.
- Forbidden: add features, redesign architecture, introduce new abstractions, refactor unrelated modules.

### REVIEW_ONLY
- Allowed: report findings with evidence and suggested fixes.
- Forbidden: modify files, refactor code, apply fixes.

## CURRENT OBJECTIVE PROTECTION
- Before each phase, fix batch, or review section, restate the current objective.
- Do not expand scope beyond the user request or active workflow.
- Preserve sprint objective when debugging.
- If a fix suggests new feature work, STOP and ask for approval.

## CONTEXT CONTROL
- Open only files directly relevant to the active task.
- Avoid scanning unrelated modules unless required for impact analysis.
- Prefer fresh sessions for major feature changes or architecture work.
- Re-anchor context after each phase, fix batch, or review section.

### **Domain & Architecture Rules**
- AccountingEntry must be 100% immutable (append-only pattern, changes via Reversal Entry only)
- Domain layer must remain pure: NO EF Core, NO DbContext, NO DataAnnotations
- Single Source of Truth: ALL domain entities MUST exist only in 1_Shared/Domain.cs
- Multi-tenancy must be enforced at every layer
- No business logic allowed in Controllers or Hubs (NOTE: Gateway operates in ORDER CREATOR + ROUTED ASYNC DELIVERY MODE (Option C approved 2026-07-18, supersedes Option B 2026-07-05 — see `gateway_router_multi_vps_master_plan.md`). Gateway PG is source of truth for Orders + Accounting + Tenants + ShopInstances + Users + FeaturedProducts. Products live in ShopERP per-tenant SQLite. Orders async-delivered to ShopERP via NATS (routed by ShopInstanceId) for kitchen/POS display. Multi-VPS supported via ShopInstances routing table. Client (KhachLink) provides ProductName + VatRate snapshot at checkout — Gateway does NOT query Products table. Prior "pure proxy" rule rescinded.)
- Layers (inner → outer): Domain → Infrastructure → Services → API. Dependencies point INWARD (API → Services → Domain)

### **Domain Layer Protection**
- NEVER modify Domain layer to fix UI or Service layer issues
- UI settings (Theme, Display Mode, Preferences) MUST be stored in Presentation Layer only
- If Domain entity is missing a required property → report as Domain Modeling Defect, await Tech Lead approval
- ONLY modify Domain entities when a genuine modeling defect is confirmed

### **Single-Identity Pattern (HARD STOP — Entity Design Rule)**
Every entity inheriting `BaseEntity` MUST use a **single identity**: `BaseEntity.Id` (PK) is the ONLY identity column. Business key value objects (ProductId, CustomerId, OrderItemId, IngredientId, RecipeId, OrderId, etc.) are **Ignored** in EF Core config — they are NOT mapped to DB columns.

**Mandatory rules for ALL entities (existing + new):**
1. **Constructor sync:** Every entity constructor MUST set `Id = BusinessKey.Value` after `base(tenantId)`. This ensures PK == business key from creation.
2. **EF config:** `builder.Ignore(e => e.BusinessKey)` — no separate DB column, no value converter, no index on business key.
3. **Code reads:** Production code reads `entity.Id`, NOT `entity.BusinessKey.Value`. After EF loads from DB, business key VO is NOT populated (it's ignored) — reading it returns a random GUID from the field initializer.
4. **LINQ queries:** Filter by `e.Id == someGuid`, NOT `e.BusinessKey == new BusinessKey(someGuid)`.
5. **FK references:** FK columns (e.g., `OrderItem.ProductId`) reference `BaseEntity.Id` (PK), NOT the business key VO. This is already the case — the fix ensures the value stored in FK matches the PK.

**Why:** Dual-identity (Id != BusinessKey) causes FK violations when creating related entities (e.g., OrderItem → Product). The business key is what DTOs and code pass around, but FK constraints check against PK. If they differ, save fails with "FK constraint violation" — exactly the POS order creation bug fixed on 2026-07-16.

**Audit checklist for new entities:**
- [ ] Entity has a business key VO (e.g., `FooId`) inheriting from `BaseEntity`?
- [ ] Constructor sets `Id = FooId.Value`?
- [ ] EF config has `builder.Ignore(e => e.FooId)`?
- [ ] No LINQ queries filter by `e.FooId ==`?
- [ ] No code reads `entity.FooId.Value` after DB load?
- [ ] Migration drops the `FooId` column if it existed before?

**Reference implementation:** `Order` entity (UUIDv7 refactor, 2026-07-16) — `OrderConfiguration.Ignore(o => o.OrderId)`, `Order.Create(id, ...)` syncs both. All other entities aligned to this pattern in the same refactor batch.

### **Domain Modification By Mode**
- FIX_ONLY: NEVER modify Domain.cs, BaseEntity, or AccountingEntry.
- REVIEW_ONLY: NEVER modify files.
- ANALYZE: Inspect Domain only; report modeling defects.
- IMPLEMENT: Modify Domain only if:
  1. The change is part of the approved feature plan.
  2. The Domain Phase is active.
  3. User approval was granted.
- AccountingEntry remains immutable in all modes.

### **Quality & Stability Rules**
- Stability Before Perfection: Always prioritize a stable, clean build over perfect architecture
- No Panic Mode: Never panic or revert when error count is low (<2 errors)
- Pattern-Based Fixing: Identify error pattern before fixing; for <2 errors, fix directly if pattern is obvious
- Simple & Idiomatic Solutions: Prefer standard C# solutions over complex patterns

### **Validation Requirements**
- guard-check.ps1 (pre-commit hook) + build các project bị đụng MUST PASS trước khi push
- Full build VanAn.sln + full test suite = trách nhiệm của GitHub Actions CI (xem Git Push Procedure)

### **Git Push Procedure (Windows PowerShell)**

**DEPLOY MODEL (chốt 2026-12-10):** GitHub Actions CI là **full gate duy nhất** (build + all tests + guard). Local pre-push hook chạy **smoke check** (`scripts/ci-smoke.ps1`) — docs-only push pass ngay, còn lại chỉ incremental-build các project bị đụng. Full suite KHÔNG chạy local nữa — đọc `gh run view --log-failed` khi CI đỏ, reproduce bằng `ci-full.ps1` rồi fix.

**SMOKE PUSH (default):**
- **Step 1:** `$env:GH_TOKEN="<token>"` — set token in session FIRST
- **Step 2:** `gh auth setup-git` — configure credential helper
- **Step 3:** `git push origin main` — hook chạy `ci-smoke.ps1` (giây → vài phút)
- Docs-only change → hook pass ngay, không build

**Khi nào chạy nặng hơn smoke:**
- `SMOKE_TESTS=1 git push origin main` — smoke + targeted `dotnet test` (touch Domain.cs, migrations, auth, accounting)
- `CI_FULL=1 git push origin main` — full pipeline cũ (build + unit + integration + architecture, ~30-60 min)
- `git push --no-verify` — bypass hoàn toàn; CHỈ khi đã build/test vùng ảnh hưởng trong session + chấp nhận CI làm gate

**Khi CI GitHub đỏ:**
- `gh run list --limit 3` → `gh run view <id> --log-failed` đọc lỗi → fix → push lại
- Chỉ chạy `ci-full.ps1` local khi cần reproduce lỗi không đọc được từ log
- **Verify:** `gh api repos/anlebao/Gemini_Windsurf/branches/main --jq '.commit.sha'` vs `git rev-parse HEAD`

**CREDENTIAL HELPER FIX (if push hangs with no output):**
- Root cause: `credential.helper=store` in `~/.gitconfig` + `GH_TOKEN` not visible to git subprocess
- Fix: `git -c credential.helper=manager git push origin main` (use manager helper explicitly)
- Or: `git config --global credential.helper manager` (one-time, persists)
- **NEVER** embed token in `remote.origin.url` — causes credential helper conflicts + hangs
- **NEVER** use `gh run watch` to wait for CI — it hangs for the same credential reason. Use `gh run list --json status,conclusion` polling instead
- **If push hangs:** restore clean URL `git remote set-url origin "https://github.com/<owner>/<repo>.git"`, ensure `GH_TOKEN` is set, retry
- **Verify push success:** `gh api repos/<owner>/<repo>/branches/main --jq '.commit.sha'` vs `git rev-parse HEAD`
- **Detailed pattern:** See Known Error Pattern #11 in this file

## SUBSYSTEM RULES
- **Test & CI Discipline:** `.devin/rules/test-ci-discipline.md` — T1 test suite phải vào CI cùng commit · T2 `[Inject]` mới → mock ở ComponentTestBase cùng commit · T3 "flake" fail ≥2 CI = bug, cấm bình thường hóa · T4 RV phải positive-data assert (`200 []` ≠ PASS) · T5 format mới → checklist consumers trong task card. Mandatory read cho test-writing, CI/CD, RV, và task card authoring.
- **Metering "Phí nền tảng" (vanan-metering):** `.devin/rules/metering.md` — architecture, API contract, wallet/topup semantics, SQLite pitfalls. Mandatory read for any metering-related task.
- **CD/Deploy (cd-multivps.yml, GHCR, multi-VPS):** `.devin/rules/cd-deployment.md` — workflow YAML heredoc indent, GHCR package↔repo linking, `*_REMOTE_HOST` 3-chỗ wiring, VPS ops checklist. Mandatory read for any workflow/compose/deploy task.
- **Public Search (anti-drift, W3-2d):** mọi search UI trên public surface (Directory/KhachLink/portal) PHẢI dùng `VanAn.UI.Platform.Components.Composite.VanAnPublicSearchBar` + `VanAnDidYouMeanChip`; mọi tenant/member search PHẢI đi qua `ITenantSearchService` (`2_Gateway/Services/TenantSearchService.cs`) hoặc endpoint `/api/tenants/search` — **CẤM** implement matcher/normalize/fuzzy riêng trong app hoặc controller. Pattern doc: `docs/design/mobile-search-ux-pattern.md`.

## VOUCHER PLATFORM (Task PH — BẮT BUỘC cho mọi phiếu chứng từ mới)

- Mọi **phiếu chứng từ mới** (thu/chi/chuyển tiền/tạm ứng/xuất kho/thanh lý TSCĐ/nhập mua/CTGS và tương lai) PHẢI đăng ký qua **`VoucherTypeRegistry`** (`AddVoucherType` = 1 `VoucherTypeDefinition` + 1 `IVoucherPostingStrategy`) — **CẤM** tạo page form riêng copy-paste.
- Smart Entry intent → phiếu qua `ResolveByIntent` (không hardcode route trong ApplyParse).
- Strategy = class C# nhỏ test được (TDD: viết test trước); KHÔNG đẩy business logic vào config.
- Đồng bộ bắt buộc khi thêm phiếu: ① registry DI (`Program.cs`) ② parser intent + keyword (nếu có input tự nhiên) ③ NavMenu/Sitemap nhóm "Chứng Từ" ④ test strategy ⑤ RV production.
- Không đổi Domain/DB khi thêm phiếu form thuần; entity mới (vd FixedAsset) cần Gate 5.
- Tham chiếu: SRS `docs/specs/SRS_ShopERP_VoucherFramework_v1.0.md` · master plan `docs/AI/plans/voucher-framework-master-plan.md` · task `docs/AI/tasks/accounting_engine/task_ph_voucher_framework.md`.

## WORKFLOW REFERENCES
- **New Features:** `.devin/workflows/newfeaturebuild.md` (7-step ANALYZE → IMPLEMENT)
- **Fix Errors:** `.devin/workflows/Fix_Errors.md` (pattern-based FIX_ONLY)
- **QC Spine Test:** `.devin/workflows/qc_spine_test.md` (QC_TEST end-to-end, skill qc-lead-testing)
- **QC ↔ Fix Handoff:** `.devin/workflows/qc_fix_handoff.md` (triage QC findings → FIX_ONLY → RV re-verify → Go/No-Go)
- **Code Review:** `.devin/workflows/review.md` (REVIEW_ONLY)
- **Technical Debt:** `.devin/workflows/technical_debt_packaging.md` (post-fix debt marking)

## RUNTIME VERIFICATION (RV) — HIGHEST PRIORITY AFTER DEPLOY
- **Rule file:** `.devin/rules/runtime-verification.md` (5-layer RV protocol)
- **MUST run RV after every deploy** — build/CI pass ≠ runtime works
- **5 layers:** API checks → static assets → Playwright runtime → UI flow → manual browser
- **STOP at first failure** — don't proceed to next layer if current fails
- **Key lessons:** JS hoisting bugs, JSON type mismatches, CORS blocks, stale WASM, wrong layout (nested vs outer)

## SECRETS & TEST-AUTH (HARD STOP)
- **Rule file:** `.devin/rules/dev-token-secret.md` (safe `DevToken__Secret` usage)
- **`DevToken__Secret` MUST be unset by default** — the dev-token endpoint returns 404 unless an
  active RV window is open.
- **NEVER persist it** in `.env.shoperp`, the repo, a task card, or a commit. Pass it as an
  **inline shell env var** on `docker compose up` only.
- **NEVER echo a secret** into agent output, logs, or the conversation.
- **ALWAYS remove + verify removal** (env count `0`, endpoint `404`) at the end of the RV window,
  and add a dated line to `task_card_04_dev_otp_gate.md`.
- **NEVER weaken repository security policy, CI/CD config, or secrets handling** to work around a
  failure — escalate to the user instead.

## PLAYWRIGHT ISOLATION
- Playwright is DISABLED during IMPLEMENT mode.
- FIX_ONLY: Playwright allowed for single spec explicit validation only (max 1 per session).
- Enable Playwright ONLY after: build passes AND implementation complete.
- Playwright governance: `.devin/rules/playwright.rules.md`
- Playwright triage: `.devin/workflows/playwright_triage.md`
- Playwright validation: `.devin/workflows/playwright_validation.md`
- Playwright fix: `.devin/workflows/playwright_fix.md`
- Playwright fix (architectural): `.devin/workflows/playwright_fix_architectural.md`

## ERROR HANDLING & FIXING

### **Critical Distinction**
- **Compile Errors:** Classify by count and fix per `.devin/workflows/Fix_Errors.md`
- **Architectural Violations:** ALWAYS trigger Hard Stop regardless of error count

### **Hard Stop Rules (Override All)**
- Domain layer modifications to fix Service/UI issues
- Breaking Clean Architecture dependency directions
- Multi-tenancy violations
- AccountingEntry immutability violations
- UI Platform bypass (using custom HTML/CSS instead of UI Platform components)

> **Error classification, fixing protocol, fix budget:** See `.devin/workflows/Fix_Errors.md`

### **Known Error Pattern Registry (Apply Directly — No Workaround)**
When encountering an error that matches a known pattern below, apply the documented fix IMMEDIATELY.
Do NOT waste rounds on trial-and-error workarounds. If the fix does not resolve the issue, proceed to the 3-Round Rule below.

| # | Pattern | Root Cause | Direct Fix | Source |
|---|---|---|---|---|
| 1 | `Object must implement IConvertible` in EF Core query with `TenantId` | `EF.Property<Guid>(e, "TenantId")` — TenantId stored as TEXT (string) via TenantIdConverter, not Guid. `EF.Property<Guid>` tries to cast string→Guid→IConvertible error. | Use `e.TenantId == tenantId` (direct property comparison). EF Core applies TenantIdConverter automatically. NEVER use `EF.Property<Guid>` for TenantId. | Wave 7 |
| 2 | `decimal.Parse(tenantId.Value.ToString("N"))` throws FormatException | GUID hex string contains non-numeric chars (a-f) that decimal.Parse cannot handle. | Use `tenantId.Value.GetHashCode()` as numeric proxy. ExtractTenantId has FormatException fallback — round-trip precision not required. | Wave 7 |
| 3 | `Value cannot be null. (Parameter 'logger')` in TemplateCalculationEngine | `BaseHKDBookTemplate` passed `null!` as logger to `new TemplateCalculationEngine(...)`. | Use `NullLogger<TemplateCalculationEngine>.Instance` (add `using Microsoft.Extensions.Logging.Abstractions`). | Wave 7 |
| 4 | Formula `SUM_ACCOUNT` returns 0 but data exists | `CalculateFormulaAsync` called `Evaluate(formula, variables)` (legacy overload) → `ExtractTenantId` parses `_TenantId` decimal proxy back as GUID → fails → fallback `Guid.NewGuid()` → wrong tenant → 0 results. | Use `Evaluate(formula, FormulaContext)` overload with correct TenantId from DataProviderContext. NEVER use legacy variables overload when TenantId accuracy matters. | Wave 7 |
| 5 | `Translation of member 'Period' on entity type 'JournalEntry' failed` | `AccountingPeriod` (record) is not mapped in EF Core configuration. `e.Period.Year`/`e.Period.Month` cannot translate to SQL. | Filter by `EntryDate` range: `e.EntryDate >= periodStart && e.EntryDate < periodEnd` where `periodStart = new DateTime(year, month, 1)`. | Wave 7 |
| 6 | Circular dependency: `IFormulaEngine` → `IDataProvider` → `IPreAggregationService` → `IFormulaEngine` | Service A depends on Service B which depends on Service A. | Use `Lazy<T>` to break the cycle. Register `Lazy<IFormulaEngine>` in DI container. | Wave 7 |
| 7 | EF Core `SqlQueryRaw<T>` ad-hoc type: `could not be mapped because it is of type 'object'` OR `The required column 'X' was not present in the results of a 'FromSql' operation` | Two related issues: (a) `object?` is not a supported EF Core primitive type — model validator rejects it. (b) SQLite PRAGMA returns snake_case column names (e.g. `dflt_value`) that don't match PascalCase C# properties (e.g. `DfltValue`) — EF Core does case-insensitive matching but NOT snake_case→PascalCase conversion. | (a) Use correct .NET primitive type (`string?` for SQLite TEXT/NULL). (b) Add `[Column("dflt_value")]` attribute + `using System.ComponentModel.DataAnnotations.Schema;`. **NEVER delete a field to bypass the mapping error** — map it correctly, or confirm via business logic analysis that the field is truly unused before removing. | Gateway Fix |
| 8 | `Object must implement IConvertible` OR `LINQ expression 'DbSet<Tenant>().Where(t => t.Id.Value == ...)' could not be translated` when querying `Tenants` by Guid from route/DTO | `Tenant.Id` is a `TenantId` **value object** (not Guid) configured with `HasConversion(id => id.Value, value => new TenantId(value))`. Three failing patterns: (a) `EF.Property<Guid>(t, "Id") == guid` → IConvertible cast error (Pattern #1 variant). (b) `t.Id.Value == guid` in `Where` → LINQ translation fails (value object member access not translatable). (c) `guidList.Contains(t.Id)` where `guidList` is `List<Guid>` → type mismatch, fails translation. | Construct `TenantId` value object BEFORE comparison: (a)(b) `t.Id == new TenantId(tenantId)`. (c) Convert collection: `tenantIds.Select(id => new TenantId(id)).ToList()` then `tenantIdValues.Contains(t.Id)`. For `Dictionary` lookups by tenant: `dict[new TenantId(guid)]` or build dict keyed by `TenantId`. **Reference implementation:** `TenantManagementService.GetTenantByIdAsync`, `SocialCampaignRepository.GetActiveByTenantIdValueAsync`. NEVER use `EF.Property<Guid>` or `.Value` in `Where` for any value object Id. | Shop Removal RV |
| 9 | `relation "__efmigrationshistory" does not exist` when querying EF migration history on PostgreSQL | EF Core 10 + Npgsql creates the migration history table with **PascalCase** name `"__EFMigrationsHistory"` (quoted, case-sensitive) on PostgreSQL — NOT lowercase `__efmigrationshistory`. PostgreSQL is case-sensitive for quoted identifiers. Querying `__efmigrationshistory` (unquoted lowercase) fails because the table doesn't exist under that name. | Always query with quoted PascalCase: `SELECT "MigrationId", "ProductVersion" FROM "__EFMigrationsHistory"`. Column names are also PascalCase (`"MigrationId"`, not `migration_id`). For RV scripts: use `docker exec vanan-postgres psql -U vanan_admin -d VanAnCoreHub -c 'SELECT "MigrationId", "ProductVersion" FROM "__EFMigrationsHistory" WHERE "MigrationId" LIKE '"'"'%<Keyword>%'"'"';'`. NEVER use lowercase unquoted `__efmigrationshistory` on PostgreSQL. | Loyalty Alliance P1 RV |
| 10 | `The format of value 'application/json; charset=utf-8' is invalid.` (FormatException) when forwarding request body in Gateway controllers | `StringContent(body, Encoding.UTF-, mediaType)` and `new MediaTypeHeaderValue(mediaType)` BOTH reject the `; charset=utf-8` suffix — the mediaType parameter accepts ONLY the media type; charset must be set via the `Encoding` parameter (StringContent) or the `MediaTypeHeaderValue.CharSet` property. Browsers/fetch send `Content-Type: application/json; charset=utf-8` by default, so any Gateway forward controller passing `Request.ContentType` straight through throws at runtime on EVERY POST. | Strip charset before passing: `var mediaType = (Request.ContentType ?? "application/json").Split(';', StringSplitOptions.TrimEntries)[0];` then use `mediaType` in `StringContent(body, Encoding.UTF8, mediaType)` OR `new MediaTypeHeaderValue(mediaType)`. NEVER pass `Request.ContentType` raw to either constructor. **Audit all Gateway forward controllers** — both `StringContent` and `StreamContent + MediaTypeHeaderValue` variants are affected. **Reference implementation:** `RedemptionController`, `LoyaltyController`, `CustomerIdentityController`, `CustomerProfileController`, `MissionsController` (fix #106, 2026-08-06). | Gateway Fix #106 |
| 11 | `git push origin main` hangs indefinitely (no output, no error, never completes) on Windows PowerShell | Four root causes: (a) **Credential helper conflict** — `~/.gitconfig` has `credential.https://github.com.helper=!'C:\Program Files\GitHub CLI\gh.exe' auth git-credential` which spawns `gh.exe` as a subprocess. If `gh.exe` is not in PATH or `GH_TOKEN` env var is not set in the shell session, the subprocess hangs waiting for interactive input that never comes (PowerShell pipes don't provide a TTY). (b) **`credential.helper=store` conflict** — `~/.gitconfig` has `credential.helper=store` which reads `~/.git-credentials` file. If the stored credential is stale or for a different account, git hangs waiting for a fresh credential that never arrives in non-interactive mode. (c) **Remote URL token embedding** — manually setting `git remote set-url origin "https://x-access-token:<token>@github.com/..."` conflicts with credential helpers that try to negotiate credentials anyway, causing double-auth hangs. (d) **Pre-push hook running full CI** — `scripts/ci-full.ps1` takes ~12-17 min; push appears to "hang" but is actually running CI. **NOT a credential issue.** | **Correct push procedure:** (1) Set `$env:GH_TOKEN="<token>"` in the PowerShell session FIRST. (2) Run `gh auth setup-git` to configure credential helper with the token. (3) Run `git push origin main` — credential helper will use the token non-interactively. (4) **NEVER** modify `remote.origin.url` to embed tokens — this causes credential helper conflicts. (5) If push still hangs, verify with `git remote set-url origin "https://github.com/<owner>/<repo>.git"` (clean URL, no token) then retry. (6) **Credential helper fix:** `git -c credential.helper=manager git push origin main` (use manager helper explicitly, bypasses `store` stale cred). Or one-time: `git config --global credential.helper manager`. (7) **Fast push (skip pre-push CI):** If CI already validated in session (guard-check + build + tests PASS), use `git push --no-verify origin main` — skips the ~12 min pre-push hook. (8) To verify push succeeded without waiting on hanging `gh run watch`: use `gh api repos/<owner>/<repo>/branches/main --jq '.commit.sha'` and compare with `git rev-parse HEAD`. **Reference:** Charity checkout session 2026-09-14 — push appeared to hang but was actually running pre-push CI (1154s); credential.helper=store caused earlier attempts to fail with "invalid credentials". | Git Push 2026-09-12 + 2026-09-14 |

| 12 | `error CS0854: An expression tree may not contain a call or invocation that uses optional arguments` (Moq Setup/Verify) after adding an OPTIONAL parameter to an interface method | Moq `Setup`/`Verify` lambdas ARE expression trees; a call site that omits trailing optional args is legal in normal code but ILLEGAL in an expression tree. ANY existing `Setup(w => w.Method(...))`/`Verify(...)` that lists fewer args than the new full signature fails to compile — even when the new param has a default. | After changing an interface signature: `grep -rn "Setup(w => w.<Method>(\|Verify(w => w.<Method>("` across ALL test files and append the new argument (usually `It.IsAny<Guid>()`) to every Setup/Verify expression. Direct invocations (non-expression) are fine with omitted optional args. Batch 5 BUG-1 hit this in 8 files (`OrderWorkflowAllianceTests`, `RedemptionAllianceTests`, `RedemptionCancelAllianceTests`, `LoyaltyRewardsActivateAllianceTests`, `MissionServiceAllianceTests`, `LoyaltyPointLedgerServiceTests`, …). | Loyalty BUG-1 |
| 13 | `grep` markers on deployed DLLs return 0 (or false positives) for STRING LITERALS — L2 "code deployed" check fails/ambiguous | .NET metadata has TWO string heaps: **#Strings (UTF-8)** holds type/member names — grep-able; **#US (UTF-16)** holds string LITERALS (route templates, datetime formats, json fields) — NOT grep-able as contiguous ASCII (interleaved `\0`). Route prefixes like `api/platform/loyalty` may match only because the same text also appears in UTF-8 metadata. Literals like `yyyy-MM-ddTHH:mm:ss.fffffffZ` NEVER match. | For L2 deploy verification prefer: (a) **type/method NAME markers** (UTF-8 metadata — reliable, e.g. `GetTenantBalancesAsync`, `ComputeNetEarnByTenantAsync`); (b) **BEHAVIORAL verification** (e.g. check the actual runtime output format — history timestamps now contain fractional seconds → publisher fix deployed); (c) route strings ONLY when confirmed by a known-good prior grep. NEVER trust grep on datetime format literals / pure string constants. | Loyalty Ordering Guard RV |
| 14 | `gcloud compute ssh <vm> --zone … --command 'bash -s' < script.sh` on Windows mangles stdin (`bash: line 1: y: command not found`, garbage bytes) | gcloud uses **plink.exe** (PuTTY) on Windows; `< file` stdin piping into the remote `bash -s` is unreliable — plink consumes stdin as terminal input, not the script. | Use the **scp + run** pattern instead: `gcloud compute scp script.sh <vm>:/tmp/x.sh --zone … --project …` then `gcloud compute ssh <vm> --zone … --project … --command "bash /tmp/x.sh"`. For DBs inside docker volumes: find the HOST path with `docker inspect <container> --format '{{range .Mounts}}{{.Source}} -> {{.Destination}}{{println}}{{end}}'` (e.g. ShopERP DB host path = `/var/lib/docker/volumes/vanan_shoperp_data/_data/vanan_shoperp.db`, NOT `/app/keys` which only exists inside the container); access with `sudo python3 -c "import sqlite3; …"` (host python3 + sqlite3 works; root needed for write). | Loyalty RV |
| 15 | Consumer sees events OUT OF ORDER despite publishing on ONE NATS subject | Outbox-backed events are published TWICE by design (direct NATS + NatsSyncWorker from Outbox — two independent channels). The two channels interleave → a consumer CAN process a REDEEM before the earlier EARNs even with per-subject FIFO on each channel. Any consumer that applies CUMULATIVE state (balance overwrite, "last wins") from such events needs an explicit ordering guard. | (a) Publisher: emit a full-precision timestamp (`yyyy-MM-ddTHH:mm:ss.fffffffZ`) — second-precision makes same-second events indistinguishable. (b) Consumer: only apply state when the event is NOT older than the newest entry already applied (compare vs max timestamp of the audit history; stale events still append their audit entry but cannot clobber). NEVER rely on delivery order. | Loyalty Ordering Guard |
| 16 | `Assert.Equal(0, actual, "message")` → `error CS1503: cannot convert from 'string' to 'System.Func<int,int,bool>'` (xUnit) | xUnit's 3-arg `Assert.Equal` is `(T expected, T actual, IEqualityComparer<T> comparer)` — there is NO string-message overload. Same trap for `Assert.Single(…, "msg")`. | Use `Assert.True(condition, "message")` (or FluentAssertions `.Should().Be(x, "because")`). Applies to ALL xUnit equality assertions. | Loyalty tests |
| 17 | "Protective" merge semantics (e.g. MAX-merge "never decrease") become correctness bugs after the WRITE path moves to a new authority | Batch 1 used MAX-merge on the SQLite mirror to protect POS points pre-cutover (PG not yet authority). After Batch 2 made PG the single source of truth (all writes route through the ledger + backfill ran), MAX-merge froze the mirror at the last high-water mark forever — SPEND events could never decrease it (upward drift: mirror 150 vs PG 70). The plan (T2.2) said "mirror overwrite là đúng" but the implementation kept the old guard. | Whenever the write path is migrated to a new authority (cutover), REVISIT every "protective" read-path merge/sync semantic AND its tests (tests codify the old contract — they must be rewritten, e.g. LPI-B1-7). The mirror must OVERWRITE with the authoritative value; "never decrease" guards only make sense when the mirror can hold values the authority doesn't know yet. | Loyalty BUG-1b |
| 18 | `Npgsql.PostgresException 42883: function min(uuid) does not exist` trong migration backfill PG | PostgreSQL KHÔNG đăng ký aggregate `min`/`max` cho kiểu `uuid` (chỉ cho numeric/string/date/enum/array...). `SELECT MIN("Id") FROM ... GROUP BY` trên cột uuid fail ngay khi parse — kể cả bảng rỗng. Migration transactional → rollback an toàn, nhưng CD fail (container unhealthy). | Chọn "keeper row" per group bằng `ROW_NUMBER() OVER (PARTITION BY ... ORDER BY "Id") = 1` (subquery) thay vì `MIN("Id")`. Verify migration PG trên **PostgreSQL thật** (scratch docker `postgres:16` + `dotnet ef migrations script <from> <to>` + seed flat cũ + apply + assert) — không chỉ tin test SQLite. | VA-IIE P4 CD fix |
| 19 | SQLite migration `ALTER TABLE "T" ADD COLUMN ... DEFAULT (CURRENT_TIMESTAMP)` fail: `Cannot add a column with non-constant default` | SQLite `ADD COLUMN` (table CÓ data) chỉ chấp nhận default CONSTANT (string/number/current_time/current_date/current_timestamp keyword) — EF render `defaultValueSql` thành `DEFAULT (CURRENT_TIMESTAMP)` (có ngoặc) = non-constant → error. Bảng rỗng thì cho qua (gây khó reproduce). | Dùng `defaultValue: <constant>` (vd `new DateTime(1,1,1)`) cho AddColumn trên table có data, sau đó `UPDATE` set giá trị thật (vd `EffectiveFrom = CreatedAt`). AddColumn trong CREATE TABLE thì `defaultValueSql: CURRENT_TIMESTAMP` vẫn OK. | VA-IIE P1 migration |
| 20 | Blazor Server (SSR production): nút modal render thành custom element `<vananbutton>` — không click được (E2E timeout chờ `button:has-text("Confirm")`) | Atomic `VanAnButton` (UI.Platform/Components/Atomic) render không ra `<button>` trên SSR production (state/interop) — chỉ thấy `<vananbutton variant="...">Confirm</vananbutton>`; click vô hiệu. Component mới `VanAButton` (Components/VanAButton.razor) render `<button>` chuẩn. | Dùng `VanAButton` cho mọi UI mới + fix `VanAnModal` default footer Atomic→`VanAButton` (ảnh hưởng mọi modal ShowDefaultFooter). bUnit regression: mở modal → assert `.modal button` chứa Confirm + markup không chứa `<vananbutton`. | VA-IIE P4 RV |
| 21 | E2E spec "pass" nhưng flow THẤT BẠI (false pass) — test dùng `.or()` với nhánh error alert | Pattern `.or()` chấp nhận EITHER success state OR error alert — nếu flow fail (exception → alert) test vẫn xanh. VD: "mở ca" thất bại (thiếu `sub` claim) → alert "Không mở được ca" → test PASS nhưng **0 shift được tạo**. | Khi test dùng `.or()` + nhánh error: VERIFY side-effect thật sau khi pass (DB count/row tồn tại) — đừng tin kết quả xanh. Trong CI local (dev harness) flow chạy thật nên không lộ; production (impersonation) mới lộ. | VA-IIE P4 RV false-pass |
| 22 | Impersonated SystemAdmin (cookie auth) KHÔNG có claim `sub`; user id cần FK local (SQLite Users) | `/api/admin/impersonate/{tenantId}` copy claims cũ + thêm tenant_id/Owner role — cookie principal của sysadmin login không có `sub` (chỉ NameIdentifier/email). Dùng `FindFirst("sub")` → null → throw; fallback `Guid.NewGuid()` → FK violation khi lưu entity tham chiếu Users. | Chuỗi resolve user id: `sub` → `ClaimTypes.NameIdentifier` → nếu user không tồn tại local, dùng **Owner user của tenant** (sysadmin acting as owner — `Users.Where(TenantId == X && Role == Owner)`). Luôn kiểm tra user tồn tại trước khi dùng làm FK. | VA-IIE P4 RV |
| 23 | Multi-tenancy LEAK: ShopERPDbContext KHÔNG có global tenant filter trên catalog (Ingredients/Products/Recipes/Inventories) — chỉ Order/OrderItem/Outbox | Kiến trúc gốc "1 DB/1 tenant" → bỏ filter; nhưng production gộp NHIỀU tenant trong 1 SQLite (tenant sync). Query catalog unfiltered → mọi tenant thấy toàn bộ data (75 ingredients). **Hard Stop multi-tenancy.** | MỌI query mới trên catalog/VA-IIE entities PHẢI filter `TenantId` (services nhận `TenantId` param — pattern OrderService; pages đọc `TenantProvider.TenantId`). Không bao giờ query Ingredients/Products/Recipes/Shifts/ShiftAlerts không filter trong shared DB. | VA-IIE isolation fix |
| 24 | Test factory `VanAnDbContext` CÓ global tenant filter dù `ApplyMultiTenancyFilters` bị comment — test isolation "không hoạt động" | Filter được áp dụng ở chỗ khác (model convention / base) — SQL log hiện `WHERE "TenantId" = @__ef_filter__CurrentTenantIdValue_0` trên mọi entity IMustHaveTenant. Test seed tenant B → query trả [] (bị filter theo tenant A ambient). | Test multi-tenancy isolation dùng **ShopERPDbContext** (không global filter — giống production) + SQLite in-memory. Chẩn đoán: bật `EnableSensitiveDataLogging` + đọc SQL log để phát hiện `@__ef_filter__`. | VA-IIE isolation tests |
| 25 | RV query `WHERE MigrationId LIKE 'VaIIe%'` trả 0 rows — tưởng migration chưa apply | Migration ID EF có prefix TIMESTAMP (`20261003153315_AddVaIIe...`) — `LIKE 'VaIIe%'` chỉ match nếu ID BẮT ĐẦU bằng VaIIe. Đọc sai 2 lần trong RV (SQLite + PG). | Dùng `LIKE '%VaIIe%'` (contain) — hoặc match theo prefix timestamp. Luôn verify cả 2 chiều (query tồn tại + data/table state) trước khi kết luận "NONE". | VA-IIE P4 RV |
| 26 | `gh auth login` bị chặn: "The value of the GH_TOKEN environment variable is being used" + `git push` fail "Invalid username or token" | `GH_TOKEN`/`GITHUB_TOKEN` set ở **User environment (persistent)** (Windows `[Environment]::SetEnvironmentVariable(...,'User')`) — token STALE → gh ưu tiên env token (không hỏi/lưu login), git credential helper (gh) nhận token invalid → push fail. Session shell cũ vẫn giữ env cũ sau khi xoá User env. | Fix: `[Environment]::SetEnvironmentVariable("GH_TOKEN",$null,"User")` + GITHUB_TOKEN (User + Machine), `Remove-Item Env:GH_TOKEN -ErrorAction SilentlyContinue` trong session, `gh auth login` (hoặc `echo "ghp_..." | gh auth login --with-token`). Mọi lệnh gh/git trong session cũ: prefix `env -u GH_TOKEN -u GITHUB_TOKEN`. Device code gh = 8 ký tự gõ lên https://github.com/login/device (KHÔNG phải mã authenticator 6 số). | VA-IIE P4 auth |
| 27 | **RV production nhiều FAIL → KHÔNG fix case-by-case; dùng RV SWEEP script toàn diện trước** (Booking P6/P7 — bài học user chốt) | Fix từng lỗi → mỗi vòng CD ~15-17 phút + redeploy → tốn rất nhiều thời gian (Booking RV ban đầu ~5 deploys trước khi chuyển sang sweep); **FAIL cascade** (1 lỗi gốc → nhiều lỗi phụ: assign 400 → check-in/start/complete/commission đều fail) làm vòng fix phí phạm; lỗi cùng class (exceptions binding sai ở 2 controller; CancellationToken param) bị bắt lần lượt thay vì 1 lần. | **Quy trình đúng (sweep-first):** (1) Viết **RV sweep script toàn diện TRƯỚC** khi vào RV (precedent `6_Testing/rv-scripts/booking-rv-sweep.mjs` — node, 60+ checks 1 lần chạy: toàn bộ API surface + UI + isolation + feature-gate + edge cases; mỗi check in PASS/FAIL + response detail JSON); (2) **Phân tích FAIL theo CỤM/root-cause** — không fix từng dòng FAIL: tách cascade (fix gốc tự hết lỗi phụ), group lỗi cùng class → 1 fix chung; (3) **Fix theo nhóm → 1 deploy** → re-sweep TOÀN BỘ (không chỉ re-test case vừa fix); (4) **Sweep phải self-cleanup** (teardown dữ liệu test — cancel/complete booking tạo ra) + ngày/slot/đối tượng ĐỘNG mỗi run (tránh data collision khi re-run); (5) **Phân biệt bug thật vs lỗi test/kỳ vọng sai** trước khi sửa: enum ToString ('Earned' ≠ 'EARNED'), DTO thiếu field (OrderId không có trong DTO — kiểm tra PG trước khi kết luận), state machine reject ĐÚNG (§9.3), data collision do test cũ — nếu không chắc, xác minh DB trực tiếp (psql) thay vì đoán. Kết quả Booking RV: sweep 61/61 bắt TOÀN BỘ 6 bug thật trong 1 lần sau khi đổi sang sweep-first. | Booking P6/P7 RV |
| 28 | Guard-check "fast test gate" kẹt hàng giờ (testhost gần idle; blame-hang dump: mọi thread test kẹt trong `EnsureCreated → MigrationsModelDiffer`; 1 test đơn mất 121s trong khi test chỉ `<1ms`) | `VanAnDbContextTestFactory.Create()` tạo `new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider()` MỖI call (di sản fix `1d211a3c` model-cache-isolation khi model còn nhỏ) → **rebuild TOÀN BỘ EF model per test**; model phình ~100 entity (Booking +19) → **~15-22s/test × 2156 tests** = CPU thrash → tưởng "hang" (testhost idle vì chờ model build). | **Fix (test-only):** factory dùng **MỘT static shared ServiceProvider** + **`TenantAwareModelCacheKeyFactory`** (`IModelCacheKeyFactory` — key = context type + `CurrentTenantId` + designTime) → model build **1 lần per distinct tenant** (đa số test dùng tenant hằng số); GIỮ unique connection string per test (DB isolation). **An toàn semantics:** `ApplyMultiTenancyFilters` capture context instance (`Expression.Constant`) nhưng đọc provider tại QUERY TIME → cùng tenant = cùng giá trị filter; khác tenant = model riêng. **Verify:** 22.5s → 2.0s/test · Core.Tests 2141 PASS / 19m19s / 0 failed. **Chẩn đoán nhanh:** blame-hang (`--blame-hang --blame-hang-timeout 90s`) + đo profiler (shared provider lần 2 vs factory) trước khi kết luận. Reference: `6_Tests/.../TestInfrastructure/TenantAwareModelCacheKeyFactory.cs`. | KẾ TOÁN P3 session (`714d4b52`) |
| 29 | Playwright + Blazor Server: `fill()` KHÔNG cập nhật `@bind`; click TRƯỚC khi circuit connect bị nuốt (E2E production: nút "+ Thêm tài khoản" không thêm dòng; nút điều kiện "Bù vào 421" không hiện dù đã nhập số tiền) | (a) Playwright `fill()` chỉ fire `input` event — Blazor `@bind` mặc định `onchange` → bound property KHÔNG cập nhật → UI điều kiện không render; (b) Blazor Server SSR render xong nhưng **circuit chưa connect (~8s)** → mọi click trước đó vô hiệu (không lỗi, không render). | (a) Sau `fill()` thêm `press('Tab')` (hoặc `dispatchEvent('change')`) để fire change — bắt buộc cho MỌI input dùng `@bind` (text/number/select); (b) Sau `page.goto` (hoặc sau khi h1 visible) chờ `waitForTimeout(8000)` cho circuit connect TRƯỚC khi click/fill; (c) assert sau click bằng `.first()` khi badge + message trùng text (strict-mode violation). | RV P3 ob-rv + P4 import (`2fc7eb86`/`877901c4`) |
| 30 | bUnit: `VerifyInvoke` trên handler `JSInterop.SetupVoid` trả 0 dù JS đã được gọi (Loose mode) | `JSRuntimeMode.Loose` ghi invocation vào `JSInterop.Invocations` nhưng KHÔNG route qua planned handler `SetupVoid` → `handler.VerifyInvoke()` = 0 (Actual 0) dù mock service đã được gọi (xác minh bằng `mock.Verify` OK) + `JSInterop.Invocations` có identifier. | Assert TRỰC TIẾP `JSInterop.Invocations`: `JSInterop.Invocations.Should().Contain(i => i.Identifier == "fn")` rồi lấy `Arguments`. Lưu ý: `JSRuntimeInvocationDictionary` enumerate các `JSRuntimeInvocation` (có `Identifier` + `Arguments`) — KHÔNG có `.Keys`/`.TryGetValue`/`.Value`. Chi tiết: `TEST_PATTERNS_DOCUMENTATION.md` §JSInterop. | P4 ImportExcel bUnit (`877901c4`) |
| 31 | `AuditLogBackgroundWriter: flush failed — AuditLog tenant ID does not match current tenant` → audit log async bị DROP (Order/SecurityEvent/KhachLinkInstance...) | Writer chạy **background scope (không HttpContext)** → `VanAnDbContext.CurrentTenantId = Guid.Empty` → `AuditLogRepository.AddAsync` guard `auditLog.TenantId != new TenantId(CurrentTenantId)` ném → catch best-effort → drop cả batch. AccountingEntry/PeriodClosing viết SYNC trong request scope (tenant đúng) nên KHÔNG lộ; chỉ async (Sprint 3 hybrid persist) mới bị. | Writer phải `scope.ServiceProvider.GetRequiredService<ITenantProvider>().SetTenant(log.TenantId.Value)` TRƯỚC mỗi `repository.AddAsync(log)` (pattern BirthdayBonusJob/VoucherExpiryReminderJob) — batch có thể chứa log NHIỀU tenant. Test: stub repo enforce guard đọc tenant từ provider (giống Production) + `AuditLogBackgroundWriter_FlushAsync_SetsTenantPerLog_WhenRepoEnforcesTenant` (verify: revert fix → FAIL). | RV W1 tuân thủ pháp lý (`5731ed31`) |
| 32 | CD Multi-VPS: `docker compose pull` fail `vanan-crawler:<sha>: not found` → deploy gateway ABORT, các VPS sau SKIP | Impact analysis (scoped, fix `6309d663`) trả deploy_set KHÔNG gồm crawler (không đổi code) → image crawler KHÔNG push tag SHA → nhưng `docker-compose.gateway.yml` reference `${IMAGE_TAG}` cho MỌI service (crawler/khachlink/directory cùng latent bug) → compose pull fail hard. | `ensure_image()` trong deploy script: nếu `docker image inspect` fail (tag chưa push) → `pull :latest` + `tag latest <sha>` locally TRƯỚC compose pull (idempotent, giữ SHA-pin khi app được build). Áp dụng cho gateway (crawler) + khachlink (khachlink/directory). | RV W1 deploy fix (`19c7a642`) |
| 33 | Xuất Excel báo cáo/sổ sách theo mẫu kế toán (docx/xlsx tham chiếu trong `docs/Accounting_Doc/`) | Mỗi báo cáo tổng hợp có nhiều mẫu liên quan (VD công nợ: mẫu phải thu KH + phải trả NCC) — user yêu cầu gộp chung. | **1 workbook, N sheets** — mỗi sheet = 1 mẫu (`LedgerExcelExportService.ExportCongNoTongHopExcel`: sheet "Phải thu KH (131)" + "Phải trả NCC (331)"). Giữ NGUYÊN cấu trúc cột/header/dòng tổng của mẫu; cột chưa có nguồn dữ liệu (Mã/Địa chỉ/MST/nhóm) để TRỐNG chứ không bỏ. Quy ước dấu theo bản chất TK: 131 dư Nợ (dương→Nợ, âm→Có) · 331 dư Có (dương→Có, âm→Nợ). Test: EPPlus round-trip đọc lại sheet name + header + giá trị cột (`LedgerExcelExportServiceTests`). Precedent: Sổ Cái S02c1-DN / NKC S03b-DN / Sổ chi tiết S38-DN. | Công nợ Excel 2-sheet (`dd109532`) |
| 34 | Nav menu cần nhóm lồng nhau (menu con trong menu con) | `VanANavigation` (UI.Platform) trước chỉ render **1 cấp** children — sub-item có `Children` bị render như link thường (URL rỗng, click không đi đâu). | Đệ quy N cấp: `RenderNavItem(item, topLevel)` trả `RenderFragment` — item có `Children` → details/summary + `<ul>` đệ quy; link giữ `sublink`/`link` class theo cấp. `GroupContainsUrl` phải đệ quy để auto-open cả chuỗi. CSS: `.vanan-navigation__submenu .vanan-navigation__summary` nhỏ hơn + `__submenu` lồng thụt `margin-left`. **Lưu ý RV:** nhóm chứa URL hiện tại TỰ MỞ — spec KHÔNG click toggle nhóm đó (click sẽ đóng ngược); `/dashboard` không tồn tại, trang chủ là `/`. | Nav Kế Toán 4 nhóm (`dd109532`) |
| 35 | Leaflet `Map container is already initialized` → Blazor circuit CHẾT (JSException unhandled trong OnAfterRenderAsync) | `OnAfterRenderAsync` gọi `initMap` MỖI render khi ở trang có coords → `L.map(el)` lần 2 ném (Leaflet giữ `_leaflet_id` trên element — `innerHTML=''` KHÔNG xóa được). RV production bắt được: wizard OCR create chết ngầm. | (1) JS giữ module-level `_map` + `_map.remove()` TRƯỚC khi tạo lại (pattern chuẩn Leaflet); (2) C# guard: chỉ init khi dữ liệu THAY ĐỔI (`_lastMapLat/_lastMapLng`) — không init mỗi render; reset khi ResetWizard. | OCR Onboarding RV (`b6775af6`) |
| 36 | Blazor .NET 8: `OnParametersSet` KHÔNG fire khi SPA nav CÙNG ROUTE chỉ khác query string (`/admin/tenants` → `/admin/tenants?tab=ocr`) | Router bỏ qua re-render khi RouteData không đổi (query không thuộc route matching) — URL đổi, component KHÔNG re-render, handler query không chạy. Full page load (sitemap link) thì chạy → RV "sitemap PASS nhưng nav item FAIL" = dấu hiệu. | Dùng `NavigationManager.LocationChanged` (fire MỌI navigation) — subscribe trong `OnInitialized`, parse `e.Location` query, `InvokeAsync(StateHasChanged)`. Giữ `OnParametersSet` cho initial load (nav đầu có thể xảy ra trước subscribe). Pattern: `UserHeader.razor`. | OCR Onboarding RV (`3f1d3a07`) |
| 37 | Moq "last setup wins": setup `ThrowsAsync` đặt TRƯỚC setup generic `ReturnsAsync` (trong helper) → không throw | Moq dùng setup ĐĂNG KÝ SAU CÙNG cho invocation khớp — setup cụ thể đặt trước bị generic sau nó che. | Setup cụ thể (throw/return riêng) phải đặt SAU lời gọi helper chứa setup generic (`CreateController(db, mock)` → rồi `mock.Setup(...).ThrowsAsync(...)`). | ProductImportControllerTests (`05ee25b7`) |
| 38 | Node test script: `fetch()` follow redirect mặc định → no-auth check trả 200 (login page) thay vì 302/401; `.mjs` = ESM — `require`/`__dirname` không tồn tại | (a) no-auth POST `/api/v1/ocr-onboarding` trả **302 redirect → login** (auth challenge) — fetch follow → 200 từ login page → tưởng endpoint public; (b) `node script.mjs` chạy ESM scope — `require is not defined`; `.cjs` có `__dirname` global sẵn. | (a) Check auth: `fetch(url, { redirect: 'manual' })` — chấp nhận 302 HOẶC 401 (cả 2 đều chứng minh auth enforced); (b) Script dùng `require` → đặt tên `.cjs` (precedent `rv-metering-auth.cjs`) — `.mjs` dùng `import`. | OCR Onboarding RV (`f0556b53`) |
| 39 | Test flaky: `T2-RaceCondition: NatsSyncWorker publishes in CreatedAt order` (`OrderLifecycleEdgeCaseTests`) fail 1 lần trong full suite | Test race condition nhạy timing (3 outbox events enqueue nhanh + worker ordering) — fail khi máy tải nặng (full suite 2333 tests), re-run đơn lẻ 8/8 PASS. KHÔNG liên quan thay đổi code. | Khi guard/full-suite fail 1 test race/timing: **re-run test đó trước khi kết luận** — nếu PASS → flaky, không blame code, không fix vội; ghi chú. Chỉ điều tra sâu nếu fail TÁI DIỄN. | OCR Onboarding guard (`05ee25b7`) |
| 40 | CD deploy job FAIL `dial tcp ***:22: connect: connection refused` trên VPS đang RUNNING + SSH tay vào được | GCP **external IP là ephemeral — mọi reboot đổi IP**, mà `VPS_*_HOST` secrets giữ IP cũ → Actions dial IP chết. `gcloud compute ssh` vẫn vào được (resolve theo instance name) nên dễ tưởng "VPS sống mà". Verify: `gcloud compute instances list` so `NAT_IP` hiện tại vs secret. | Update secret `VPS_<APP>_HOST` = NAT_IP mới (`gh secret set`), rồi `gh run rerun <id> --failed`. Internal IP (`*_REMOTE_HOST`) KHÔNG đổi. Fix bền: promote static IP (`gcloud compute addresses create`) hoặc chấp nhận update-thủ-công sau reboot. | Tenant AI CP1 (`bcfcc5f4`) |

**Maintenance:** User decides when to add new patterns. Obsolete patterns (code removed, API changed) must be pruned to keep the registry lean. Do NOT let this table grow unbounded — each entry must remain actionable and current.

### **3-Round Fix Limit (Test Failures & Errors)**
When fixing test failures or errors, follow this protocol strictly:

- **Round 1:** Apply the most likely fix based on error message + code inspection. Re-run test.
- **Round 2:** If Round 1 failed, write a DIAGNOSTIC TEST (temporary `Assert.Fail` with diagnostic info: data counts, query results, EF model inspection) to gather evidence. Use evidence to fix. Re-run test.
- **Round 3:** If Round 2 failed, apply fix based on diagnostic evidence. Re-run test.
- **STOP:** If Round 3 failed → STOP. Do NOT attempt Round 4. Report to user:
  - What was tried in each round
  - What evidence was gathered
  - Current error state
  - Recommended next steps
  - Ask user for decision (skip + debt, revert, continue debugging, or escalate)

**Hard Rule:** NEVER exceed 3 rounds of fix attempts without user approval. Running more than 3 rounds blindly wastes time and context. The diagnostic test approach (Round 2) is MANDATORY — it converts guessing into evidence-based fixing.

### **Domain Inspection Before Mapping**
When compiler raises CS1061 (property not found on domain entity):
1. **STOP** — Do not guess or substitute another property
2. **INSPECT** — Read actual Domain entity definition in 1_Shared/Domain/
3. **VERIFY** — Confirm which property semantically carries the intended reference
4. **REPORT** — If missing, report as Domain Modeling Defect and await approval

Example: `CartItem.Id` (PK) ≠ `CartItem.ProductId` (FK to Product). Mapping wrong GUID is a fatal logical error.

## SYSTEM REFACTORING
- Do not change public API unless explicitly approved
- Write or update tests before refactoring (Retrofit TDD)
- Mark clearly: // REFACTOR: [brief reason]

## TDD APPROACH
- **NEW features:** Tests first
- **EXISTING code:** Retrofit tests before completion

## REPORTING REQUIREMENTS
- Keep reports short and clear
- After each phase: changed files + guard-check.ps1 result + dotnet build result
- Always wait for User approval before implementation, refactoring, architecture changes, or high-risk fixes
- Include error count before/after, files modified, root cause summary

## DOC COMMIT POLICY (user directive 2026-12-01)
- Docs **mô tả hệ thống** (architecture, data flow, internal design — e.g. `docs/knowledge-base/**`) và docs **mô hình kinh doanh** (strategy, business plans): **commit LOCAL only — NEVER `git push`.**
- Docs **hướng dẫn sử dụng** (usage/user guides): commit + push tùy nhu cầu.
- Khi commit docs thuộc nhóm local-only: KHÔNG chạy `git push` trong session đó; nếu push batch có kèm file khác, vẫn được miễn là file local-only không bị đẩy lên (thực tế: giữ các file này trong commit riêng không push).

## REVIEW SCOPE CONTROL
- Review findings must be tied to the changed code or active review target.
- Pre-existing bugs: report only if they directly affect changed code or are security/data integrity risks.
- No speculative or low-confidence issues.
- **Review modes and output formats:** See `.devin/workflows/review.md`

## PROHIBITED BEHAVIORS
- Do not create unnecessary interfaces or abstraction layers
- Do not over-engineer simple problems
- Do not declare "Mission Accomplished" while errors > 5
- Do not bypass Hard Stop Rules for any reason

## UI PLATFORM RULES
**Full reference:** docs/UI_Platform_Implementation_Guide.md
**For new modules:** Follow docs/Module_Template_Example.md

### **Core Rules**
- ALWAYS use UI Platform components (VanAnButton, VanAnCard, VanAnAlert, VanAnInput, VanAForm, VanATable, VanAChart)
- NEVER create custom HTML/CSS when UI Platform component exists
- If UI Platform component has errors → Fix it in UI.Platform project, NEVER bypass
- ALWAYS use design tokens instead of hardcoded values
- UI Platform violations are treated as Hard Stop Rules

### **Component Hierarchy**
```
Layer 1: Base (VanAnButton, VanAnCard, VanAnAlert, VanAnInput, VanAModal, VanASpinner)
Layer 2: Composite (VanAForm, VanATable, VanAChart, VanALayout, VanANavigation)
Layer 3: Module-Specific (EmployeeForm, CustomerCard, JournalEntry, etc.)
```

### **Theme & Responsive**
- Inject IThemeProvider + ITenantService for theming
- Mobile-first design with breakpoints: Mobile (≤640px), Tablet (641-1024px), Desktop (≥1025px)
- Use CSS Grid and Flexbox for layout

### **Quality Standards**
- Semantic HTML + ARIA labels + keyboard navigation
- Lazy load components, virtual scrolling for large datasets
- Prioritize component reusability and separation of concerns

## SKILL REFERENCES
- **Technical Debt Management:** `.devin/skills/technical_debt_management.md` (debt classification & remediation planning)
- **Playwright Cost Optimizer:** `.devin/skills/playwright_cost_optimizer.md` (deterministic cost tiers)
- **Playwright Guard:** `.devin/skills/playwright_guard.md` (browser isolation during IMPLEMENT mode)

## KHACHLINK WAVE DEVELOPMENT CHECKLIST

**BẮT BUỘC** khi thêm `@inject XxxService` vào bất kỳ component KhachLink nào:

1. **Đăng ký DI trong `5_WebApps/KhachLink/Program.cs`:**
   ```csharp
   _ = builder.Services.AddScoped<XxxService>();
   // hoặc interface:
   _ = builder.Services.AddScoped<IXxxService, XxxHttpService>();
   ```

2. **Thêm assertion vào `6_Tests/VanAn.Integration.Tests/KhachLinkStartupTests.cs`:**
   ```csharp
   Assert.NotNull(sp.GetRequiredService<XxxService>());
   ```

3. **Dùng Http implementation, không phải CoreHub trực tiếp:**
   - KhachLink KHÔNG được inject CoreHub services có repository dependencies
   - Nếu có `XxxHttpService` trong `Services/Http/` → dùng nó
   - Nếu chưa có → tạo mới `XxxHttpService : IXxxService` gọi Gateway

**Lý do:** Thiếu bước 1 gây 500 trên VPS mà CI không phát hiện được (đã xảy ra thực tế).
`KhachLinkStartupTests` là tầng bảo vệ — nếu quên đăng ký, test BLOCKING sẽ fail tại local CI trước khi push.

**Files tham chiếu:**
- Factory: `6_Tests/VanAn.Integration.Tests/Infrastructure/KhachLinkWebApplicationFactory.cs`
- Tests: `6_Tests/VanAn.Integration.Tests/KhachLinkStartupTests.cs`
- CI step: `scripts/ci-full.ps1` Step 2b (BLOCKING)

---

## VPS ACCESS (Runtime Verification)

**SSH command (memorized — do NOT ask user for SSH path/user/host again):**
```
ssh -i "C:\VibeCoding\CD\SSH\vanan.pem" ubuntu@161.118.212.110 "<command>"
```

**VPS details:**
- Host: `161.118.212.110` (also `khachvip.online`)
- User: `ubuntu`
- Key: `C:\VibeCoding\CD\SSH\vanan.pem`
- Domains: `khachvip.online` (ShopERP), `diemthuong.khachvip.online` (KhachLink), `api.khachvip.online` (Gateway)

**PostgreSQL access (inside VPS):**
```
docker exec vanan-postgres psql -U vanan_admin -d VanAnCoreHub -c "<SQL>"
```
- User: `vanan_admin` (NOT `vanan_dev` — that's local dev only)
- DB: `VanAnCoreHub` (NOT `VanAnLocal` — that's local dev only)
- EF migration history table: `"__EFMigrationsHistory"` (PascalCase, quoted — see Pattern #9)

**Container names:** `vanan-gateway`, `vanan-shoperp`, `vanan-khachlink`, `vanan-nginx`, `vanan-postgres`, `vanan-nats`, `vanan-seq`, `vanan-certbot`

**RV script pattern:** Write `.sh` locally → `scp` to `/tmp/` → `sed -i 's/\r$//'` (fix CRLF) → `bash /tmp/script.sh`. NEVER inline complex SQL in ssh `-c` from PowerShell (escape hell) — always use scp + sed approach.

**Port exposure:** Internal ports 5001/5002/5003 are NOT exposed to VPS localhost. Test via public domains or `docker exec` into containers.

**VPS disk auto-cleanup (cron daily 03:00 UTC — tạo 2026-09-24 sau 2 lần disk 100% full):**
- Script: `scripts/vps-disk-cleanup.sh` → deployed tại `/opt/vanan/scripts/vps-disk-cleanup.sh` trên `vanan-gateway` + `vanan-shop-a`
- Cron (user `lebao`): `0 3 * * * /opt/vanan/scripts/vps-disk-cleanup.sh --prune-if-above 80 >> /home/lebao/vps-disk-cleanup.log 2>&1`
- Hành vi: chỉ prune khi `/` usage ≥ 80% → `docker image prune -af` (images không container nào dùng — KHÔNG đụng volumes/containers/networks; CD pull lại khi deploy) + `journalctl --vacuum-size=100M`
- Kiểm tra: log `/home/lebao/vps-disk-cleanup.log` · dry-run `bash /opt/vanan/scripts/vps-disk-cleanup.sh --check` · baseline sau cleanup 2026-09-24: gateway 52% (4.4G free) / shop-a 66% (3.2G free)

---

## GOAL
Build a clean, stable, production-ready Core Accounting Engine.
Architectural integrity, immutability, and data correctness are NON-NEGOTIABLE.