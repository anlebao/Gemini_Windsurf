# TASK CARD PR4B — CONTEXTUAL GUIDANCE CHO NHÂN VIÊN (Rule-based trước, TenantAI assist opt-in)

> Status: ✅ DONE + RV DEMO PASS (2026-12-21) — commits `e9c5f966` + `70283cc9` — was 🔵 READY (2026-12-15) — SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` §9 item 5 + §13 Phase 4 + §10 fail-closed consent · Master plan `docs/AI/plans/vanan-priority-master-plan.md` §2 anti-regression + §3 Phase 4 · Depends: **PR2B đã merge** (Priority Inbox + session access validator) và **PR1B consent enforcement đã hoạt động**
> Phạm vi: guidance card trong Priority Inbox/mini-profile: rule-based từ `CustomerPreferenceLabel` hiện có; AI assist là opt-in phụ trợ, không thay thế rule, không persist chat, không gửi identifier/PII ngoài tối thiểu đã consent. KHÔNG xây chatbot mới, KHÔNG dùng `/v1/chat` public cho dữ liệu cá nhân.
>
> **TDD bắt buộc:** viết test T1–T30 (§7) TRƯỚC, xem fail, mới implement. Không implement service/endpoint/UI chưa có test.
>
> **HARD STOP riêng card này:** nếu PR1B chưa có purpose-based consent API thật (`PreferenceSharing`, `Personalization`) thì STOP — không tạo interface giả để bypass. Nếu TenantAI chưa thể hỗ trợ endpoint no-persistence thì release rule-based trước, AI assist giữ OFF và không gọi `/v1/chat` thay thế.

---

## 1. QUYẾT ĐỊNH ĐÃ CHỐT

| # | Quyết định | Hệ quả implementation |
|---|---|---|
| G-1 | Guidance là **staff assistance trong tenant**, không phải public chatbot | Host chính ở ShopERP vì nguồn label là ShopERP SQLite. Gateway chỉ làm consent authoritative + forward AI signed context |
| G-2 | Rule-based là source of truth mặc định; AI chỉ “diễn đạt/gợi ý thêm”, không được bịa preference hoặc override constraint | UI hiển thị rule cards trước. AI card có label “AI hỗ trợ — kiểm tra trước khi áp dụng”. Constraint luôn từ rule engine, không để LLM tự suy ra |
| G-3 | Cần đồng thời 2 consent purposes còn hiệu lực: `PreferenceSharing` (cho tenant xem preference) + `Personalization` (dùng preference để cá nhân hoá hướng dẫn) | Thiếu một trong hai → endpoint fail-closed 403/empty guidance theo API contract. Không fallback hiển thị label |
| G-4 | Không cache positive consent trong PR4B | Revoke phải hiệu lực ngay ở lần đọc tiếp theo. Nếu latency không đạt sau pilot, thiết kế invalidation event-driven ở task riêng |
| G-5 | TenantAI assist KHÔNG dùng `/v1/chat` | `/v1/chat` là public conversational surface, lưu session/messages và channel không quen thuộc sanitize về `public`; không phù hợp dữ liệu cá nhân. Thêm endpoint chuyên biệt no-persistence `/v1/priority/guidance-assist` |
| G-6 | AI input là sanitized labels + rule summary, không CustomerId/name/phone/email/device/session raw | Payload chỉ có `tenantId` trong signed ctx, `sessionRef` opaque hash/idempotency, labels text tối đa, constraints, locale. `CustomerId` không rời Gateway/ShopERP boundary |
| G-7 | AI assist default OFF | `TenantPriorityConfig.EnableAiGuidance` nullable/additive default false. Rule guidance hoạt động khi `Priority_Enabled` ON ngay cả khi AI OFF |
| G-8 | TenantAI outage/LLM off → degraded an toàn | Trả rule cards bình thường, `aiAssist.status="unavailable"`. Không chặn phục vụ khách |

---

## 2. AUDIT HIỆN TRẠNG (evidence — đã verify bằng code)

| Thành phần | Evidence | Dùng thế nào |
|---|---|---|
| Preference labels | `1_Shared/Domain.cs` L6891-6960 `CustomerPreferenceLabel`: `Kind`, `Label`, `Value`, `Evidence`, `Status`, `ConfirmedAt`, `ExpiresAt`; SQLite-only theo comment L6888 | Nguồn input chính. Chỉ dùng `Status=Confirmed`, chưa hết hạn; tuyệt đối không hiển thị `Proposed` cho staff trong guidance |
| Existing recommendation | `5_WebApps/ShopERP/Modules/CustomerContext/RecommendationService.cs` — repeat order + max 3 confirmed preferences; bỏ Constraint khỏi gợi ý bán hàng | Tái dùng ý tưởng nhưng KHÔNG copy mù: guidance cần constraints nổi bật, khác mục tiêu recommendation bán hàng |
| Preference service | `PreferenceLabelService.GetAsync` L37-50 — filter tenant + active/non-expired/non-rejected | Có thể reuse service này cho read path nếu đã đủ filter; nếu thiếu exact status/expiry cần bọc/filter thêm trong PriorityGuidanceService |
| Staff note | `CustomerStaffProfile` L6859-6884 — SQLite-only, internal note max 500 | KHÔNG đưa vào AI payload v1. Có thể hiển thị riêng trong mini-profile nếu PR2B đã làm; PR4B không mở rộng phạm vi |
| TenantAI rules | `9_TenantAI/vanan-ai/src/VanAn.TenantAi.Ai/IntentRouter.cs` — rule-first vi-VN, LLM fallback | Tham khảo pattern fail-closed; không route guidance qua public intent pipeline |
| TenantAI permission | `UsagePermissionFilter.cs` — matrix + fail-closed; `PolicyEngine` default chỉ public/preview | Không dùng retrieval corpus cho personal data. Endpoint guidance-assist là completion-only, không retrieve tenant knowledge trừ khi task sau cho phép |
| TenantAI public endpoint | `Program.cs` L217-227 `/v1/chat`, channel sanitize unknown về `public`; preview `/v1/admin/...` | Evidence tại sao không dùng cho personal guidance |
| Gateway forwarder | `2_Gateway/Services/TenantAiForwarder.cs` — signed ctx HMAC, timeout, self-disable, never throw | Thêm method `PriorityGuidanceAssistAsync` theo cùng pattern, không tạo client mới |
| Internal service-to-service | `InternalLoyaltyController` + `InternalApiKey`, ShopERP `GatewayInternal` HttpClient (`Program.cs` ~L778) | Pattern chính xác cho consent check và AI assist internal endpoint |
| UI AI surface | `UI.Platform/Components/Realtime/KnowledgeSuggestButton.razor`, `UI.Platform/Realtime/ChatKnowledgePairing.cs`, `UI.Platform/Components/Ai/AiChatWidget.razor` | Có thể reuse style/pattern suggestion, nhưng guidance inbox là component riêng trong ShopERP; không nhúng public widget |

---

## 3. DATA MODEL / CONFIG — ADDITIVE ONLY

### 3.1. Tenant config
Nếu PR2A/PR2B `TenantPriorityConfig` đã tồn tại: thêm additive column:

```csharp
public bool EnableAiGuidance { get; private set; } = false;
public void SetAiGuidanceEnabled(bool enabled, Guid actorUserId); // audit nếu pattern config đã có
```

- PG migration ADD COLUMN nullable/default false hoặc non-null default false tuỳ convention hiện có.
- Không thêm cột vào `ShopFeatureSettingsEntity`; `AIChat_Enabled` là public widget, không phải quyền xử lý dữ liệu priority.
- Rule guidance không cần config mới; gated bởi `Priority_Enabled`.

### 3.2. Không tạo bảng guidance
- Guidance là computed projection, không lưu lại vì dễ stale và tăng PII.
- Nếu cần audit AI access: dùng `DataAccessAudit` của PR1C/PR1B (nếu interface thật đã có) với metadata tối thiểu; không tạo bảng song song.

---

## 4. IMPLEMENTATION — BACKEND

### 4.1. Rule engine pure — `5_WebApps/ShopERP/Modules/Priority/PriorityGuidanceRuleEngine.cs`

Pure C# class/static methods, không EF/DbContext:

```csharp
public sealed record PriorityGuidanceInput(
    IReadOnlyList<CustomerContextLabelDto> Labels,
    CustomerContextOrderDto? LatestOrder,
    string Locale = "vi-VN");

