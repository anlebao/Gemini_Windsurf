# Adaptive Industry Experience — Codebase-Grounded Assessment

> Date: 2026-11-29
> Scope: assessment only, per `docs/requirements/VanAn_Adaptive_Industry_Experience_Reference_Pack/DEVIN_TASK_PROMPT.md`.
> Normative input: Markdown files in the reference pack. Images were treated as visual direction only.
> Labels: **Verified** = evidence in repo; **Verified-in-worktree** = code exists in the current working tree but commit/deploy was not confirmed; **Assumption** = reasonable inference not fully verified; **Gap** = searched and not found / incomplete; **Decision Required** = product-owner decision needed.

---

## 0. Executive assessment

### 0.1 What is already real

The reference pack overlaps substantially with the already-approved Interaction Ecosystem plan (`docs/AI/plans/interaction-ecosystem-master-plan.md`). The core interaction substrate is not hypothetical:

1. **Generalized human conversation infrastructure exists and is production-shaped.** `Conversation`, `ConversationParticipant`, `Message`, `ConversationActionLink`, `RealtimeSubjectType`, and `RealtimeParticipantRole` are in `1_Shared/Domain.cs` around lines 5168-5565. The Gateway exposes generic send/history/location endpoints plus customer/shop inboxes in `2_Gateway/Controllers/RealtimeController.cs`.
2. **Unified customer inbox already shipped in the committed I1 work.** `GET /api/realtime/my/conversations` and `POST /api/realtime/my/conversations/{id}/read` are implemented in `RealtimeController.cs` lines 512-680; KhachLink has `/inbox/{ConversationId}` in `5_WebApps/KhachLink/Pages/Inbox.razor` and the Profile conversation section.
3. **Conversation starters already shipped in committed I2 work.** Store/product cards can deep-link into interaction; `realtime-public` rate limiting is present on `RealtimeController` line 34; `conversation.started` metering is emitted in `3_CoreHub/Services/RealtimeMessagingService.cs` lines 69-92.
4. **Cross-tenant AI concierge and AI-to-human handoff bridge already shipped in committed I3 work.** `2_Gateway/Controllers/ConciergeController.cs` implements `/api/public/concierge/chat`, deterministic public-search candidates, sanitization, degrade fallback, platform pseudo-tenant metering, and `concierge-public` rate limiting. `Conversation.ExternalRef` stores `ai-session:{sid}`; staff can read bounded AI context through `GET /api/realtime/shop/conversations/{id}/ai-context`.
5. **Conversation-to-action v1 is present but must be treated as not yet released.** `ConversationActionLink` (`1_Shared/Domain.cs` lines 5389-5462), `RecordActionLinkAsync` (`3_CoreHub/Services/RealtimeMessagingService.cs` lines 340-410), `POST /api/realtime/conversations/{id}/actions` (`RealtimeController.cs` lines 658-770), migration `20261129025514_AddConversationActionLinks`, and `ConversationActionI4Tests.cs` exist in the current working tree. However, git status shows these I4 files uncommitted, and `docs/AI/project_state.md` still lists I4 as next. Status: **Verified-in-worktree, release/deploy not confirmed**.
6. **Service and booking is a strong existing spine.** Public endpoints exist under `/api/public/booking` and tenant administration under `/api/tenant/booking` (`2_Gateway/Controllers/PublicBookingController.cs`, `TenantBookingController.cs`). The domain includes `BookingTenantConfig`, `AppointmentOffering`, staff schedules/overrides, `QRChannel`, `AttributionSession`, `Booking`, `BookingItem`, `BookingStaffAssignment`, `BookingEvent`, deposits and payment facts (`1_Shared/Domain.cs` lines 6310-7155). Booking statuses and transitions are explicit and test-covered.
7. **Social commerce is substantial.** Catalog/search, storefront, cart/checkout, order history/tracking, loyalty, missions, referrals, salesman/shipper flows, nearby products/orders, delivery tracking and disputes exist across `CatalogController`, `PublicOrdersController`, `CustomerOrdersController`, `MissionsController`, `CommunityController`, and KhachLink pages.
8. **Community commerce backend is real, but it is not the same as the pack's community/social layer.** `CommunityRole`, `DeliveryTask`, fraud flags, missions, nearby orders, wallet/remittance flows and verification are implemented (`1_Shared/Domain.cs` lines 4960-5165; `CommunityController.cs`). Missing are public/local Q&A, groups, job marketplace entities, supplier collaboration threads, report/block and content moderation.
9. **Voice and video are already ahead of the reference-pack roadmap.** One-to-one WebRTC voice and video are implemented in `10_Voice/vanan-voice`, `UI.Platform/wwwroot/js/voice-*.js`, `VoiceCallPanel`, `VoicePresencePanel`, and `RealtimeChatPanel`; project state records video MVP deployed and RV 25/25 passed on 2026-11-22.
10. **Identity/recovery is stronger than a simple guest cookie model, but integration is incomplete.** Guest/device continuity exists through `X-Customer-Device-Id`; customer OTP upgrade endpoints exist; `CustomerMergeService` merges guest stubs; ATRS provides trust profiles, devices, passkeys, recovery cases, disputes, consent, security policies, audit and notifications (`11_Atrs/vanan-atrs/src`). The interaction layer does not yet consistently use ATRS as its canonical continuity/permission source.
11. **Business workspace exists as ShopERP, but it is ERP-first rather than interaction-first.** ShopERP already has ShopInbox (`/community/messages`), booking administration, orders, customer lists, Tenant AI admin, notifications, fraud review and many operational pages. Missing are a cross-module work queue, assignment/SLA semantics for conversations, role-adaptive workspace composition, and a long-term Relationship Center separate from the inbox.

### 0.2 What is genuinely missing

1. **A product analytics/event schema.** Metering exists and now carries KPI-oriented events (`conversation.started`, `conversation.handoff`, `conversation.action`, `concierge.chat`), but metering is not a full interaction analytics model. There is no verified `InteractionEvent`/analytics schema with actor, role, industry, source surface, correlation/conversation/session refs, outcome and consent metadata as required by reference doc 05 section 8.
2. **Relationship Center as a long-term relationship object/view.** `my-stores` is close but narrower: it unions orders and loyalty balances by device. It is not a relationship graph covering conversations, bookings, tasks, suppliers/CTV, experts and organizations independent of transactions.
3. **Industry Experience Template system.** `StorefrontVertical` is only a label/preset mechanism with six values (`General`, `Fnb`, `BeautySpa`, `ProfessionalService`, `Technology`, `Retail`) in `1_Shared/Domain/Aggregates/TenantAggregate/StorefrontVertical.cs` and `5_WebApps/KhachLink/Models/StorefrontLabels.cs`. It does not model 7 industries x 5 experience templates, capabilities, workflows, compliance constraints, or role-specific composition.
4. **Hotel, tourism, education domain primitives.** No verified `RoomType`, stay inventory, rate plan, tour package, trip plan, course, class, enrollment, tutor, curriculum or lesson entities/controllers were found.
5. **Health-specific controls.** Generic booking/chat can support wellness appointments, but there is no verified healthcare consent model, sensitive-data retention policy, expert credential model, medical disclaimer boundary, or clinic-specific audit/access model.
6. **Content moderation, report/block, community groups and public Q&A.** Fraud review exists for economic abuse, but it is not user-generated content moderation. No verified `ContentReport`, `ModerationCase`, `BlockedUser`, community group, local Q&A, or class/travel community surface was found.
7. **Jobs/task marketplace and supplier/CTV workspace.** `RealtimeSubjectType.JobApplication` is explicitly reserved with comment "no entity exists yet" (`1_Shared/Domain.cs` lines 5192-5193). Supplier fields appear in stale migration snapshots, but no current supplier marketplace/profile/collaboration domain was found. Existing CTV support means Salesman/Shipper community commerce roles, not a general supplier/partner workspace.
8. **Notification consent, preference, frequency caps and centralized proactive orchestration.** In-app notification center and web-push primitives exist, but consent/preferences/frequency policy and a unified cross-tenant proactive outreach service do not.
9. **Moderated multi-party/department workflows.** Current chat is primarily customer/guest-to-shop and order/shipper. Hotel multi-department, education class roles, healthcare expert teams and supplier collaboration require new participant/permission semantics even though the table model is extensible.

