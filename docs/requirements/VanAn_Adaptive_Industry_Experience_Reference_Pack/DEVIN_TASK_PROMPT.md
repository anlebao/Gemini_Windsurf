# Devin Task Brief – Review Vạn An Adaptive Industry Experience

You are asked to perform a **codebase-grounded product and architecture assessment**, not to immediately implement the entire proposal.

Read the complete `VanAn_Adaptive_Industry_Experience_Reference_Pack`:
- README.md
- all Markdown files under docs/
- all visual references under images/

## Critical instruction
The images are visual direction only. The Markdown documents are the normative source for product intent and requirements. Do not infer business rules, exact labels, pricing, medical claims, legal obligations, or technical requirements from text rendered inside images.

## Required work

### A. Codebase inventory
Inspect the actual repository and map relevant existing modules, services, databases, APIs, UI routes, components, tests and deployment units. Include file paths and symbols as evidence.

### B. Capability gap matrix
For every foundation capability and industry experience:
- Existing and reusable
- Existing but incomplete
- Missing
- Incorrect / conflicting
- Duplicate capability risk
- Evidence and confidence

Do not mark a feature as missing until you search for it across the relevant repositories/services.

### C. Architecture review
Specifically verify:
- Existing generalized Conversation / ConversationParticipant / messaging / SignalR / notification components.
- AI ConversationSession / ConversationMessage storage and current handoff behavior.
- Whether a Bridge, Federated Read or Hybrid approach is safest for Unified Inbox.
- Identity guest/deviceId continuity and recovery dependencies.
- Tenant isolation, permission enforcement, AI context boundaries and audit.
- Community commerce, jobs, missions, supplier/CTV and moderation capabilities.
- Analytics/event instrumentation versus metering.

Do not propose a new Conversation Core by default. Justify any new service or database with evidence and a clear gap.

### D. UX assessment
Map existing screens and flows against:
- 5 foundation patterns
- 7 industries × 5 experience templates
- 5 user groups
Identify reusable components and places where a template/configuration system is preferable to duplicated frontends.

### E. Security and failure analysis
Cover cross-tenant access, participant authorization, guest recovery, handoff retries/idempotency, duplicate threads, data retention, consent, push reachability, moderation, abuse, and partial service failures.

### F. Prioritized roadmap
Propose phases with dependencies, measurable outcomes, risks, effort ranges and explicit go/no-go gates. Separate:
- Must-have platform foundation
- Pilot-specific work
- Later enhancements
- Optional ideas

### G. Deliverables
1. Executive assessment (what is already real, what is missing, what should not be rebuilt).
2. Evidence-backed capability gap matrix.
3. Architecture decision record for AI–Human conversation and Unified Inbox.
4. UX template/component reuse map.
5. Threat model and test plan.
6. Phased roadmap with KPI instrumentation.
7. A list of open decisions requiring product-owner approval.

## Quality bar
- Distinguish `Verified`, `Assumption`, `Gap`, and `Decision Required`.
- Cite repository paths, class names, endpoints, schemas and tests.
- Do not silently reduce scope.
- Do not replace hard requirements with stubs, mock data or static demos.
- Do not implement until the assessment and decision gate are reviewed.