public sealed record PriorityGuidanceCard(
    string Type,          // constraint | preference | repeat_order | service_sequence
    string Title,
    string Body,
    string Severity,      // info | warning | critical
    string Reason,
    int SortOrder);

public static class PriorityGuidanceRuleEngine
{
    public static IReadOnlyList<PriorityGuidanceCard> Build(PriorityGuidanceInput input);
}
```

Rules bắt buộc:
1. Chỉ labels `Status == "Confirmed"` và chưa expired (service read đã filter nhưng engine vẫn defense-in-depth).
2. `Kind == "Constraint"` luôn đứng đầu, `Severity=critical` nếu có từ khoá sức khỏe/dị ứng/kiêng; tối đa 3.
3. Không đưa Constraint vào card “gợi ý bán/upsell”. Constraint là cảnh báo phục vụ.
4. Preference Confirmed tối đa 3, có `Reason` bắt buộc (evidence + confirmed date nếu có).
5. Repeat order chỉ khi `latestOrder` thuộc cùng customer/tenant do service cung cấp; body tóm tắt item, không giá tiền nếu không cần.
6. Không output khi input rỗng. Không suy diễn health/income. Không sinh text mới ngoài template deterministic vi-VN.
7. `service_sequence` template tổng hợp ngắn: “Chào đúng tên → xác nhận ràng buộc → đề xuất theo preference…” chỉ khi có ít nhất 1 constraint/preference.

### 4.2. Consent adapter — ShopERP → Gateway

**ShopERP client:** `5_WebApps/ShopERP/Services/Priority/PriorityConsentGatewayClient.cs`

```csharp
public interface IPriorityConsentChecker
{
    Task<PriorityConsentDecision> CheckGuidanceConsentAsync(
        Guid tenantId, Guid prioritySessionId, CancellationToken ct = default);
}