### 0.3 What should not be rebuilt

Do **not** create a new Conversation Core, a parallel Unified Inbox, a new booking engine, a new AI chat service, a new voice/video service, or a new community commerce ledger. The correct direction is consolidation and extension:

- Extend the existing `Conversation`/`ConversationParticipant` model only when a real subject/role requirement appears.
- Keep vanan-ai as AI bounded context; use the approved Bridge seam rather than copying AI transcripts into human threads.
- Reuse the existing booking domain for appointments/services; introduce industry-specific resource types only when appointment booking cannot represent the business reality.
- Reuse ShopERP/KhachLink/UI.Platform surfaces and build template/configuration composition rather than duplicated frontends.
- Reuse metering for cost/quota and KPI event emission, but add product analytics separately rather than overloading financial metering.

---

## 1. Codebase inventory (Deliverable A)

### 1.1 Deployment/service units

| Unit | Evidence | Role in this assessment | Status |
|---|---|---|---|
| Gateway | `2_Gateway/VanAn.Gateway.csproj`, controllers under `2_Gateway/Controllers`, compose service `gateway` in `docker-compose.yml`/`docker-compose.gateway.yml` | Public API edge, order creator, realtime HTTP/SignalR surface, concierge facade, PG access | **Verified** |
| CoreHub | `3_CoreHub/VanAn.CoreHub.csproj`, services under `3_CoreHub/Services` | In-process domain/application services used by Gateway/ShopERP | **Verified** |
| Gateway PostgreSQL | EF migrations in `3_CoreHub/Infrastructure/Migrations`; `VanAnDbContext` | Source of truth for orders, accounting, tenants, conversations, booking, notifications, community commerce | **Verified** |
| ShopERP | `5_WebApps/ShopERP`, compose service `shoperp` | Owner/staff workspace, tenant SQLite business data, operational pages, booking admin, push subscription host | **Verified** |
| KhachLink | `5_WebApps/KhachLink`, Blazor WASM PWA | Customer/guest/CTV surface, storefront, inbox, orders, booking, missions, security/recovery | **Verified** |
| Directory | `5_WebApps/Directory`, `docker-compose.directory.yml` | Public directory/SSR discovery surface; concierge mount exists per I3 | **Verified** |
| vanan-ai | `9_TenantAI/vanan-ai`, `docker-compose.tenantai.yml` | Tenant AI and concierge orchestration, knowledge pipeline, AI sessions/messages, policy/retrieval/metering | **Verified** |
| vanan-voice | `10_Voice/vanan-voice`, `docker-compose.voice.yml` | 1:1 voice/video signaling, TURN credentials, call state/metering/metrics | **Verified** |
| ATRS | `11_Atrs/vanan-atrs`, `docker-compose.atrs.yml` | Account trust, devices/passkeys, recovery, disputes, security policies, audit, notifications | **Verified** |
| vanan-metering | `8_Metering`, `docker-compose.metering.yml` | Wallet/quota/rate-card/usage event ingestion | **Verified** |
| NATS/Seq/Redis/Postgres | compose files | Async delivery, observability, caching/infrastructure | **Verified** |

### 1.2 Interaction/conversation inventory

| Capability | Evidence | Notes |
|---|---|---|
| Generic subject model | `RealtimeSubjectType` in `1_Shared/Domain.cs` lines 5172-5198 | Order/Delivery/Shop exist; Shipment/JobApplication/Ticket/Custom are reserved but mostly not implemented as business entities. |
| Conversation entity | `Conversation` in `1_Shared/Domain.cs` lines 5269-5390 | Generalized by `SubjectType`/`SubjectId`; per-customer shop threads use unique `(TenantId, SubjectType, SubjectId, CustomerId)` in `ConversationConfiguration.cs` line 32. |
| Participants | `ConversationParticipant` in `1_Shared/Domain.cs` lines 5463-5508 | N-party table with `ParticipantId`, `RoleCode`, `IsActive`. |
| Messages | `Message` in `1_Shared/Domain.cs` lines 5509-5560 | `ConversationId`, `SenderId`, `Content`, `SentAt`, `IsRead`; no retention/expiry field. |
| Messaging service | `3_CoreHub/Services/RealtimeMessagingService.cs` | Ensures conversations/participants, sends messages, emits KPI metering, records action links. |
| Participant authorization | `IRealtimeParticipantAuthorizer`, `OrderRealtimeAuthorizer`, `ShopRealtimeAuthorizer`, `RealtimeAuthorizerLookup` | Default-deny for unregistered subjects; Shop customer access is public but privacy is enforced through filtered history and per-user pushes. |
| Realtime HTTP | `RealtimeController.cs` | `/api/realtime/conversations/messages`, `/conversations/{subjectType}/{subjectId}`, `/shop/conversations`, `/my/conversations`, mark-read, action links, location. |
| SignalR | `2_Gateway/Hubs/MessagingHub.cs`, `TrackingHub.cs`, `ChatHub.cs` | Fan-out to shared subject and per-user groups. |
| Rate limiting | `[EnableRateLimiting("realtime-public")]` on `RealtimeController` line 34 | 60 req/min per identity partition per project state/I2. |
| Shop inbox | `GET /api/realtime/shop/conversations`; ShopERP `/community/messages` | Staff/owner operational inbox. |
| Customer inbox | `GET /api/realtime/my/conversations`; KhachLink `/inbox/{id}` | Cross-tenant aggregation by participant/device identity in one Gateway PG. |
| AI-human handoff link | `Conversation.ExternalRef`, `ai-session:{sid}` | Link-not-copy bridge; staff fetch AI context on demand. |
| Conversation action attribution | `ConversationActionLink`, `RecordActionLinkAsync`, `/actions` endpoint | Booking-only v1; **Verified-in-worktree / release not confirmed**. |

### 1.3 AI inventory

| Capability | Evidence | Notes |
|---|---|---|
| AI sessions | `9_TenantAI/vanan-ai/src/VanAn.TenantAi.Domain/ConversationSession.cs` | TenantId + client-supplied SessionId + Channel + metadata; no user identity. |
| AI messages | `ConversationMessage.cs` | Caller-supplied MessageId idempotency, role/content/intent/product refs/source ids/confidence/refusal/degraded/token counts, 90-day expiry. |
| Tenant chat API | `9_TenantAI/vanan-ai/src/VanAn.TenantAi.Api/Program.cs` lines 180-249 | `/v1/chat`, session messages, admin preview. |
| Concierge API | `Program.cs` line 251; `ConciergeService.cs` | Cross-tenant concierge under platform pseudo-tenant; degrade fallback. |
| Public Gateway AI | `PublicTenantAiController.cs` | `/api/public/tenant-ai/chat`, widget config/search/session messages; `tenant-ai-public` rate limiting. |
| Public concierge | `ConciergeController.cs` | `/api/public/concierge/chat`, widget config/session resume; deterministic public search candidates; sanitization; platform tenant metering. |
| Knowledge pipeline | `KnowledgeIngestService`, `KnowledgeRetriever`, `KnowledgeExtractor`, `PolicyEngine`, `IntentRouter` | Public/approved chunk boundaries tested in threat suite. |
| Tenant AI admin | ShopERP `/admin/tenant-ai*` pages | Knowledge, policy, profile, conversations, usage. |
| Tests | `9_TenantAI/vanan-ai/tests/VanAn.TenantAi.Tests` | Includes ThreatSuite T1/T2/T3/T4/T5/T7/T10 and `ConciergeServiceTests`. |

### 1.4 Booking/service inventory

