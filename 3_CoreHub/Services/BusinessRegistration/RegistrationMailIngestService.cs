using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Ocr;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using VanAn.Shared.Domain.Common;
using CaseStatus = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseStatus;

namespace VanAn.CoreHub.Services.BusinessRegistration
{
    /// <summary>
    /// BR-5: pipeline ingest mail — dedup Message-ID → alias match (deterministic)
    /// → fallback dossierRef/MST → .eml lưu R2 + CaseDocument "email" → RegistrationMail
    /// (suggestion Pending). D14: KHÔNG auto-apply — sysadmin Apply/Dismiss trong console.
    /// </summary>
    public sealed class RegistrationMailIngestService(
        IVanAnDbContext db,
        IR2StorageService? r2,
        IOcrAssistService? ocr,
        ILogger<RegistrationMailIngestService> logger)
    {
        /// <summary>Provider IDs hợp lệ — toggle qua SystemSetting BizReg.MailIngest.Provider.</summary>
        public static readonly string[] Providers = { "gmail", "brevo", "cloudflare" };

        /// <summary>
        /// Xử lý 1 mail thô. Trả null khi dedup hit (Message-ID đã xử lý — cross-provider).
        /// </summary>
        public async Task<RegistrationMail?> ProcessAsync(RawMail raw, CancellationToken ct = default)
        {
            var parsed = RegistrationMailParser.Parse(raw.RawEml);
            var messageId = parsed.MessageId ?? raw.MessageId
                ?? $"no-id-{Convert.ToHexString(
                    System.Security.Cryptography.SHA256.HashData(raw.RawEml))[..16]}";

            // Dedup toàn cục — 1 mail chỉ ingest 1 lần dù đến từ nhiều provider.
            if (await db.BusinessRegistrationMails.IgnoreQueryFilters()
                    .AnyAsync(m => m.MessageId == messageId, ct))
            {
                logger.LogInformation("MailIngest: dedup {MessageId} — bỏ qua.", messageId);
                return null;
            }

            // 1) Alias match (deterministic, confidence 1.0)
            var token = RegistrationMailParser.ExtractAliasToken(parsed.ToAddresses);
            BusinessRegistrationCase? kase = null;
            double confidence;
            if (token != null)
            {
                kase = await db.BusinessRegistrationCases.IgnoreQueryFilters()
                    .Where(c => !c.IsDeleted && c.CaseMailAlias != null
                        && c.CaseMailAlias.Contains(token))
                    .FirstOrDefaultAsync(ct);
            }
            // 2) Fallback: PortalDossierRef trong subject/body
            if (kase == null)
            {
                var candidates = await db.BusinessRegistrationCases.IgnoreQueryFilters()
                    .Where(c => !c.IsDeleted && c.PortalDossierRef != null)
                    .ToListAsync(ct);
                kase = candidates.FirstOrDefault(c =>
                    RegistrationMailParser.ContainsDossierRef(
                        parsed.Subject, parsed.BodyText, c.PortalDossierRef!));
                if (kase != null)
                    logger.LogInformation("MailIngest {MessageId}: fallback dossierRef → case {CaseId}.",
                        messageId, kase.Id);
            }
            // 3) Fallback: MST trong body khớp IssuedTaxCode — so digits-only cả 2 phía
            //    (BUG-B6-1: MST chi nhánh "0109999888-001" trong body vs stored khác format
            //    "0109999888001" vẫn phải match).
            var mstInBody = RegistrationMailParser.ExtractTaxCodes(parsed.BodyText)
                .Select(DigitsOnly).ToList();
            if (kase == null && mstInBody.Count > 0)
            {
                var candidates = await db.BusinessRegistrationCases.IgnoreQueryFilters()
                    .Where(c => !c.IsDeleted && c.IssuedTaxCode != null)
                    .ToListAsync(ct);
                kase = candidates.FirstOrDefault(c =>
                    mstInBody.Contains(DigitsOnly(c.IssuedTaxCode)));
                if (kase != null)
                    logger.LogInformation("MailIngest {MessageId}: fallback MST → case {CaseId}.",
                        messageId, kase.Id);
            }
            confidence = token != null && kase != null ? 1.0
                : kase != null ? 0.7
                : 0.0;