public sealed record PriorityConsentDecision(
    bool Allowed,
    string? DenyReason);   // missing_preference_sharing | missing_personalization | session_invalid | tenant_mismatch
```

Implementation:
- Dùng `IHttpClientFactory.CreateClient("GatewayInternal")` theo `AllianceWalletServiceHttpProxy`.
- POST `/api/internal/priority/consent/check-guidance` body `{ tenantId, prioritySessionId }`.
- Timeout ngắn theo client config hiện có; lỗi transport/5xx → `Allowed=false`, reason `unavailable` (fail-closed).
- Không cache.

**Gateway endpoint:** `2_Gateway/Controllers/InternalPriorityConsentController.cs` mới, `[AllowAnonymous] + [InternalApiKey]` theo pattern `InternalLoyaltyController`:

```csharp
POST /api/internal/priority/consent/check-guidance
```

Logic thin → CoreHub service `IPriorityGuidanceConsentService`:
1. Load `PriorityVisitSession` theo id; validate tenant.
2. Session phải active hoặc trong grace hiển thị inbox do PR2B chốt; nếu session ended → deny.
3. Check PR1B enforcement: `PreferenceSharing` active for customer×tenant + `Personalization` active for customer×tenant.
4. Trả boolean + reason, KHÔNG trả profile/PII.
5. Nếu PR1B service method name khác, implementer phải dùng service thật — cấm mock cố định trong production.

### 4.3. Guidance service — `5_WebApps/ShopERP/Modules/Priority/PriorityGuidanceService.cs`

Dependencies:
- `ShopERPDbContext` (labels/orders)
- `IPreferenceLabelService` nếu reuse được
- `IPriorityConsentChecker`
- `IPrioritySessionAccessValidator` **do PR2B expose** — validate staff tenant/quyền/session. Nếu chưa có: STOP, không query Users/PermissionGroups trực tiếp nửa vời.
- `IPriorityAiGuidanceClient` optional cho assist

Flow `GetForStaffAsync(staffUserId, tenantId, sessionId, bool includeAi)`:
1. Validate tenant/session/staff bằng PR2B validator. Fail → null/403.
2. Consent check direct Gateway. Fail-closed.
3. Load labels tenant-scoped từ SQLite. Load latest order cùng tenant/customer nếu đã có service/query pattern; nếu order query chưa an toàn, vẫn release guidance không repeat-order — không bypass tenant filter.
4. RuleEngine.Build.
5. Nếu `includeAi=false` hoặc config AI off → return rule cards.
6. Nếu AI on: gọi Gateway internal AI assist với sanitized cards/labels. Timeout/fail → rule cards + `AiStatus=unavailable`.
7. Không log raw labels chứa dữ liệu nhạy cảm ở Information level; log counts/reasons only.

DTO response:

```csharp
public sealed record PriorityGuidanceResponse(
    Guid PrioritySessionId,
    IReadOnlyList<PriorityGuidanceCard> RuleCards,
    PriorityAiGuidanceResult? AiAssist,
    string GuidanceVersion); // "priority-guidance-v1"