| Capability | Evidence | Notes |
|---|---|---|
| Public booking flow | `PublicBookingController.cs` | entry, QR, services, availability, create, status, cancel. |
| Tenant booking administration | `TenantBookingController.cs` | queue, create/confirm/reject/assign/change/check-in/start/complete/no-show/cancel, staff, services, schedules, deposits, QR channels, commission ledger. |
| Booking domain | `BookingTenantConfig`, `AppointmentOffering`, `Booking`, `BookingItem`, `BookingStaffAssignment`, `BookingEvent`, `PaymentTransaction` | Rich state machine and audit event store. |
| KhachLink booking pages | `/booking/{QrToken}`, `/confirm`, `/time`, `/note`, `/booking/status/{Code}` | Customer flow. |
| ShopERP booking pages | `/booking/queue`, `/calendar`, `/services`, `/staff`, `/schedules`, `/availability`, `/config`, `/qr-channels`, `/deposits`, `/commission` | Owner/staff workspace. |
| Tests | `6_Tests/VanAn.Core.Tests/Booking/*`, `VanAn.ShopERP.Tests/Components/Booking/BookingPagesTests.cs` | Strong domain/service/page coverage. |

### 1.5 Commerce/community/loyalty inventory

| Capability | Evidence | Notes |
|---|---|---|
| Catalog/discovery | `CatalogController` `/api/catalog/recommended`, `/search`; `TenantsController`/tenant search service | Public search anti-drift uses `ITenantSearchService`. |
| Ordering | `PublicOrdersController` post/checkout/get; `CustomerOrdersController` list/status | Gateway order creator mode. |
| Storefront | KhachLink `/store/{Slug}`, `/store/by-id/{TenantId}` | Products/services/cart/AI/human chat/voice entry. |
| Loyalty | `LoyaltyController`, `InternalLoyaltyController`, alliance wallet services/pages | Points/wallet/redemption/referrals. |
| Missions | `Mission`, `MissionCompletion`, `MissionsController`, KhachLink `/missions` | Loyalty gamification, not jobs marketplace. |
| Community commerce | `CommunityController` role/nearby orders/delivery/chat/location/wallet/referral endpoints | Customer-shipper-salesman economic flows. |
| Verification | `CollaboratorVerificationController`, KhachLink `/collaborator-verification` | SMS/deposit verification for collaborators. |
| Fraud review | `FraudFlag`, `FraudReviewService`, `FraudFlagController`, ShopERP fraud pages | Economic abuse moderation, not content moderation. |
| Membership/HTX | Membership controllers/pages and membership aggregate | HTX membership workflows exist but need separate detailed assessment before community expansion. |

### 1.6 Notifications/push inventory

| Capability | Evidence | Notes |
|---|---|---|
| Owner in-app notifications | `TenantNotification`, `NotificationCenterService`, `/api/v1/notifications/owner*` | Categories include OrderStatus, Loyalty, Promotion, Gift, System, Security, Chat, Booking. |
| Customer in-app notifications | `PushNotificationDelivery` extended as inbox record; `/api/v1/notifications/customer*` | PG-backed in-app inbox. |
| Web push subscriptions | `PushSubscription` in `1_Shared/Domain.cs` lines 1662+, ShopERP `NotificationsController` `/api/notifications/push/subscribe` | Stored in ShopERP SQLite per current wiring. |
| Push sending | `3_CoreHub/Services/PushNotificationService.cs` | WebPush/VAPID, order/loyalty/campaign sends, delivery records. |
| Click tracking | KhachLink `wwwroot/service-worker.js` `notificationclick`, `/api/notifications/push/track` | Delivery click status exists. |
| Realtime badge | NotificationCenter publishes `vanan.cloud.notification.created`; ShopERP bell polling/NATS path verified in project state | Customer shop-reply push hook remains incomplete per baseline report. |
| Consent/preferences/frequency | Not found | **Gap**. |

### 1.7 Identity/trust inventory

| Capability | Evidence | Notes |
|---|---|---|
| Guest/device continuity | `X-Customer-Device-Id` accepted by realtime/order/customer endpoints | Random GUID security-through-unguessability; not strong identity. |
| Customer token/OTP | `CustomerIdentityController` forwards OTP send/verify/me/upgrade | ShopERP is actual implementation. |
| Guest-to-login merge | `3_CoreHub/Services/CustomerMergeService.cs` | Merges guest stubs by device into login customer, migrates points/community data. |
| Identity levels | `IdentityLevel` in `1_Shared/Domain.cs` lines 851-871 | Guest/Social/Verified/Full/DeviceVerified plus rank mapping. |
| ATRS trust/recovery | `11_Atrs/vanan-atrs/src` | TrustSubject, links, devices, passkeys, recovery, disputes, evidence, policies, audit, notifications. |
| Passkey login | `PasskeyLoginController`, ATRS project state | Deployed/RV passed per project state. |
| Interaction-layer integration | Partial | Realtime still resolves token/device/staff locally; canonical trust linking is not fully unified. |

### 1.8 UX inventory

Reusable UI evidence:

- `UI.Platform/Components/Ai/AiChatWidget.razor` — tenant AI widget and handoff mode.
- `UI.Platform/Components/Realtime/RealtimeChatPanel.razor` — human chat panel with voice/video entry.
- `UI.Platform/Components/Realtime/VoiceCallPanel.razor(.cs/.css)` and `VoicePresencePanel` — call UI.
- `UI.Platform/Components/Composite/VanAnPublicSearchBar.razor` and `VanAnDidYouMeanChip` — mandated public search components.
- KhachLink routes: `/`, `/stores`, `/products`, `/store/{Slug}`, `/a/{Slug}`, `/profile`, `/inbox/{id}`, `/my-orders`, `/order-tracking/{id}`, `/booking/*`, `/missions`, `/community/*`, `/security/*`, `/recovery/*`.
- ShopERP routes: `/community/messages`, `/booking/*`, `/admin/tenant-ai/*`, `/admin/community/*`, `/admin/*`, orders/customer/inventory/finance pages.

Test inventory evidence:

- Realtime: `6_Tests/VanAn.Core.Tests/Realtime/MyConversationsI1Tests.cs`, `RealtimePlatformP2/P3Tests`, `RealtimeControllerP3Tests`, `VoiceCallCoordinatorTests`, `VoicePresencePanelTests`, `ConversationActionI4Tests.cs` (worktree).
- Booking: `6_Tests/VanAn.Core.Tests/Booking/*` plus ShopERP booking page tests.
- Community: `6_Tests/VanAn.Core.Tests/Community/*`, integration tenant community tests.
- Notifications/push: `NotificationCenterServiceTests`, `PushNotificationFanOutTests`, `NotificationHooksTests`.
- AI: `VanAn.TenantAi.Tests` including threat suite and concierge tests.
- Voice/video: 13 test files under `10_Voice/vanan-voice/tests`; project state records 100/100 at video MVP hardening point.

---

## 2. Capability gap matrix — foundation capabilities (Deliverable B)

Status key: **E** existing/reusable, **P** partial/incomplete, **M** missing, **C** conflicting/incorrect or duplicate-risk, **D** decision required.

