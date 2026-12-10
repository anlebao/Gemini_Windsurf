# BizReg Ops Runbook — Mail Ingest + Retention

> Chạy SAU khi `feat/bizreg-automation` merge + deploy lên Gateway prod.
> KHÔNG commit giá trị secret thật vào file này — placeholders `<...>` điền lúc chạy.

## 1. Gmail app password (manual — browser)

1. Đăng nhập `dkkd.vanan@gmail.com` → myaccount.google.com.
2. Security → 2-Step Verification → ON (phone OTP).
3. Security → App passwords → tạo "VanAn BizReg IMAP" → copy 16-char password.
4. Password chỉ dán vào SQL seed bên dưới — KHÔNG commit, KHÔNG echo log.

## 2. Seed SystemSettings (Gateway PG — sau deploy)

```sql
-- Chạy trên Gateway PG. TenantId của setting global = '00000000-0000-0000-0000-000000000000'.
-- UPSERT theo "Key" — kiểm tra tên cột thật trên schema (PascalCase quoted).
INSERT INTO "SystemSettings" ("Id","TenantId","Key","Value","CreatedAt")
VALUES
 (gen_random_uuid(),'00000000-0000-0000-0000-000000000000','BizReg.MailIngest.Enabled','false', now()),
 (gen_random_uuid(),'00000000-0000-0000-0000-000000000000','BizReg.MailIngest.Provider','gmail', now()),
 (gen_random_uuid(),'00000000-0000-0000-0000-000000000000','BizReg.MailIngest.Gmail.User','dkkd.vanan@gmail.com', now()),
 (gen_random_uuid(),'00000000-0000-0000-0000-000000000000','BizReg.MailIngest.Gmail.AppPassword','<APP_PASSWORD_16CHAR>', now()),
 (gen_random_uuid(),'00000000-0000-0000-0000-000000000000','BizReg.MailIngest.PollSeconds','120', now()),
 (gen_random_uuid(),'00000000-0000-0000-0000-000000000000','BizReg.MailIngest.WebhookToken','<RANDOM_32HEX>', now()),
 (gen_random_uuid(),'00000000-0000-0000-0000-000000000000','BizReg.Retention.Enabled','false', now())
ON CONFLICT DO NOTHING;
```

- `Enabled=false` ban đầu — bật `true` SAU khi verify IMAP connect OK (bước 3).
- `WebhookToken`: `openssl rand -hex 16` — chỉ cần khi dùng webhook Brevo/CF sau này; set sẵn để endpoint mở có kiểm soát.
- `Retention.Enabled=false` — giữ dry-run; bật sau khi review log (bước 4).

## 3. Verify mail lane (trước khi bật Enabled)

1. Worker log sau deploy: `MailIngestWorker: enabled nhưng thiếu Gmail.User/AppPassword` → nếu thấy dòng này = settings chưa vào.
2. Set `Enabled=true` → log phải có poll cycle không lỗi (sai app password → IMAP auth fail log).
3. Gửi mail test đến alias case: `dkkd.vanan+brc{8hex}@gmail.com` → đợi ≤ PollSeconds → check `RegistrationMails` có row Pending + `.eml` trên R2 `bizreg/mail/`.
4. Sai alias → mail rơi `unmatched` queue (xem `GET mails/unmatched`).

## 4. Retention enable (sau dry-run review)

1. Worker chạy dry-run mỗi 24h — grep log `RetentionWorker.*would delete` trên prod ≥1 chu kỳ.
2. Đối chiếu danh sách case Completed >90d — chỉ docs của case Completed mới bị xóa.
3. Set `BizReg.Retention.Enabled=true` → chu kỳ sau xóa thật (CaseDocument SoftDelete + R2 object).

## 5. Checklist tổng

- [ ] Gmail `dkkd.vanan@gmail.com` + 2FA + app password
- [ ] 7 settings seeded (Enabled=false)
- [ ] Deploy + migrate OK
- [ ] Enabled=true → IMAP connect OK
- [ ] Mail test alias → row Pending + .eml R2
- [ ] Mail unmatched → queue
- [ ] Retention dry-run log review → Enabled=true
