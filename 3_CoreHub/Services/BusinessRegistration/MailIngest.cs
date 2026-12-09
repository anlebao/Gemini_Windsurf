using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace VanAn.CoreHub.Services.BusinessRegistration
{
    /// <summary>
    /// BR-5 mail ingest (SRS §3.10): provider-agnostic mail source seam.
    /// 3 providers: gmail (IMAP poll — primary), brevo (webhook), cloudflare (worker webhook).
    /// Sysadmin toggle runtime qua SystemSetting BizReg.MailIngest.* — đổi provider = đổi config.
    /// </summary>
    public interface IRegistrationMailSource
    {
        /// <summary>"gmail" | "brevo" | "cloudflare".</summary>
        string ProviderId { get; }

        /// <summary>Mail mới chưa xử lý. Polling sources tự đánh dấu đã-đọc.</summary>
        Task<IReadOnlyList<RawMail>> FetchNewAsync(CancellationToken ct = default);
    }

    /// <summary>Một mail thô chuẩn hoá — .eml bytes nguyên bản để lưu R2.</summary>
    public sealed record RawMail(string? MessageId, byte[] RawEml, DateTime ReceivedAt, string Source);

    /// <summary>
    /// Gmail free + IMAP poll (primary provider, 0đ). App password qua ctor
    /// (worker đọc SystemSetting) — KHÔNG bao giờ log credential.
    /// Fetch UNSEEN → đánh dấu \Seen sau khi đọc.
    /// </summary>
    public sealed class GmailImapSource(string user, string appPassword,
        ILogger<GmailImapSource>? logger = null) : IRegistrationMailSource
    {
        public string ProviderId => "gmail";

        public async Task<IReadOnlyList<RawMail>> FetchNewAsync(CancellationToken ct = default)
        {
            var mails = new List<RawMail>();
            using var client = new ImapClient();
            await client.ConnectAsync("imap.gmail.com", 993,
                MailKit.Security.SecureSocketOptions.SslOnConnect, ct);
            await client.AuthenticateAsync(user, appPassword, ct);

            var inbox = client.Inbox;
            await inbox.OpenAsync(FolderAccess.ReadWrite, ct);
            var uids = await inbox.SearchAsync(SearchQuery.NotSeen, ct);
            foreach (var uid in uids)
            {
                try
                {
                    var msg = await inbox.GetMessageAsync(uid, ct);
                    using var ms = new MemoryStream();
                    await msg.WriteToAsync(ms, ct);
                    mails.Add(new RawMail(msg.MessageId, ms.ToArray(),
                        msg.Date.UtcDateTime, ProviderId));
                    await inbox.AddFlagsAsync(uid, MessageFlags.Seen, true, ct);
                }
                catch (Exception ex)
                {
                    logger?.LogWarning(ex, "GmailImapSource: lỗi đọc mail {Uid} — bỏ qua.", uid);
                }
            }
            await client.DisconnectAsync(true, ct);
            return mails;
        }
    }

    /// <summary>
    /// Parser .eml → headers/body + matching helpers. PURE — test được, không I/O.
    /// [G8] Classify KHÔNG đoán format cổng: trả "other" cho tới khi có mail mẫu thật;
    /// keyword map để sẵn chỗ điền sau khi legal/ops cung cấp samples.
    /// </summary>
    public static class RegistrationMailParser
    {
        /// <summary>Parsed view của 1 mail.</summary>
        public sealed record ParsedMail(
            string? MessageId, string? From, IReadOnlyList<string> ToAddresses,
            string? Subject, string? BodyText, IReadOnlyList<string> AttachmentNames);

        /// <summary>
        /// Trích token alias per-case từ danh sách địa chỉ To:
        ///   gmail   dkkd.vanan+brc3f7a91c2@gmail.com → "brc3f7a91c2" (strip '+tag')
        ///   brevo   brc-3f7a91c2@hs.timlathay.com   → "3f7a91c2"
        ///   cf      brc3f7a91c2@hx.timlathay.com    → "3f7a91c2"
        /// Trả token nguyên văn match được (có/không prefix "brc") — caller so
        /// CaseMailAlias bằng EndsWith/Contains theo token.
        /// </summary>
        private static readonly Regex AliasToken =
            new(@"brc-?([0-9a-f]{8})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Trả token 8-hex chuẩn hoá — caller so CaseMailAlias.Contains(token).</summary>
        public static string? ExtractAliasToken(IEnumerable<string> toAddresses)
        {
            foreach (var addr in toAddresses ?? Enumerable.Empty<string>())
            {
                var m = AliasToken.Match(addr ?? string.Empty);
                if (m.Success) return m.Groups[1].Value.ToLowerInvariant();
            }
            return null;
        }

        /// <summary>Parse .eml bytes → ParsedMail (MailKit MimeMessage).</summary>
        public static ParsedMail Parse(byte[] rawEml)
        {
            using var ms = new MemoryStream(rawEml);
            var msg = MimeMessage.Load(ms);
            var tos = msg.To.Mailboxes.Select(mb => mb.Address).ToList();
            var attachments = msg.Attachments
                .Select(a => a.ContentDisposition?.FileName ?? a.ContentType.Name ?? "attachment")
                .ToList();
            return new ParsedMail(msg.MessageId, msg.From.Mailboxes.FirstOrDefault()?.Address,
                tos, msg.Subject, msg.TextBody ?? msg.HtmlBody, attachments);
        }

        /// <summary>
        /// [G8] Skeleton classify — chưa có mail mẫu cổng → luôn "other", confidence thấp.
        /// Khi có samples: điền keyword map {class → keywords} + sender whitelist
        /// (noreply@dangkykinhdoanh.gov.vn...) vào đây, bump confidence theo match.
        /// </summary>
        public static (string Classification, string? SuggestedStatus, double Confidence)
            Classify(string? subject, string? bodyText, bool senderWhitelisted)
        {
            // TODO[G8]: keyword rules sau khi có mail mẫu thật từ cổng ĐKKD.
            // Khung trả về cố định: receipt|supplement|issued|rejected|other.
            _ = subject; _ = bodyText; _ = senderWhitelisted;
            return ("other", null, senderWhitelisted ? 0.3 : 0.1);
        }

        /// <summary>Fallback match: subject/body chứa PortalDossierRef của case.</summary>
        public static bool ContainsDossierRef(string? subject, string? body, string dossierRef)
        {
            if (string.IsNullOrWhiteSpace(dossierRef)) return false;
            return (subject?.Contains(dossierRef, StringComparison.OrdinalIgnoreCase) == true)
                || (body?.Contains(dossierRef, StringComparison.OrdinalIgnoreCase) == true);
        }

        /// <summary>Fallback match: body chứa MST (10/13 số) — caller so IssuedTaxCode.</summary>
        private static readonly Regex TaxCode = new(@"\b\d{10}(\d{3})?\b", RegexOptions.Compiled);
        public static IReadOnlyList<string> ExtractTaxCodes(string? text)
            => string.IsNullOrEmpty(text) ? Array.Empty<string>()
                : TaxCode.Matches(text).Select(m => m.Value).Distinct().ToList();
    }
}