| Foundation capability | Status | Evidence | Gap/risk | Confidence |
|---|---:|---|---|---|
| Guest continuity | P | Device header accepted in `RealtimeController`, `CustomerOrdersController`, `CommunityController`; `IdentityLevel`; `CustomerMergeService` | DeviceId is spoofable if guessed; cross-device continuity depends on upgrade/recovery; interaction layer not fully ATRS-canonical | High |
| Identity recovery/trust | P/E | ATRS domain/controllers: passkeys, devices, recovery, disputes, policies, audit | Strong service exists, but product experience and interaction permissions are not uniformly integrated | High |
| Conversation/participant/messaging | E | Domain + RealtimeMessagingService + RealtimeController + SignalR | No reason to rebuild; subject semantics need care for new multi-party uses | High |
| Unified customer inbox | E/P | `/api/realtime/my/conversations`, `/inbox/{id}` | Inbox exists; pagination currently `.Take(50)` after in-memory ordering, no cursor protocol; no separate relationship semantics | High |
| Shop/business inbox | E/P | `/api/realtime/shop/conversations`, ShopERP `/community/messages` | No assignment, SLA, state, team/department queue, workload routing | High |
| AI tenant assistant | E | vanan-ai chat/knowledge/policy/intent stack | Industry-specific policy packs and grounding rules not yet formalized | High |
| Cross-tenant concierge | E/P | `ConciergeController`, vanan-ai `/v1/concierge/chat` | Deterministic candidate-first design is good; recommendation fairness/explainability and industry-aware ranking undecided | High |
| AI-human handoff | E/P | `Conversation.ExternalRef`, `ai-context` endpoint | Bridge implemented; consent semantics and selective context sharing need product decision; no customer-visible transcript control | High |
| Conversation-to-action | P | `ConversationActionLink` + endpoint + tests in worktree | Booking-only; I4 uncommitted/not release-confirmed; order/ticket/job/task actions absent | High |
| Notification in-app | E | TenantNotification/PushNotificationDelivery + notification APIs | Shop-to-customer reply notification hook incomplete; taxonomy/consent/frequency missing | High |
| Web push reachability | P | PushSubscription, PushNotificationService, service worker click tracking | Subscription storage/sending appears ShopERP-centric; multi-VPS/cross-tenant proactive path and VAPID prod reachability need RV verification | Medium-High |
| Relationship Center | P | `CustomerStoresController` `/api/customers/my-stores`, `MyStoresService` | Transaction/loyalty union only; no generalized relationship graph or interaction timeline | High |
| Permission/membership | P | JWT tenant policies, booking staff roles, CommunityRole, membership/HTX | No generic cross-industry membership/capability model for experts/suppliers/departments/classes | Medium-High |
| Audit | P | `BookingEvent`, ATRS audit, audit trail controller | No unified interaction audit for handoff/context views/inbox access across all surfaces | Medium-High |
| Moderation/report/block | M/P | FraudFlag review exists | Fraud moderation only; no UGC content reports, block user, hide content, moderator queue semantics | High |
| Community commerce | E/P | CommunityController/domain roles/delivery/wallet/referrals | Strong economic backend; no public community/group/Q&A layer | High |
| Jobs/tasks | M | `RealtimeSubjectType.JobApplication` reserved; no entity | No job posting/application/task marketplace domain | High |
| Supplier/CTV partner | P/M | Salesman/Shipper roles, verification, commission/wallet | No supplier profile, sourcing/quote collaboration, partner workspace | High |
| Interaction analytics | M/P | Metering usage events and KPI mapping | No analytics schema with actor/role/industry/source/correlation/outcome/consent; denominator for initiation undefined | High |
| Feature flags/tenant config | E/P | `ShopFeatureSettingsDto`, booking config, vertical labels, feature flags | Fragmented across multiple settings systems; no unified capability/template manifest | High |
| Rate limiting/abuse controls | E/P | `realtime-public`, `tenant-ai-public`, `concierge-public` | Good baseline; spam/abuse policy for actions, push, community content still needed | High |

---

## 3. Industry experience matrix — 7 industries x 5 templates (Deliverable B continued)

This matrix evaluates whether the **business capability and experience** exists today. It does not require all five templates for every tenant; the reference pack explicitly says templates are optional.

### 3.1 F&B

| Template | Status | Evidence | Gap/conflict |
|---|---:|---|---|
| Food Discovery | E/P | `/stores`, `/products`, `/store/{Slug}`, catalog search/recommended, vertical Fnb labels | Location/context/personalized ranking is partial; action cards shipped but need KPI validation |
| Conversational Menu | E/P | Tenant AI chat, product knowledge, storefront AI widget, Fnb chips/labels | Must ensure answers use actual catalog/approved knowledge; no dietary/allergen structured model |
| Order & Table | E/P | Cart/checkout/orders, QR table number support (`QR_TableNumber_Enabled`), order tracking | Table reservation as a booking resource is not explicit; generic booking can represent appointment but not table inventory/turns |
| Restaurant Community | P/M | campaigns, loyalty, missions, fraud controls | Reviews/Q&A/events/moderation missing |
| Restaurant Workspace | E/P | ShopERP orders/kitchen/booking/inbox/customer pages | Interaction-first unified work queue/SLA missing |

### 3.2 Health / wellness

| Template | Status | Evidence | Gap/conflict |
|---|---:|---|---|
| Health Discovery | P | Tenant search/storefront/service labels can represent clinics/wellness | No verified practitioner/credential/specialty model |
| Expert Consultation | P | AI/human chat/voice/video, booking | No medical disclaimer/scope policy, expert role model, sensitive-data boundary |
| Appointment & Care | E/P | Booking engine strong for appointments | Care plans, intake forms, preparation instructions, clinical retention/access policy missing |
| Health Education | P | Knowledge documents/content can be ingested; campaigns/pages exist | No editorial review/claims control or education content type |
| Clinic Workspace | P | ShopInbox/booking/staff/admin pages | No department triage, sensitive-data audit, role-based clinical workspace |

### 3.3 Consumer goods / retail

| Template | Status | Evidence | Gap/conflict |
|---|---:|---|---|
| Product Discovery | E | `/products`, catalog search, product cards, storefront, Retail labels | Strongest existing vertical |
| AI Shopping Assistant | E/P | Tenant AI product knowledge/chat | Comparison/recommendation explainability and structured variants need verification |
| Social Shopping | P/M | campaigns/social hub/referrals/missions | Reviews, Q&A, UGC and moderation missing |
| Reorder & Loyalty | E/P | order history, loyalty, alliance wallet, redemption | Dedicated one-click reorder flow not verified |
| Brand/Seller Workspace | E/P | ShopERP product/order/customer/loyalty/admin pages | Seller analytics/interaction-centric cockpit incomplete |

### 3.4 Spa / beauty

| Template | Status | Evidence | Gap/conflict |
|---|---:|---|---|
| Beauty Discovery | E/P | BeautySpa labels, service catalog/storefront/search | Strong reuse case |
| Treatment Consultation | E/P | AI/human chat/voice/video + booking | Intake/consent/contraindication capture missing |
| Visual Service Catalog | E/P | `AppointmentOffering`, storefront service section, images/products | Package/liệu trình metadata is limited |
| Appointment & Membership | E/P | Booking staff/time/deposits + loyalty/membership primitives | Package usage/session redemption not verified |
| Spa Workspace | E/P | Booking queue/calendar/staff/schedules/inbox | Aftercare/relationship timeline missing |

### 3.5 Hotel / hospitality

| Template | Status | Evidence | Gap/conflict |
|---|---:|---|---|
| Stay Discovery | P | Generic tenant/store discovery | No room/rate/amenity/availability model |
| Booking Experience | P/M | Appointment booking can reserve time slots | No multi-night stay inventory, room type, occupancy, rate plan, check-in/check-out semantics |
| Digital Concierge | P | Cross-tenant/tenant AI concierge, human handoff, voice/video | Needs hotel knowledge/policy and department routing |
| In-stay Experience | M/P | Generic support chat could be reused | No room-stay context, service request workflow, department queue/status |
| Hotel Workspace | P/M | ShopERP operational workspace | No multi-department inbox/assignment/property operations model |

### 3.6 Tourism / travel

| Template | Status | Evidence | Gap/conflict |
|---|---:|---|---|
| Travel Discovery | P | tenant/product discovery can surface operators/activities | No destination/activity taxonomy |
| AI Trip Planner | P/M | concierge/tenant AI can converse | No itinerary object, date/budget/location constraints, editable plan persistence |
| Local Experience | P | booking/order/service offerings can sell activities | No guide/vehicle/resource scheduling or multi-party coordination |
| Travel Community | M | none found beyond economic community backend | No destination Q&A/groups/events/moderation |
| Travel Operator Workspace | P/M | generic orders/bookings/inbox | No itinerary, party, supplier coordination, manifest or multi-partner workflow |

