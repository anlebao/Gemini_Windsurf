using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate
{
    /// <summary>
    /// BR-5: mail inbound từ cổng ĐKKD (hoặc bất kỳ nguồn nào) đã ingest — một dòng/mail,
    /// dedup toàn cục theo MessageId. Human-in-the-loop (D14): mail KHÔNG tự đổi trạng
    /// thái case — chỉ tạo suggestion; sysadmin Apply/Dismiss.
    /// TenantId = TenantId của case match (hoặc platform pseudo-tenant khi unmatched).
    /// </summary>
    public class RegistrationMail : BaseEntity
    {
        public enum SuggestionState { Pending, Applied, Dismissed }

        /// <summary>Dedup key toàn cục (Message-ID header, fallback content hash).</summary>
        public string MessageId { get; private set; } = null!;

        /// <summary>Case match — null = unmatched queue (sysadmin gán tay).</summary>
        public Guid? CaseId { get; private set; }
        public string? ToAlias { get; private set; }
        public string? FromAddress { get; private set; }
        public string? Subject { get; private set; }

        /// <summary>"receipt" | "supplement" | "issued" | "rejected" | "other" — [G8] chưa có mail mẫu → luôn "other".</summary>
        public string Classification { get; private set; } = "other";

        /// <summary>CaseStatus gợi ý (string) — null khi parser không suy ra được.</summary>
        public string? SuggestedStatus { get; private set; }
        public double Confidence { get; private set; }
        public string ParsedFieldsJson { get; private set; } = "{}";

        /// <summary>R2 key của file .eml nguyên bản (bizreg/mail/{id}.eml).</summary>
        public string? EmlR2Key { get; private set; }
        /// <summary>CaseDocument kind="email" trỏ về .eml (chỉ khi match case).</summary>
        public Guid? MailDocId { get; private set; }
        /// <summary>True khi mail có attachment chưa xử lý xong (upload/OCR fail).</summary>
        public bool AttachmentPending { get; private set; }

        /// <summary>Provider nguồn: "gmail" | "brevo" | "cloudflare".</summary>
        public string Source { get; private set; } = "gmail";
        public DateTime ReceivedAt { get; private set; }
        public SuggestionState Suggestion { get; private set; } = SuggestionState.Pending;

        private RegistrationMail() { }

        public static RegistrationMail Record(
            TenantId tenantId, string messageId, Guid? caseId,
            string? toAlias, string? fromAddress, string? subject,
            string classification, string? suggestedStatus, double confidence,
            string parsedFieldsJson, string? emlR2Key, Guid? mailDocId,
            bool attachmentPending, string source, DateTime receivedAt)
        {
            ArgumentNullException.ThrowIfNull(tenantId);
            ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
            ArgumentException.ThrowIfNullOrWhiteSpace(classification);
            ArgumentException.ThrowIfNullOrWhiteSpace(source);

            var m = new RegistrationMail
            {
                MessageId = messageId,
                CaseId = caseId,
                ToAlias = toAlias,
                FromAddress = fromAddress,
                Subject = subject,
                Classification = classification,
                SuggestedStatus = suggestedStatus,
                Confidence = confidence,
                ParsedFieldsJson = parsedFieldsJson,
                EmlR2Key = emlR2Key,
                MailDocId = mailDocId,
                AttachmentPending = attachmentPending,
                Source = source,
                ReceivedAt = receivedAt
            };
            m.SetTenantId(tenantId);
            return m;
        }

        /// <summary>Gán case sau cho mail unmatched (sysadmin review queue).</summary>
        public void AssignCase(BusinessRegistrationCase kase, double confidence)
        {
            ArgumentNullException.ThrowIfNull(kase);
            CaseId = kase.Id;
            SetTenantId(kase.TenantId);
            Confidence = confidence;
            UpdateAudit();
        }

        public void SetMailDoc(Guid docId)
        {
            if (docId == Guid.Empty)
                throw new ArgumentException("MailDocId cannot be empty.", nameof(docId));
            MailDocId = docId;
            UpdateAudit();
        }

        public void SetEmlKey(string r2Key)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(r2Key);
            EmlR2Key = r2Key;
            UpdateAudit();
        }

        public void MarkAttachmentPending(bool pending = true)
        {
            AttachmentPending = pending;
            UpdateAudit();
        }

        public void MarkApplied()
        {
            if (Suggestion != SuggestionState.Pending)
                throw new InvalidOperationException($"Mail {Id} suggestion already {Suggestion}.");
            Suggestion = SuggestionState.Applied;
            UpdateAudit();
        }

        public void MarkDismissed()
        {
            if (Suggestion != SuggestionState.Pending)
                throw new InvalidOperationException($"Mail {Id} suggestion already {Suggestion}.");
            Suggestion = SuggestionState.Dismissed;
            UpdateAudit();
        }
    }
}
