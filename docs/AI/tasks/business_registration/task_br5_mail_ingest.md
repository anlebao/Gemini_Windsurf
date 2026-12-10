# Task BR-5: EMAIL INGEST LANE — IRegistrationMailSource (Gmail primary) + Parser + MailSuggestion

> **SRS:** §3.10, FR-17..FR-22 · **Master plan:** phase BR-5 · **Mode:** IMPLEMENT · **Phụ thuộc:** BR-4
> **Quyết định:** D11–D14 — provider-pluggable, sysadmin toggle SystemSetting runtime; Gmail IMAP primary; suggestion = human-in-the-loop
> **External deps (user cung cấp):** ① Gmail `dkkd.vanan@gmail.com` + app password ② 2–3 mail mẫu thật từ cổng [G8] ③ (opt) Brevo plan verify + DNS

> **Status: DONE (code `ba97a1a7`)** — 16/16 tests, tổng 98/98 bizreg tests. Còn lại: [G8] keyword rules sau mail mẫu; NotificationCenter badge hookup; console Mails tab wiring (BR-4 placeholder); Gmail app password do user tạo.

## 1. OBJECTIVE

`IRegistrationMailSource` abstraction + 3 provider implementations (`GmailImap` | `BrevoWebhook` | `CloudflareWorker`) đổ vào `RegistrationMailIngestService.Process(rawMail)` — parse `To:` alias → match case → classify → `MailSuggestion` (confirm, không auto-apply) → `.eml` + attachments → `CaseDocument` → OCR `Gpdk`.

## 2. CHECKLIST

### 2.1 Abstraction + toggle

- `IRegistrationMailSource { Task<IReadOnlyList<RawMail>> FetchNewAsync(ct); string ProviderId; }` — `RawMail{RawEml, MessageId, ReceivedAt}`.
- `RegistrationMailIngestWorker` (background): đọc `BizReg.MailIngest.Enabled` + `.Provider` → resolve source → poll (gmail ~2 phút) hoặc no-op khi provider=webhook-based.
- SystemSetting keys (SRS §3.10): `.Enabled` `.Provider` `.Gmail.User` `.Gmail.AppPassword` `.Brevo.Domain` `.Cloudflare.Domain` `.WebhookToken`. Runtime toggle — precedent `Onboarding.*`/`Payment_Announce_Enabled`.
- Dedup toàn cục theo `Message-ID`/`uuid` (table hoặc CaseDocument unique) — đổi provider không double-process.

### 2.2 Providers

| Provider | Implementation | Dep |
|---|---|---|
| `GmailImapSource` | IMAP poll unseen → mark read sau xử lý | **MailKit** (MIT — thêm package, pin version ≥7 ngày tuổi) |
| `BrevoWebhookSource` | `POST /api/v1/business-registration/mail-inbound` — AllowAnonymous + `?token={WebhookToken}` (Brevo không ký payload) | — |
| `CloudflareSource` | cùng endpoint, `Content-Type: message/rfc822`, header `X-Mail-Source: cf-worker` | — |

Cả 2 webhook path và CF đều convert → `RawMail` → `Process`.

### 2.3 `RegistrationMailIngestService.Process`

1. Parse `To:` → match `CaseMailAlias` (deterministic). Gmail `+alias` bị cổng từ chối → fallback: `PortalDossierRef` > MST > tên DN (confidence-scored, SRS §3.10).
2. Sender whitelist domain cổng (config list — điền khi có mail mẫu [G8]).
3. `RegistrationMailParser.Classify` → {receipt | supplement | issued | rejected | other} + trích fields — **rules viết theo mail mẫu thật [G8]**; trước khi có mẫu → classify `other` + lưu để sysadmin review.
4. `.eml` → R2 (`bizreg` folder) → `CaseDocument kind="email"`.
5. Attachment PDF → fetch (Brevo `DownloadToken` / MIME part) → R2 → `OcrAssistService` kind `Gpdk` → extract MST → nhét vào suggestion fields.
6. `MailSuggestion{caseId?, suggestedStatus, confidence, parsedFieldsJson, mailDocId}` → NotificationCenter badge (category `BizReg`) → sysadmin `apply` → `TransitionTo` + history `Source="mail:{id}"`; `dismiss` → đánh dấu.
7. Mail không match → hàng chờ "chưa gán" (`.../mails/unmatched`).

### 2.4 Resilience

- Gmail: mail nằm INBOX tới khi xử lý — tự resilient; crash → poll lại.
- Brevo: `MailResyncWorker` poll `GET /v3/inbound/events` ≤30d.
- Attachment fail → suggestion vẫn tạo, flag `attachmentPending`.

## 3. TDD

| Batch | Cases |
|---|---|
| Parser | fixture .eml từ mail mẫu (khi user cung cấp) → classify đúng 5 loại; spam sender → reject |
| Match | alias match deterministic; `+` alias strip; fallback dossierRef/MST; unmatched → queue |
| Toggle | đổi Provider setting → source mới active; dedup xuyên provider |
| Suggestion | apply → transition + history source mail; dismiss; attachment → OCR call |

## 4. STOP RULES

- **KHÔNG auto-apply** transition từ mail — mọi suggestion qua human confirm (D14).
- App password KHÔNG log, KHÔNG commit; masked trong admin UI; nguồn = SystemSetting/env.
- Chưa có mail mẫu [G8] → chỉ implement khung + parser `other`; KHÔNG đoán format cổng.