### 3.7 Education

| Template | Status | Evidence | Gap/conflict |
|---|---:|---|---|
| Learning Discovery | P | generic catalog/service discovery | No course/class/teacher taxonomy |
| AI Learning Assistant | P | AI chat/knowledge retrieval | No learner level/progress/pedagogy boundary or education content model |
| Tutor Interaction | P | chat/voice/video + booking appointments | No tutor role/classroom membership model |
| Class Community | M | no class/group community found | Membership/role-scoped group conversation and moderation missing |
| Education Workspace | P/M | generic booking/inbox/admin | No student/class/lesson/parent communication workspace |

### 3.8 Duplicate/conflict risks across industries

| Risk | Evidence | Assessment |
|---|---|---|
| Multiple catalogs: products vs appointment offerings | Products live in ShopERP SQLite; `AppointmentOffering` in Gateway PG; `IsSellable` bridges some direct-sale cases | **Decision Required**: unified sellable-item abstraction or explicit bounded context ownership per industry. Avoid a third catalog. |
| Vertical labels vs industry templates | `StorefrontVertical` has 6 enum values and UI label presets only | Do not mistake this for the 7x5 template system. Extend/replace carefully with a capability manifest. |
| Missions vs jobs/tasks | `Mission` is loyalty gamification | Do not reuse `Mission` as a job marketplace entity without product/domain redesign. |
| Fraud moderation vs content moderation | `FraudFlag` targets economic abuse | Do not overload it for UGC report/block without separate content semantics. |
| Inbox vs Relationship Center | `/inbox` and `/my-stores` exist but serve different needs | Keep separate as reference doc 05 section 4 requires; do not merge into one overloaded page. |

---

## 4. Architecture review and ADR (Deliverable C + Deliverable 3)

### 4.1 Verification of existing conversation architecture

**Verified:** the generalized conversation architecture already exists.

- Subject abstraction: `RealtimeSubjectType` (`Order`, `Delivery`, `Shop`, `Shipment`, `JobApplication`, `Ticket`, `Custom`).
- Party abstraction: `ConversationParticipant` with role codes (`Customer`, `Guest`, `Shop`, `Shipper`).
- Message persistence: `Message` with read state.
- Authorization extensibility: keyed `IRealtimeParticipantAuthorizer`, default-deny when no authorizer is registered (`RealtimeAuthorizerLookup`).
- Tenant scoping: every conversation row carries `TenantId`; service queries use explicit tenant/subject rather than ambient filters because Gateway serves cross-tenant customer aggregation.
- Idempotency/race control: conversation ensure uses a unique index and re-reads the winner after a race; action links dedupe through unique `(ConversationId, ActionType, ActionRef)`.
- KPI hooks: metering events fire-and-forget and do not block business writes.

**Conclusion:** no new Conversation Core or database is justified. New work should add subject resolvers/authorizers/entities only where the business object is missing.

### 4.2 ADR: AI-human conversation and Unified Inbox

**Decision:** adopt **Bridge-first with bounded federated read**.

This is a refinement, not a reversal, of the approved I0 Bridge decision in `docs/AI/tasks/interaction_ecosystem/i0_ai_human_seam.md`.

- Canonical relationship/interaction inbox remains the human `Conversation` store in Gateway PG.
- AI-only sessions remain in vanan-ai and do not appear in the customer relationship inbox.
- When handoff occurs, the human conversation stores `ExternalRef = "ai-session:{sid}"`.
- Staff may fetch the linked AI session on demand through a tenant-ownership-checked endpoint. This is a **bounded federated read**, not an inbox-wide federation.
- AI messages are not copied into the human thread automatically.

**Why not full Federated Read?** AI `ConversationSession` has no user identity, uses client-supplied SessionId, expires after 90 days, and lacks read/unread semantics. Inbox-wide federation would require schema and identity propagation through multiple systems and create a dual failure domain. This matches the I0 seam analysis.

**Why not pure Bridge-only?** The shipped implementation already includes staff-side on-demand AI context retrieval. Calling it pure Bridge would under-describe reality. The correct architectural statement is: **Bridge owns the relationship/thread; federation is only an authorized, on-demand context lookup.**

#### Sequence: AI concierge/tenant assistant to human handoff

1. Customer/guest talks to AI through tenant widget or platform concierge.
2. vanan-ai stores `ConversationSession`/`ConversationMessage` under tenant or platform pseudo-tenant.
3. User chooses human contact / sends first human message.
4. KhachLink passes `AiSessionId` into the realtime send path.
5. Gateway validates the session id shape and ensures a per-(shop, customer/guest) `Conversation`.
6. On first creation only, `Conversation.ExternalRef` is stamped with `ai-session:{sid}`; retry/replay does not create a duplicate thread because of the unique `(TenantId, SubjectType, SubjectId, CustomerId)` index.
7. Staff sees the conversation in ShopInbox with `hasAiContext` and can open bounded AI context.
8. Gateway checks staff tenant ownership before fetching vanan-ai session messages; only role/text/time are exposed.
9. Metering emits `conversation.started` and `conversation.handoff` fire-and-forget with hashed sessionRef.

#### Failure behavior

| Failure | Expected behavior | Evidence/gap |
|---|---|---|
| Duplicate handoff retry | Same conversation reused; no duplicate thread | Unique index + race re-read in `RealtimeMessagingService` |
| AI service down during staff context view | Human conversation still works; AI context endpoint returns 503/fail-open UI | `GetShopConversationAiContext` |
| Invalid/malicious AiSessionId | Rejected before stamping | shape validation in `RealtimeController.SendMessage` |
| Concierge upstream down | deterministic fallback answer plus structured public candidates | `ConciergeController` degrade path |
| Metering down | conversation/handoff still succeeds | fire-and-forget in `RealtimeMessagingService` |
| AI session expires after 90 days | relationship thread remains; AI context may become unavailable | retention mismatch must be surfaced in UX/audit |
| Guest upgrades/logs in later | device+user ids both count as "me" for inbox continuity | `MyIds` in `RealtimeController`; deeper merge depends on customer/ATRS flows |

### 4.3 Identity continuity assessment

**Verified:**

- Guest device ids are accepted across order/chat/community/realtime flows.
- `MyIds` includes both user id and device id for customer inbox continuity.
- OTP login/upgrade exists via `CustomerIdentityController` forwarding to ShopERP.
- `CustomerMergeService` merges guest stubs into login accounts and migrates loyalty/community data.
- ATRS provides stronger recovery/trust primitives: passkeys, devices, trust subjects, recovery cases, disputes, policies and audit.

**Gaps/risks:**

- DeviceId remains a client-supplied bearer-like identifier. It should not become strong proof of identity.
- Not all interaction surfaces consistently use ATRS trust links as canonical identity continuity.
- Cross-device continuity depends on explicit login/passkey/recovery, not device fingerprinting.
- Product decisions are needed for when a guest must upgrade for high-risk actions (supplier payout, health data, job applications, video expert consults, community posting).

### 4.4 Tenant isolation, permissions and AI boundaries

**Verified controls:**

- Staff shop access requires JWT tenant id matching shop subject (`ShopRealtimeAuthorizer`).
- Order access checks assigned shipper, conversation participant, order owner or guest device (`OrderRealtimeAuthorizer`).
- Customer inbox uses strict membership: conversation `CustomerId` or active participant row; non-party mark-read/action returns 404.
- Shop conversation history is filtered so a customer sees only their own messages plus shop replies; staff see the full shared operational view.
- AI knowledge retrieval is bounded by approved/public chunks; threat tests exist for cross-tenant access, injection, hallucination, confidential leakage, key leakage and freshness.
- Concierge does not send tenant-internal knowledge upstream; it sends only deterministic public-search candidates after sanitization.
- Platform pseudo-tenant prevents concierge cost attribution to a recommended tenant.