            // 4) Lưu .eml → R2 bizreg/mail/
            string? emlKey = null;
            if (r2 != null)
            {
                try
                {
                    emlKey = $"bizreg/mail/{Guid.NewGuid():N}.eml";
                    await r2.UploadObjectAsync(emlKey,
                        Convert.ToBase64String(raw.RawEml), "message/rfc822");
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "MailIngest {MessageId}: upload .eml lỗi — tiếp tục.", messageId);
                    emlKey = null;
                }
            }

            // 5) CaseDocument "email" khi đã match case + có key
            Guid? mailDocId = null;
            if (kase != null && emlKey != null)
            {
                var doc = CaseDocument.Create(kase, "email", emlKey);
                db.BusinessRegistrationCaseDocuments.Add(doc);
                mailDocId = doc.Id;
            }

            // 6) Attachments → R2 + CaseDocument "mail_attachment"; image → OCR Gpdk lấy MST
            var fields = new Dictionary<string, object?>();
            var attachmentPending = false;
            if (kase != null)
                attachmentPending = await StoreAttachmentsAsync(kase, parsed, fields, ct);
            else if (parsed.AttachmentNames.Count > 0)
                attachmentPending = true;
            if (mstInBody.Count > 0)
                fields["mst_in_body"] = mstInBody;
            var dossierRefInMail = RegistrationMailParser.ExtractDossierRef(parsed.BodyText);
            if (dossierRefInMail != null)
                fields["dossier_ref_in_mail"] = dossierRefInMail;

            // 7) Classify — [G8] keyword rules từ văn bản chính thức, conf ≤0.75
            var (classification, suggested, _) = RegistrationMailParser.Classify(
                parsed.Subject, parsed.BodyText,
                senderWhitelisted: RegistrationMailParser.IsPortalSender(parsed.From));

            var mail = RegistrationMail.Record(
                kase?.TenantId ?? new TenantId(PlatformIds.PlatformTenant),
                messageId, kase?.Id, parsed.ToAddresses.FirstOrDefault(),
                parsed.From, parsed.Subject, classification, suggested,
                confidence, JsonSerializer.Serialize(fields), emlKey, mailDocId,
                attachmentPending, raw.Source, raw.ReceivedAt);

            db.BusinessRegistrationMails.Add(mail);
            await db.SaveChangesAsync(ct);

            logger.LogInformation(
                "MailIngest {MessageId}: source={Source} case={CaseId} class={Class} conf={Conf}.",
                messageId, raw.Source, kase?.Id, classification, confidence);
            return mail;
        }

        private async Task<bool> StoreAttachmentsAsync(BusinessRegistrationCase kase,
            RegistrationMailParser.ParsedMail parsed,
            Dictionary<string, object?> fields, CancellationToken ct)
        {
            if (parsed.AttachmentNames.Count == 0 || r2 == null)
                return parsed.AttachmentNames.Count > 0;
            var pending = false;
            // NOTE: MailKit attachments chỉ lấy tên trong ParsedMail — bytes được
            // extract lại từ .eml tại chỗ gọi nếu cần. Hiện tại flag pending để
            // sysadmin tải .eml về xử lý tay (không đoán format [G8]).
            foreach (var name in parsed.AttachmentNames)
            {
                _ = name;
                pending = true;
            }
            fields["attachments"] = parsed.AttachmentNames;
            return pending;
        }

        // ── Suggestion lifecycle (human-in-the-loop — D14) ──────────────────

        /// <summary>
        /// Sysadmin xác nhận → case transition tới trạng thái đề xuất/chỉ định,
        /// history Source = "mail:{mailId}". KHÔNG auto-apply từ parser.
        /// </summary>
        public async Task<BusinessRegistrationCase> ApplySuggestionAsync(
            Guid mailId, CaseStatus targetStatus, Guid userId, CancellationToken ct = default)
        {
            var mail = await db.BusinessRegistrationMails.IgnoreQueryFilters()
                .FirstOrDefaultAsync(m => m.Id == mailId && !m.IsDeleted, ct)
                ?? throw new KeyNotFoundException($"Mail {mailId} không tồn tại.");
            if (mail.Suggestion != RegistrationMail.SuggestionState.Pending)
                throw new InvalidOperationException($"Mail {mailId} đã {mail.Suggestion}.");
            if (mail.CaseId == null)
                throw new InvalidOperationException($"Mail {mailId} chưa gán case — unmatched queue.");

            var kase = await db.BusinessRegistrationCases.IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == mail.CaseId && !c.IsDeleted, ct)
                ?? throw new KeyNotFoundException($"Case {mail.CaseId} không tồn tại.");

            var history = kase.TransitionTo(targetStatus,
                note: "mail suggestion confirmed", byUserId: userId,
                source: $"mail:{mail.Id}");
            db.BusinessRegistrationCaseStatusHistories.Add(history);
            mail.MarkApplied();
            await db.SaveChangesAsync(ct);
            return kase;
        }

        /// <summary>Bỏ qua suggestion — mail vẫn lưu để trace.</summary>
        public async Task DismissSuggestionAsync(Guid mailId, CancellationToken ct = default)
        {
            var mail = await db.BusinessRegistrationMails.IgnoreQueryFilters()
                .FirstOrDefaultAsync(m => m.Id == mailId && !m.IsDeleted, ct)
                ?? throw new KeyNotFoundException($"Mail {mailId} không tồn tại.");
            mail.MarkDismissed();
            await db.SaveChangesAsync(ct);
        }

        /// <summary>Sysadmin gán case cho mail unmatched (review queue).</summary>
        public async Task<RegistrationMail> AssignCaseAsync(Guid mailId, Guid caseId,
            CancellationToken ct = default)
        {
            var mail = await db.BusinessRegistrationMails.IgnoreQueryFilters()
                .FirstOrDefaultAsync(m => m.Id == mailId && !m.IsDeleted, ct)
                ?? throw new KeyNotFoundException($"Mail {mailId} không tồn tại.");
            var kase = await db.BusinessRegistrationCases.IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == caseId && !c.IsDeleted, ct)
                ?? throw new KeyNotFoundException($"Case {caseId} không tồn tại.");
            mail.AssignCase(kase, confidence: 1.0);
            await db.SaveChangesAsync(ct);
            return mail;
        }

        public async Task<IReadOnlyList<RegistrationMail>> ListForCaseAsync(
            Guid caseId, CancellationToken ct = default)
            => await db.BusinessRegistrationMails.IgnoreQueryFilters()
                .Where(m => m.CaseId == caseId && !m.IsDeleted)
                .OrderByDescending(m => m.ReceivedAt)
                .ToListAsync(ct);

        public async Task<IReadOnlyList<RegistrationMail>> ListUnmatchedAsync(
            CancellationToken ct = default)
            => await db.BusinessRegistrationMails.IgnoreQueryFilters()
                .Where(m => m.CaseId == null && !m.IsDeleted)
                .OrderByDescending(m => m.ReceivedAt)
                .ToListAsync(ct);

        /// <summary>Đếm mail Pending (chờ sysadmin xác nhận) — badge trên case list, poll nhanh.</summary>
        public async Task<PendingMailSummary> PendingSummaryAsync(CancellationToken ct = default)
        {
            var rows = await db.BusinessRegistrationMails.IgnoreQueryFilters()
                .Where(m => !m.IsDeleted && m.Suggestion == RegistrationMail.SuggestionState.Pending)
                .GroupBy(m => m.CaseId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync(ct);
            var perCase = rows.Where(r => r.Key != null)
                .ToDictionary(r => r.Key!.Value, r => r.Count);
            var unmatched = rows.Where(r => r.Key == null).Sum(r => r.Count);
            return new PendingMailSummary(perCase.Values.Sum() + unmatched, unmatched, perCase);
        }

        private static string DigitsOnly(string? s)
            => string.IsNullOrEmpty(s) ? "" : new string(s.Where(char.IsDigit).ToArray());
    }

    public sealed record PendingMailSummary(int Total, int Unmatched,
        IReadOnlyDictionary<Guid, int> PerCase);
}