public sealed record PriorityAiGuidanceResult(
    string Status,       // unavailable | disabled | ready | refused
    string? Text,
    IReadOnlyList<string>? Cautions);
```

### 4.4. Staff endpoint — `5_WebApps/ShopERP/Controllers/PriorityGuidanceController.cs`

`GET /api/staff/priority/sessions/{sessionId:guid}/guidance?includeAi=false`

- `[Authorize]` staff JWT, tenant từ claim `tenant_id`; không nhận tenantId body để override.
- Thin controller; không business logic.
- 200 response; 401/403/404 theo auth/access/session; 429 rate-limit.
- Rate limit 60 requests/giờ/staff + 10/giờ/session để tránh polling AI tốn phí. `includeAi=true` 10 requests/giờ/staff.
- Không trả customerId/phone/email/name. UI đã có session context từ inbox; endpoint chỉ guidance.

### 4.5. TenantAI no-persistence endpoint

**Contracts:** thêm vào `9_TenantAI/vanan-ai/src/VanAn.TenantAi.Contracts/`:

```csharp
public sealed record PriorityGuidanceAssistRequest(
    string RequestId,
    string Locale,
    IReadOnlyList<PriorityGuidanceLabelInput> Labels,
    IReadOnlyList<string> ConstraintTexts,
    IReadOnlyList<string> RuleSummaries);

public sealed record PriorityGuidanceAssistResponse(
    string Status, string? Text, IReadOnlyList<string> Cautions, bool Degraded);