**Gaps:**

- Staff AI context access is tenant-checked but not yet tied to a generalized audit event visible in one compliance trail.
- Multi-party group/department/class/community roles need new authorizers and role codes; the current `Shop` model is intentionally public-write but privacy-filtered and should not be blindly reused for sensitive communities.
- `IgnoreQueryFilters` is deliberate in this architecture, so every new query must explicitly enforce tenant/participant scope. This is acceptable but raises the burden of review/tests.

### 4.5 Community commerce, jobs, supplier/CTV and moderation

**Verified existing:**

- Economic roles: Salesman/Shipper through `CommunityRole`.
- Delivery assignment/tracking/chat and wallet/commission/remittance flows.
- Collaborator verification.
- Fraud detection/review/ban side-effects.
- HTX/membership infrastructure.

**Missing or insufficient:**

- JobPosting/JobApplication entities and workflow.
- Supplier profile, sourcing request, quotation, collaboration workspace.
- Local Q&A, groups, events, class/travel communities.
- User-generated content reports, blocking, hiding, moderator queue and appeal workflow.
- Role semantics for Community/Expert beyond Salesman/Shipper.

### 4.6 Analytics/event instrumentation versus metering

**Verified metering instrumentation:**

- `ai.chat.message`, `ai.chat.degraded`, `ai.embedding.batch` in vanan-ai `MeteringClient`.
- `conversation.started`, `conversation.handoff` in `RealtimeMessagingService`.
- `concierge.chat` in `ConciergeController`.
- `conversation.action` in `RecordActionLinkAsync` (**Verified-in-worktree**).

**Conclusion:** metering is useful for cost, quota and coarse KPI emission, but it is not a substitute for product analytics. It lacks a governed schema for actor role, industry, experience template, surface/component, conversation/action outcome, experimentation/version, consent state and retention class.

**Decision Required:** create a product analytics event contract/ingestion path. Do not store unnecessary PII; use pseudonymous actor references and correlation ids.

---

## 5. UX assessment and template/component reuse map (Deliverable D + Deliverable 4)

### 5.1 Five foundation patterns mapped to current UX

| Pattern | Current reusable UX | Missing/needs composition |
|---|---|---|
| Conversational Discovery | `VanAnPublicSearchBar`, `/stores`, `/products`, store cards, `AiChatWidget`, concierge mounts, `/a/{slug}` | Industry-aware result cards, explainable recommendation, role/context adaptation |
| Service & Booking | KhachLink `/booking/*`, ShopERP `/booking/*`, public booking endpoints | Industry-specific intake, resources, packages, reminders, multi-party workflows |
| Social Commerce | `/store/{Slug}`, cart/checkout, orders, loyalty, campaigns, referrals/missions | Reviews/Q&A/UGC, comparison, shareable content tied to purchasable items, moderation |
| Community & Social Interaction | `/community/nearby-orders`, active deliveries, salesman store/QR/dashboard, delivery tracking/chat | Local Q&A, jobs, supplier collaboration, groups, report/block, privacy/membership controls |
| Business Workspace | ShopERP `/community/messages`, `/booking/*`, orders/customer/admin pages | Unified work queue, assignment/SLA, relationship timeline, role-based template composition |

### 5.2 Reusable components and surfaces

| Existing component/page | Reuse recommendation |
|---|---|
| `AiChatWidget` | Reuse for tenant AI, concierge and industry assistants with config-driven chips/greeting/policy; do not fork per industry. |
| `RealtimeChatPanel` | Reuse for customer-shop, expert, staff and partner conversations; extend participant rendering and action slots. |
| `VoiceCallPanel`/`VoicePresencePanel` | Reuse for voice/video across expert consults, concierge handoff and support; keep industry-neutral. |
| `VanAnPublicSearchBar` + did-you-mean | Mandatory reuse on public discovery surfaces per governance. |
| Storefront `Store.razor` | Best current host for template composition. It already switches labels by `StorefrontVertical`. |
| KhachLink booking pages | Reuse as base appointment flow; add industry steps as configurable modules rather than copies. |
| ShopInbox | Reuse as the operational conversation inbox; add assignment/status/SLA rather than building another inbox. |
| MyStores/Profile/Inbox | Evolve into separate Relationship Center + Inbox experiences. Do not collapse them. |
| Missions/community pages | Reuse economic collaboration flows; do not present them as generic jobs/community content. |

### 5.3 Template/configuration recommendation

**Decision Required but recommended:** implement an **Industry Capability Manifest** rather than copying frontends.

A manifest should define, per tenant/industry:

- enabled foundation patterns;
- terminology/labels/chips/search placeholders;
- catalog type(s) and sellable item semantics;
- booking/resource model;
- required consent/compliance disclosures;
- conversation starter/action types;
- workspace queues and staff roles;
- notification categories/preferences;
- AI policy pack and blocked/allowed advice boundaries.

`StorefrontVertical` can be the seed, but it is insufficient as currently designed. Adding `Health`, `Hotel`, `Tourism`, `Education` enum values alone would only change labels and would create false confidence. The manifest should be data/configuration, with enum values only as stable references.

### 5.4 Role-based UX assessment

| Role | Existing | Gap |
|---|---|---|
| Customer | KhachLink discovery/storefront/cart/booking/inbox/orders/loyalty/security | Relationship Center incomplete; notification preferences missing; cross-device continuity UX fragmented |
| Owner | ShopERP operational/admin pages, ShopInbox, booking, TenantAI admin | Interaction-first cockpit, unified queues, exception/SLA view, template configuration UX missing |
| Staff/Operator | Kitchen/booking/staff schedule and order workflows; some inbox access | No generalized assigned work queue; inbox is owner-centric in places; role-adaptive mobile workspace incomplete |
| Supplier/CTV/Partner | Salesman/Shipper/CTV community commerce pages, verification, wallet/commission | Supplier/partner profile, opportunity inbox, quotes, collaboration threads, trust/reputation missing |
| Community/Expert | Limited to community commerce participation and fraud/verification | No expert profile, group membership, answer/reputation workflow, moderated community contribution surface |

---

## 6. Security and failure analysis (Deliverable E + Deliverable 5)

### 6.1 Threat model

| ID | Threat/failure | Existing control | Residual gap / required test |
|---|---|---|---|
| T-A1 | Cross-tenant inbox leakage | Strict participant filter in `/my/conversations`; 404 for non-party mark-read/action | Add negative tests for token/device combinations and cross-tenant enumeration |
| T-A2 | Staff accesses another tenant's AI context | `ai-context` checks `conv.TenantId == staff tenant` | Add integration test for forged staff JWT/tenant mismatch and platform-session retry |
| T-A3 | AI tenant-scope violation | Public/approved knowledge predicate, concierge deterministic candidates, threat tests | Test industry-specific policy packs once introduced |
| T-A4 | Prompt injection through tenant-controlled public text | Gateway sanitize + upstream sanitize; structural chars stripped | Test malicious store/product names in concierge prompt path |
| T-A5 | Guest identity spoofing | GUID unguessability; token upgrade path | Document residual risk; require stronger identity for high-risk actions; never allow deviceId change via inbox APIs |
| T-A6 | Handoff duplicate threads | Unique conversation key + race re-read | Concurrency test for simultaneous first messages with same AiSessionId/device |
| T-A7 | Handoff transcript overexposure | Link-not-copy; staff-only on-demand minimal role/text/time | Product decision on customer consent/visibility; audit staff context reads |
| T-A8 | Duplicate action links / KPI poisoning | Unique `(ConversationId, ActionType, ActionRef)`; verify booking exists under tenant | Test fake refs, cross-tenant refs, repeat submit, concurrent submit |
| T-A9 | Conversation spam/abuse | `realtime-public` 60 rpm, length caps | Add per-surface abuse heuristics and staff block/report path |
| T-A10 | Notification spam | In-app idempotency by reference; push subscriptions | Missing consent/preferences/frequency caps/quiet hours; test opt-out enforcement |
| T-A11 | Push unreachable or stale subscription | PushSubscription active/expiry, click tracking, WebPush errors logged | Need production reachability RV, expired subscription cleanup, multi-device tests |
| T-A12 | vanan-ai outage | Concierge degrade fallback; staff AI context 503; human chat unaffected | E2E degrade test; verify no AI data appears in human thread |
| T-A13 | metering outage | Fire-and-forget metering does not block conversation/action | Test business write succeeds when metering unavailable |
| T-A14 | partial PostgreSQL/NATS failure | Existing async/order architecture; notification hooks fail-safe | Need chaos/failure matrix for handoff/action/inbox/read state |
| T-A15 | UGC abuse in future community | FraudFlag only for economic abuse | Must build content report/block/moderator queue before opening public community posting |
| T-A16 | Sensitive health data exposure | None specific | Must not pilot health until data classification, consent, access audit and retention policy are approved |
| T-A17 | Recommendation manipulation/favoritism | deterministic public search candidate ordering | Need ranking policy/explainability and anti-gaming metrics for concierge |
| T-A18 | Privacy in shared Shop thread | customer sees own + shop replies; staff sees operational thread | Regression test every change to fan-out/history filter |
| T-A19 | Video/voice abuse or cost | call feature toggles, metering keys, identity gates | Guest video policy, rate-card seeding, TURN bandwidth caps need operational decision |
| T-A20 | retention mismatch | AI messages expire 90 days; human messages do not | Product decision: disclose, link expiry UX, retention classes per industry |

### 6.2 Test plan

#### Unit/domain tests

- Conversation ensure race/idempotency, externalRef first-write behavior, participant add/reactivate.
- ConversationActionLink validation, dedupe, system message semantics (**already present as `ConversationActionI4Tests.cs` in worktree; expand if needed**).
- Booking state transitions, deposit/payment facts, staff assignment eligibility.
- Vertical/template manifest validation once introduced.
- Notification preference/frequency policy once introduced.

#### Integration/API tests

- `/my/conversations` cross-customer/cross-tenant isolation and pagination/cursor behavior.
- mark-read and action endpoints return 404 for non-party without leaking existence.
- AI context endpoint tenant mismatch, missing externalRef, AI service failure, concierge platform tenant fallback.
- Concierge public endpoints: rate limit, injection-shaped tenant names, degrade fallback, no internal knowledge leakage.
- Booking public/tenant flow end-to-end including cancellation/reschedule/deposit.
- Push subscribe/unsubscribe/track and expired/invalid subscription behavior.

#### Authorization/security tests

- JWT role/tenant mismatch matrix for ShopERP and Gateway endpoints.
- Guest device only vs customer token vs customer+device continuity.
- Unregistered `RealtimeSubjectType` remains default-deny.
- New subjects (Ticket/JobApplication/Custom) cannot be accessed before authorizer registration.
- AI retrieval cross-tenant and confidential document tests must remain in vanan-ai threat suite.

#### E2E/runtime verification

- Customer starts AI chat -> handoff -> human thread -> staff sees AI context -> no transcript copied into thread.
- Customer starts from product/store card -> conversation -> booking -> action link/system message -> both inboxes update.
- Shop reply -> customer notification/inbox unread -> deep link into correct thread.
- Offline/poor network: message send failure, retry, duplicate prevention, read-state reconciliation.
- Video/voice regression after any chat participant/authorization change.

#### KPI/data quality tests

- Every KPI event has idempotency key and does not duplicate on retry.
- `conversation.action` cannot be emitted for fake/cross-tenant booking refs.
- Analytics events contain no raw PII or secrets; schema validation rejects unknown required enum values.

---

## 7. Phased roadmap with dependencies, gates, effort and KPIs (Deliverable F + Deliverable 6)

Effort units are rough engineering-week ranges for a small team, not commitments. They assume reuse rather than greenfield builds.

### 7.1 Reconciliation with existing roadmap

The reference pack's Phase 0-6 closely maps to the already-approved Interaction Ecosystem waves:

| Reference pack phase | Existing wave/status | Assessment |
|---|---|---|
| Phase 0 assessment | I0 done; this document extends it to industry/template scope | Do not restart |
| Phase 1 inbox/relationship | I1 inbox shipped; Relationship Center still partial | Finish relationship separation/hardening |
| Phase 2 contextual entry points | I2 shipped | Measure before redesigning IA |
| Phase 3 concierge/handoff | I3 shipped | Harden consent/audit/analytics |
| Phase 4 conversation-to-action | I4 implemented in worktree, not release-confirmed | Finish/release booking action first; then expand action types |
| Phase 5 economic community | Backend exists; community interaction layer missing | Requires jobs/supplier/moderation decisions |
| Phase 6 proactive/push/voice/video | Voice/video already shipped; proactive consent/preferences missing | Re-scope Phase 6 around proactive/orchestration rather than media baseline |

### 7.2 Proposed phases

#### Phase 0 — Decision gate and repository hygiene (must-have foundation)

Scope:
- Review this assessment with product owner.
- Decide open questions in section 8.
- Finish/commit/deploy or explicitly roll back the current I4 worktree implementation.
- Reconcile `project_state.md` with actual I4 status.

Dependencies: none.
Effort: 0.25-0.5 week.
Measurable outcome: approved decision log; main branch clean and consistent.
Go/no-go gate: no implementation of industry expansion until I4 release state and analytics decision are resolved.

#### Phase 1 — Interaction foundation hardening (must-have)

Scope:
- Cursor/pagination and scale hardening for `/my/conversations` and shop inbox.
- Shop-to-customer reply notification hook and deep links into threads.
- Read/delivery states and failure recovery UX.
- AI context access audit and handoff consent copy/UX decision.
- Production verification of push reachability and subscription cleanup.
- KPI baseline refresh after I2/I3/I4.

Dependencies: Phase 0.
Effort: 2-4 weeks.
Risks: touching realtime fan-out can regress privacy; must run authorization tests.
Measurable outcomes:
- Human Connection Rate above current 7.1% Shop baseline or explained by traffic quality.
- First Response Time tracked by channel/tenant.
- shop reply notification delivery success measurable.
Go/no-go: no proactive outreach until notification reliability and opt-out baseline exist.

#### Phase 2 — Product analytics and KPI contract (must-have)

Scope:
- Define `InteractionEvent` schema and ingestion/storage ownership.
- Pseudonymous actor reference, role, tenant, industry/template, surface, subject, correlation/conversation/session/action refs, outcome, consent metadata.
- Implement minimum events: view/search result, conversation start, first response, handoff, action created/completed, repeat interaction, push opt-in/out.
- Build baseline dashboards/queries.

Dependencies: Phase 0; can run parallel with Phase 1.
Effort: 2-4 weeks.
Risks: scope creep into a full analytics platform; avoid by starting with append-only event table/service and SQL dashboard.
Go/no-go: UX-C redesign and industry pilot targets require this instrumentation.

#### Phase 3 — Relationship Center v1 (must-have)

Scope:
- Separate relationship view from inbox.
- Extend `my-stores` concept into relationship cards: tenant/partner, last interaction, open conversation, upcoming booking/order, loyalty/relationship facts.
- Customer-facing first; owner-facing customer relationship timeline second.
- No new social graph; derive from existing orders/bookings/conversations/loyalty.

Dependencies: Phase 1; analytics events helpful.
Effort: 2-3 weeks.
Go/no-go: pilot tenants can see value without needing community/jobs features.

#### Phase 4 — Pilot template system and pilots (pilot-specific)

Recommended pilot order:
1. **F&B** — strongest commerce/order evidence.
2. **Spa** — strongest booking evidence.
3. **Tourism only after a narrower local-experience pilot definition**; full tourism trip planning is not currently grounded in domain capabilities.