```

**Endpoint:** `POST /v1/priority/guidance-assist` trong `VanAn.TenantAi.Api/Program.cs`
- Require scope mới `PriorityGuidance` (thêm `ScopeNames.PriorityGuidance` + caller key config); không dùng `PublicChat`.
- Require signed tenant ctx như endpoints hiện có.
- Validate payload caps: tối đa 8 labels, mỗi text 120 chars, tổng input 1200 chars; locale `vi-VN` mặc định.
- Composer `PriorityGuidanceComposer` trong `VanAn.TenantAi.Ai`:
  - LLM enabled → prompt chặt: chỉ diễn đạt ngắn cho nhân viên, không thêm sự thật, không chẩn đoán y khoa, không upsell nếu conflict constraint, trả JSON schema cố định.
  - LLM disabled/error/refusal → `Degraded=true`, không throw.
  - **Không ghi `conversation_sessions`/`conversation_messages`**. Test DB assert zero rows.
  - Không retrieval corpus v1; không gọi external knowledge.
- Metering nếu TenantAI hiện metering chat: ghi usage theo caller/serviceCode riêng `priority.guidance` nếu pattern đã có; không double-charge public chat.

### 4.6. Gateway internal AI endpoint + forwarder

- `TenantAiForwarder.PriorityGuidanceAssistAsync(tenantId, request, requestId, ct)` reuse `SendAsync` signed ctx.
- `POST /api/internal/priority/guidance/assist` trong `InternalPriorityConsentController` hoặc `InternalPriorityGuidanceController` mới:
  1. `[InternalApiKey]` only.
  2. Re-check consent bằng sessionId.
  3. Validate tenant config `EnableAiGuidance=true` từ `TenantPriorityConfig` PG.
  4. Sanitize lần hai: strip/reject GUID-like customer identifiers trong text? Tối thiểu enforce length/caps và không cho `customerId` field. Không cố parse PII bằng regex phức tạp.
  5. Forward TenantAI. Upstream fail → 200 `{status:"unavailable"}` hoặc 503? Chọn 200 degraded để ShopERP trả rule cards; không leak upstream.
- Không expose endpoint này public.

---

## 5. IMPLEMENTATION — UI SHOPERP

### 5.1. Priority Inbox integration
- PR2B inbox page/component (đường dẫn thật phải đọc sau PR2B merge) thêm section `PriorityGuidancePanel` khi mở session detail/mini-profile.
- Component mới đặt `5_WebApps/ShopERP/Components/Priority/PriorityGuidancePanel.razor` (+ `.razor.cs` nếu logic), dùng VanAnCard/VanAnAlert/VanAnButton.
- Load rule guidance khi staff mở detail (explicit action hoặc detail render sau khi đã xác nhận quyền). Không background polling.
- AI assist chỉ load khi staff bấm “Gợi ý bằng AI” hoặc khi PR2B UX đã có auto-panel và owner chấp nhận; mặc định card này chọn **explicit click** để giảm cost + privacy.
- Constraint cards severity critical/warning phải nổi bật hơn preference; không dùng màu tự chế ngoài token UI Platform.
- AI card có disclaimer: “AI chỉ hỗ trợ diễn đạt — kiểm tra preference đã xác nhận trước khi phục vụ.”

### 5.2. Privacy/UX rules
- Nếu consent missing: hiển thị trạng thái trung lập “Khách chưa chia sẻ preference cho cá nhân hoá” — không hiển thị lý do nội bộ chi tiết cho staff thường.
- Không hiển thị Evidence raw nếu evidence chứa note đơn hàng dài/nhạy cảm; chỉ hiển thị reason ngắn do engine format.
- Không copy guidance vào chat tự động. Nếu có nút “chèn vào chat” thì chỉ chèn sau click và không bao gồm constraint sức khỏe trừ khi staff chủ động chọn — mặc định PR4B không implement nút này.
- Non-priority tenant/inbox cũ không đổi.

---

## 6. REGRESSION GUARDS

1. `Priority_Enabled=false` → endpoint không hoạt động/UI không render; customer-context recommendation hiện tại không đổi.
2. Tenant không bật `EnableAiGuidance` → không có bất kỳ call nào tới TenantAI (test mock HttpMessageHandler count = 0).
3. TenantAI down → staff vẫn xem rule guidance; inbox không crash.
4. Không gọi `/v1/chat` từ priority guidance (test static scan hoặc mock route).
5. Preference `Proposed`/`Rejected`/expired không bao giờ lộ trong response.
6. Consent revoke → request ngay sau đó deny; không positive cache.
7. Tenant A staff không đọc được guidance session/customer tenant B.
8. TenantAI endpoint không persist conversation rows và không log raw payload.

---

## 7. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

Projects: rule/service/bUnit → `VanAn.Core.Tests`/`VanAn.ShopERP.Tests` theo nơi PR2B đặt inbox tests; Gateway internal endpoints → `VanAn.Integration.Tests` hoặc `VanAn.Core.Tests` theo pattern InternalLoyalty; TenantAI → `9_TenantAI/vanan-ai/tests/VanAn.TenantAi.Tests`.

### 7.1. Rule engine pure tests

| # | Test |
|---|---|
| T1 | Empty input → empty cards |
| T2 | Confirmed preference + evidence → preference card có title/body/reason deterministic |
| T3 | Proposed/Rejected/expired labels bị loại kể cả nếu caller truyền nhầm |
| T4 | Constraint label luôn sort trước preference/repeat order |
| T5 | Constraint không xuất hiện trong upsell/recommendation text |
| T6 | Tối đa 3 preference + 3 constraint; không duplicate cùng label |
| T7 | Repeat order có item summary và reason ngày giờ; không bao gồm giá tiền |
| T8 | Có preference/constraint → service_sequence card đúng template; input rỗng → không có |
| T9 | Không sinh text suy diễn y khoa/tài sản/thu nhập (static assertions trên output template) |

### 7.2. Consent/service tests

| # | Test |
|---|---|
| T10 | Consent checker 200 allowed=true → Allowed; 200 false reason map đúng |
| T11 | Timeout/5xx/DNS lỗi → fail-closed `unavailable`, không throw ra UI |
| T12 | Gateway check-guidance: session tenant mismatch → false `tenant_mismatch` |
| T13 | Missing `PreferenceSharing` → false; missing `Personalization` → false; cả hai active → true |
| T14 | Session ended/revoked consent sau đó → request kế tiếp false (không cache) |
| T15 | GuidanceService không load labels/orders khi consent deny (DB query/mock count = 0) |
| T16 | Staff validator deny → không gọi consent Gateway, không query SQLite |
| T17 | Happy path: labels SQLite + latest order cùng tenant → response chỉ cards, không customer PII fields |
| T18 | Order tenant khác/customer khác không được dùng làm repeat order |
| T19 | `includeAi=false` hoặc config AI off → AI client không được gọi |

### 7.3. TenantAI endpoint tests

| # | Test |
|---|---|
| T20 | `/v1/priority/guidance-assist` missing/invalid signed ctx → 401/403 theo middleware; scope `PublicChat` không đủ |
| T21 | Payload caps: >8 labels/text dài/tổng input lớn → 400; không gọi LLM |
| T22 | LLM disabled → response degraded=true status unavailable; HTTP 200 theo contract |
| T23 | LLM output malformed → degraded; không throw; cautions có generic safety note |
| T24 | Prompt builder không chứa CustomerId/name/phone/email vì schema không có fields đó (contract test) |
| T25 | Endpoint không insert `conversation_sessions`/`conversation_messages` (DB count unchanged) |
| T26 | Static/config test: priority guidance không route qua `/v1/chat` và channel không sanitize về `public` |

### 7.4. API/UI tests

| # | Test |
|---|---|
| T27 | ShopERP endpoint: no JWT 401; staff tenant mismatch 403/404; includeAi invalid query xử lý deterministic |
| T28 | API response schema không chứa `customerId`, `phone`, `email`, `fullName`, `staffNote` |
| T29 | bUnit: consent missing → trạng thái trung lập, không render label nào; click AI không gọi service |
| T30 | bUnit: constraint hiển thị warning/critical trước preference; AI click hiển thị disclaimer và không auto-fire khi render |

### 7.5. E2E (Gate 4 — sau implement + build xanh)
Spec `6_Testing/e2e-tests/priority-contextual-guidance.spec.ts`:
1. Seed customer + confirmed preference + active consents → staff inbox mở session → rule cards đúng.
2. Revoke consent → reload detail → guidance biến mất ngay.
3. AI OFF → không có AI card/request; AI ON + mock/controlled TenantAI → click “Gợi ý bằng AI” → card AI + disclaimer.
4. Tenant A/B negative isolation.

---

## 8. ACCEPTANCE

- [ ] Rule guidance dùng đúng confirmed preference labels hiện có; constraint nổi bật và không bị biến thành upsell.
- [ ] Thiếu `PreferenceSharing` hoặc `Personalization` → fail-closed; revoke có hiệu lực ở lần đọc tiếp theo.
- [ ] Staff chỉ xem guidance của session thuộc tenant/quyền mình; cross-tenant deny.
- [ ] AI assist default OFF; khi OFF không có network call TenantAI.
- [ ] AI assist không dùng `/v1/chat`, không persist conversation, không gửi CustomerId/name/phone/email/device id.
- [ ] TenantAI/LLM outage → rule guidance vẫn dùng được, UI degraded rõ ràng.
- [ ] API/UI không lộ PII ngoài sharing mini-profile đã được PR2B kiểm soát; guidance response không chứa identity fields.
- [ ] T1–T30 viết trước + PASS local/CI; guard-check PASS; migration additive nếu có; E2E PASS sau deploy.

---

## 9. RV 5-LAYER (sau deploy — positive-data assert, rule T4)

1. **API:** gọi endpoint với staff test thật → assert có ít nhất 1 rule card cụ thể từ seed; không phải `200 []`.
2. **Static assets:** ShopERP priority bundle/component JS load không 404.
3. **Playwright runtime:** inbox detail không console error; không network request TenantAI khi AI OFF.
4. **UI flow:** revoke consent trên KhachLink/privacy dashboard → refresh staff detail → guidance biến mất.
5. **Manual browser:** bật `EnableAiGuidance` cho pilot tenant → click AI → card có disclaimer; kiểm tra DB TenantAI không có conversation rows mới.

STOP at first failure. Rollback: tắt `Priority_Enabled` hoặc `EnableAiGuidance`; endpoint có thể dark-launch vì không schema xoá.

---

## 10. DEPENDENCIES & OPEN QUESTIONS

**Depends cứng:** PR2B `IPrioritySessionAccessValidator` + inbox/detail UI; PR1B consent enforcement purposes thật. Đọc trước khi implement: `PreferenceLabelService`, `RecommendationService`, `InternalLoyaltyController` pattern, `TenantAiForwarder`, `VanAn.TenantAi.Api/Auth` và PR2B thật.

| # | Open question — STOP hỏi owner nếu chưa rõ |
|---|---|
| OQ-1 | Có yêu cầu cả hai purposes `PreferenceSharing` + `Personalization`, hay một purpose đã đủ? Card chọn bảo vệ chặt: cả hai. Nếu owner muốn UX nhẹ hơn phải cập nhật SRS/consent copy trước. |
| OQ-2 | AI assist có được phép gửi label sức khỏe/dị ứng cho LLM không? Card cho phép chỉ khi consent `Personalization` hiện hữu + tenant opt-in, nhưng cần legal/privacy owner xác nhận trước production pilot. |
| OQ-3 | `EnableAiGuidance` nên là owner tenant config hay SystemAdmin-only rollout? Card mặc định owner opt-in nhưng SystemAdmin có thể suspend bằng feature flag nền. |
| OQ-4 | Repeat order có nằm trong consent preference sharing không? Card giả định có vì nó là dữ liệu hành vi cá nhân; nếu owner muốn tách category cần PR1B bổ sung DataCategory riêng. |

---

## 11. IMPLEMENTATION RESULT (2026-12-21) — ✅ DONE + RV DEMO PASS

Commits: `e9c5f966` (impl), `70283cc9` (RV fixes). Deploy demo: shoperp + gateway + tenantai (`dev-deploy.sh tenantai` — service mới thêm vào inner-loop).

### File map

| Layer | Deliverable |
|---|---|
| Domain | `TenantPriorityConfig.EnableAiGuidance` + `AiGuidanceChangedByUserId` + `SetAiGuidanceEnabled` (Domain.cs ~L7468) |
| Rule engine | `ShopERP/Modules/Priority/PriorityGuidanceRuleEngine.cs` — pure static vi-VN: constraint sort đầu (severity critical), max 3+3, no price trong repeat-order card, no medical/wealth inference (T9) |
| Guidance svc | `PriorityGuidanceService` — staff eligibility → session validate → consent (fail-closed) → labels+latest order → rule cards; AI opt-in |
| Consent | `PriorityConsentGatewayClient` (ShopERP→Gateway, fail-closed no-cache) + `PriorityGuidanceConsentService` (CoreHub: **cả hai** PreferenceSharing + Personalization) |
| AI client | `PriorityAiGuidanceClient` — forward sanitized (labels+constraints only, no CustomerId/PII) |
| Controllers | `PriorityGuidanceController` (`api/v1/priority/staff/sessions/{id}/guidance`, Owner/Staff); Gateway `InternalPriorityConsentController` (`consent/check-guidance` + `guidance/assist`, InternalApiKey) |
| TenantAI | `/v1/priority/guidance-assist` — no-persistence completion, scope `priority-guidance` riêng, `PriorityGuidanceComposer`; bootstrap caller `gateway-priority` |
| UI | `PriorityGuidancePanel.razor` nhúng PriorityInbox; owner toggle `EnableAiGuidance` trong `PrioritySettings.razor` |
| Sync | `aiGuidance` payload + `enableAiGuidance` snapshot trên `priority.config.changed` → `DataSyncSubscriber.SyncTenantPriorityConfigAsync` (PG replica cho Gateway consent svc) |
| Migration | `AddPriorityAiGuidanceFlag` SQLite + PG (2 additive cols); auto-applied demo |
| Tests | **32/32**: ShopERP 25 (T1–T19,T27,T28 + T31 ambient-tenant regression) + TenantAI 7 (T20–T26) + bUnit T29/T30 |

### Bugs bắt được trong RV demo (70283cc9)

1. `IsAiGuidanceEnabledAsync` thiếu `IgnoreQueryFilters` → internal endpoint (InternalApiKey, no JWT) ambient tenant rỗng → flag luôn false — cùng class bug fee-preview `ab7de6b4`. Fix + test T31.
2. TenantAI thiếu bootstrap caller `priority-guidance` scope → assist luôn "disabled". Seed `TenantAi:BootstrapPriorityGuidance` + wire `TenantAi__PriorityGuidanceCaller*` env gateway.

### RV demo (2026-12-21) — positive-data assert T4

| Check | Kết quả |
|---|---|
| Guidance endpoint (staff JWT, open shift seeded, active session) | **200** — 3 rule cards: constraint "Dị ứng đậu phộng" (critical, sort 0), preference "Cà phê đen ít đường", service_sequence; `aiAssist:null` khi flag OFF |
| Revoke `Personalization` trên PG | request kế → **403 `missing_personalization`** (no positive cache ✓) |
| Flag ON (sqlite+PG) + `includeAi=true` | `aiAssist.status="unavailable"` caution "LLM provider disabled." — degrade an toàn, rule cards vẫn trả (G-8) |
| TenantAI `conversation_sessions` | **count=0** sau assist call — no-persistence contract live (G-5) |
| Endpoints unauth | guidance 302 (login redirect), consent-check 401 — auth đúng |
| RV fixture | staff@vanan.vn open shift; session `11111111-…-7777` Active; labels Confirmed; consent grants p4+p6 customer `14AB5BE9…`; flag về OFF sau test (G-7) |

### Còn lại (non-blocking, OQ vẫn mở)

- OQ-1..OQ-4 (dual-purpose confirm, health labels → LLM legal check, config ownership, repeat-order consent category) — AI default OFF nên không block release rule-based.
- Playwright RV (§9.3) + UI flow revoke (§9.4) + manual browser AI disclaimer (§9.5) — chờ có LLM key + browser pass.
- Prod compose `docker-compose.shoperp.yml`/`gateway` cần `TenantAi__PriorityGuidanceCaller*` tương tự demo khi go-live AI (flag OFF nên không ảnh hưởng rule path).