Scope:
- Implement Industry Capability Manifest v1.
- Extend vertical/template configuration for Fnb, BeautySpa, Retail/ConsumerGoods and one service pilot.
- Compose existing storefront/booking/chat/inbox/workspace surfaces; no forked apps.
- Add pilot-specific gaps only: F&B table/order nuances, Spa package/intake, tourism local activity definition if selected.

Dependencies: Phases 1-3.
Effort:
- Manifest/config foundation: 3-5 weeks.
- F&B pilot adaptation: 2-4 weeks.
- Spa pilot adaptation: 2-4 weeks.
- Tourism pilot discovery/design only: 1-2 weeks before any build commitment.
Go/no-go per pilot: real tenant, real data, owner operating commitment, measurable KPI baseline, no compliance blocker.

#### Phase 5 — Economic community interaction foundation (later, not pilot-blocking)

Scope:
- Product decisions for jobs/tasks/supplier/CTV/expert roles.
- JobPosting/JobApplication or Task/Offer/Quote domain design.
- Supplier/partner workspace and conversation subjects.
- Community membership semantics.
- Content moderation/report/block minimum viable controls before public posting.

Dependencies: Phases 1-3; moderation controls are a hard prerequisite for public UGC.
Effort: 6-12 weeks depending on scope.
Go/no-go: do not open public posting/groups until report/block/moderation and privacy role semantics exist.

#### Phase 6 — Proactive interaction and notification orchestration (later)

Scope:
- Consent and preference center per category/channel/tenant.
- Frequency caps, quiet hours, transactional vs promotional classification.
- Centralized proactive campaign/relationship-trigger engine.
- Push reachability consolidation across ShopERP/Gateway deployment realities.
- AI-assisted proactive suggestions only after policy approval.

Dependencies: Phases 1-3, analytics.
Effort: 4-8 weeks.
Go/no-go: complaint/opt-out rate, delivery success, and auditability measurable.

#### Phase 7 — Vertical expansion (later enhancements)

Scope:
- Hotel: room/rate/stay inventory and in-stay service requests.
- Tourism: itinerary object, local experience resources, multi-party coordination.
- Education: courses/classes/enrollment/tutor roles.
- Health: compliance discovery, expert credentials, sensitive-data controls, clinic workflows.

Dependencies: template manifest, pilot evidence, domain design and compliance approval per vertical.
Effort: 6-16+ weeks per vertical; do not parallelize all.
Go/no-go: explicit product-owner vertical approval and domain model review.

#### Optional ideas / explicitly not now

- Full social feed or mini-Facebook.
- Group video/SFU/recording/screen share.
- Full federated inbox merging every anonymous AI-only session.
- New unified catalog database before clarifying product vs offering ownership.
- Health diagnosis-like AI, medical claims, or automated expert advice.
- Rebuilding conversation/booking/AI/voice stacks.

### 7.3 KPI instrumentation plan

| KPI | Current measurability | Required instrumentation |
|---|---|---|
| Conversation Initiation Rate | Partial: `conversation.started` metering exists; denominator weak | interaction analytics visit/session surface event |
| Search-to-Interaction Rate | Partial: search endpoints + conversation events exist but not correlated | source surface + correlation id + result-click/action event |
| Human Connection Rate | Yes via SQL on messages/participants; baseline 7.1% Shop | dashboard query, role normalization |
| First Response Time | Yes via SQL; baseline median 0.8 min but traffic mostly RV/test | channel/tenant segmentation and real-traffic baseline |
| Handoff Success Rate | Partial: `conversation.handoff` event | define denominator (handoff intent vs first human message), completion outcome |
| Conversation-to-Transaction Rate | Partial: action link v1 booking in worktree | action created + action completed events; order action support |
| Resolution Rate | Missing | explicit resolution state or proxy outcome taxonomy |
| Repeat Interaction Rate | Yes via participants/messages; baseline 18.5% | standardized time window and identity merging |
| Meaningful interactions/user | Partial | anti-vanity rules and spam filtering |
| Message delivery success | Partial | SignalR/push delivery acknowledgement telemetry |
| Push opt-out/complaint | Missing | consent/preference events and complaint/report categories |
| AI grounding/tenant violations | Partial threat tests | production violation/audit counters and eval harness metrics |
| Duplicate handoff rate | Partial | compare duplicate retry attempts vs unique conversations |

---

## 8. Open decisions requiring product-owner approval (Deliverable 7)

1. **I4 release decision:** commit/deploy the current booking action-link implementation as-is, after review, or hold for redesign? Current state is **Verified-in-worktree** but not release-confirmed.
2. **Analytics ownership:** should interaction analytics be a new append-only Gateway PG schema/service, part of metering, or a separate analytics service? Recommendation: separate product analytics contract, initially simple append-only storage; do not overload metering.
3. **Relationship Center scope:** customer-only first or customer+owner simultaneously? Recommendation: customer-first, owner timeline second.
4. **Pilot selection:** confirm F&B + Spa as first pilots. Defer tourism until a narrower local-experience business case is selected.
5. **Template governance:** approve an Industry Capability Manifest as the mechanism for 7x5 templates, rather than extending `StorefrontVertical` labels alone or forking frontends.
6. **Catalog ownership:** decide how products, appointment offerings, sellable services, future rooms/tours/courses coexist without a third conflicting catalog.
7. **AI context consent:** may staff always view linked AI history after handoff, or must customers explicitly choose to share it? Current implementation exposes linked AI context to tenant staff.
8. **Health compliance boundary:** before any health pilot, approve data classification, retention, access audit, disclaimer, expert credential and AI non-diagnosis policy.
9. **Community scope:** confirm no mini-Facebook. Decide whether first community build is local Q&A, jobs/tasks, supplier collaboration, or HTX coordination.
10. **Moderation minimums:** approve required report/block/hide/review/appeal controls as a hard gate before public UGC.
11. **Supplier/CTV definition:** does Supplier/CTV mean existing Salesman/Shipper collaborators, upstream product suppliers, service partners, or all three? Domain design differs significantly.
12. **Notification consent model:** define transactional vs promotional categories, tenant-level opt-out, frequency caps and quiet hours.
13. **Push architecture:** decide whether subscriptions/sending remain ShopERP-centric or move/consolidate toward Gateway/platform-level reachability for multi-VPS proactive interaction.
14. **Guest upgrade policy:** which actions require L1/L2 identity (booking, video expert consult, payout, job application, posting, health data, supplier quotes)?
15. **Concierge ranking fairness:** define recommendation ranking/explainability and anti-favoritism policy for cross-tenant concierge.
16. **AI retention disclosure:** how should UX handle AI sessions expiring after 90 days while human threads persist?
17. **Video/voice cost policy:** seed `video.*` rate cards or continue MeterOnly/fail-open; define guest/free-call policy and TURN bandwidth caps.
18. **Industry priority order:** confirm whether Hotel/Tourism/Education are later enhancements only, not near-term pilots.
19. **Workspace role model:** decide whether staff assignment/SLA is built into ShopInbox/conversations or introduced as a separate work-queue entity linked to conversations.
20. **UX-C gate timing:** confirm no conversation-first IA redesign until analytics baseline measures real initiation/repeat/response behavior after I2/I3/I4.

---

## 9. Final recommendation

The reference pack is directionally consistent with the current platform, but it should be treated as a **consolidation and configuration program**, not a new platform build.

Immediate priorities:

1. Close the release-state mismatch around I4.
2. Harden inbox/notification/handoff foundations.
3. Add product analytics instrumentation before large UX or industry claims.
4. Build Relationship Center separately from inbox.
5. Pilot only where domain evidence is strong: F&B and Spa.
6. Do not expand into community jobs/suppliers, health, hotel, tourism or education until the specific domain/moderation/compliance decisions above are approved.

The largest architectural risk is not missing technology; it is **false reuse**: treating label presets as industry templates, loyalty missions as jobs, fraud review as content moderation, metering as analytics, and inbox as relationship management. Avoiding those category errors is the key to implementing the reference pack without duplicate systems.
