using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.Core.Tests.Helpers;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.BusinessRegistration;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using Xunit;
using CaseStatus = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseStatus;
using LegalForm = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.LegalForm;
using CaseKind = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseKind;
using SubmissionMode = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.SubmissionMode;

namespace VanAn.Core.Tests.Services.BusinessRegistration;

/// <summary>
/// BR-5 TDD: mail ingest — alias match (deterministic + '+' strip), fallback dossierRef/MST,
/// dedup Message-ID, classify→other [G8], suggestion apply/dismiss (human-in-the-loop D14),
/// .eml → CaseDocument "email", unmatched → queue.
/// </summary>
public class MailIngestTests
{
    // ── EML fixtures (cấu trúc MIME tối thiểu — KHÔNG đoán format cổng [G8]) ──

    private static string Eml(string to, string subject, string? messageId = "<m1@x>",
        string from = "noreply@dangkykinhdoanh.gov.vn", string body = "noi dung") =>
        $"From: {from}\r\nTo: {to}\r\nSubject: {subject}\r\nMessage-ID: {messageId}\r\n" +
        "Content-Type: text/plain; charset=utf-8\r\n\r\n" + body;

    private static BusinessRegistrationCase SeedCase(VanAnDbContext db, string alias)
    {
        var c = BusinessRegistrationCase.Create(CaseKind.NewRegistration,
            LegalForm.TnhhOneMember, SubmissionMode.Owner, null);
        c.SetMailAlias(alias);
        db.BusinessRegistrationCases.Add(c);
        return c;
    }

    private static RegistrationMailIngestService NewIngest(VanAnDbContext db,
        IR2StorageService? r2 = null, VanAn.CoreHub.Services.Ocr.IOcrAssistService? ocr = null)
        => new(db, r2, ocr, NullLogger<RegistrationMailIngestService>.Instance);

    private sealed class FakeR2 : IR2StorageService
    {
        public Task<byte[]?> GetObjectBytesAsync(string key, CancellationToken ct = default)
            => Task.FromResult<byte[]?>(null);
        public readonly List<(string Key, string ContentType)> Uploaded = new();
        public string GetPresignedUploadUrl(string key, string contentType, int ttlMinutes = 15) => "u";
        public string GetPresignedDownloadUrl(string key, int ttlMinutes = 60) => $"https://r2/{key}";
        public string GenerateKey(string prefix, Guid tenantId) => $"{prefix}/{tenantId}/{Guid.NewGuid():N}";
        public Task<bool> UploadObjectAsync(string key, string base64Data, string contentType)
        { Uploaded.Add((key, contentType)); return Task.FromResult(true); }
        public Task<List<S3ObjectInfo>> ListObjectsByPrefixAsync(string prefix, CancellationToken ct = default)
            => Task.FromResult(new List<S3ObjectInfo>());
        public Task<int> DeleteObjectsAsync(IEnumerable<string> keys, CancellationToken ct = default)
            => Task.FromResult(0);
    }

    // ── Parser: alias token extraction ────────────────────────────────────

    [Theory]
    [InlineData("dkkd.vanan+brc3f7a91c2@gmail.com", "3f7a91c2")]
    [InlineData("brc-3f7a91c2@hs.timlathay.com", "3f7a91c2")]
    [InlineData("brc3f7a91c2@hx.timlathay.com", "3f7a91c2")]
    [InlineData("Alice <brc-3f7a91c2@hs.timlathay.com>, bob@x.com", "3f7a91c2")]
    [InlineData("noalias@gmail.com", null)]
    public void ExtractAliasToken_Variants(string to, string? expected)
        => RegistrationMailParser.ExtractAliasToken(new[] { to }).Should().Be(expected);

    [Fact]
    public void Parse_ExtractsHeadersAndBody()
    {
        var parsed = RegistrationMailParser.Parse(
            Encoding.UTF8.GetBytes(Eml("brc-aaaa1111@x", "Biên nhận hồ sơ")));
        parsed.Subject.Should().Contain("Biên nhận");
        parsed.From.Should().Contain("dangkykinhdoanh.gov.vn");
        parsed.MessageId.Should().Be("m1@x"); // MimeKit trả Message-ID không gồm <>
        parsed.BodyText.Should().Contain("noi dung");
    }

    // ── Classify: G8 skeleton — chưa có mail mẫu → other ──────────────────

    [Fact]
    public void Classify_UnknownFormat_ReturnsOther_PendingReview()
    {
        var (cls, suggested, conf) = RegistrationMailParser.Classify(
            "Chào mừng quý khách", "noi dung khac", senderWhitelisted: true);
        cls.Should().Be("other");
        suggested.Should().BeNull();
        conf.Should().BeLessThan(0.5);
    }

    // ── [G8] keyword rules từ văn bản chính thức (TT 68/2025 + hướng dẫn cổng) ──

    [Theory]
    // Giấy biên nhận (bảng email #2 hướng dẫn cổng)
    [InlineData("Giấy biên nhận hồ sơ đăng ký doanh nghiệp", null, "receipt", null)]
    [InlineData("GIAY BIEN NHAN", "Hồ sơ đăng ký doanh nghiệp qua mạng điện tử", "receipt", null)]
    // Mẫu 48 TT 68/2025 — thông báo sửa đổi bổ sung
    [InlineData("Thông báo về việc sửa đổi, bổ sung hồ sơ đăng ký doanh nghiệp", null, "supplement", "SupplementRequested")]
    [InlineData("THÔNG BÁO", "đề nghị những nội dung cần sửa đổi, bổ sung trong hồ sơ", "supplement", "SupplementRequested")]
    // Kết quả: GCN → issued; từ chối → rejected
    [InlineData("Thông báo kết quả xử lý hồ sơ", "GIẤY CHỨNG NHẬN ĐĂNG KÝ DOANH NGHIỆP mã số doanh nghiệp 0400999888", "issued", "Issued")]
    [InlineData("Thông báo", "từ chối cấp Giấy chứng nhận đăng ký doanh nghiệp", "rejected", "Rejected")]
    public void Classify_OfficialKeywords_MapsClassification(
        string subject, string? body, string expectedCls, string? expectedStatus)
    {
        var (cls, suggested, conf) = RegistrationMailParser.Classify(
            subject, body, senderWhitelisted: true);
        cls.Should().Be(expectedCls);
        suggested.Should().Be(expectedStatus);
        conf.Should().BeGreaterThan(0.5);
    }

    [Fact]
    public void Classify_WhitelistSender_BoostsConfidence()
    {
        var (_, _, confTrusted) = RegistrationMailParser.Classify(
            "Giấy biên nhận hồ sơ đăng ký doanh nghiệp", null, senderWhitelisted: true);
        var (_, _, confUnknown) = RegistrationMailParser.Classify(
            "Giấy biên nhận hồ sơ đăng ký doanh nghiệp", null, senderWhitelisted: false);
        confTrusted.Should().BeGreaterThan(confUnknown);
    }

    [Theory]
    [InlineData("Sau khi xem xét Hồ sơ mã số: 123456789 đã nhận ngày", "123456789")]
    [InlineData("bộ hồ sơ đăng ký qua mạng điện tử mã số: 987654321", "987654321")]
    [InlineData("không có mã", null)]
    public void ExtractDossierRef_FindsHoSoMaSo(string body, string? expected)
        => RegistrationMailParser.ExtractDossierRef(body).Should().Be(expected);

    [Fact]
    public void SenderWhitelist_DkkdDomains()
    {
        RegistrationMailParser.IsPortalSender("noreply@dangkykinhdoanh.gov.vn").Should().BeTrue();
        RegistrationMailParser.IsPortalSender("abc@dkkd.gov.vn").Should().BeTrue();
        RegistrationMailParser.IsPortalSender("someone@gmail.com").Should().BeFalse();
    }

    // BUG-B6-1: MST chi nhánh dạng 10-3 phải bắt được (trước fix regex bỏ dấu gạch
    // → extract "0109999888" không bao giờ khớp IssuedTaxCode "0109999888-001").
    [Theory]
    [InlineData("Ma so doanh nghiep 0109999888-001 da cap", "0109999888-001")]
    [InlineData("MST: 0109999888001", "0109999888001")]
    [InlineData("MST 0109999888", "0109999888")]
    public void ExtractTaxCodes_BranchAndPlainFormats(string body, string expected)
        => RegistrationMailParser.ExtractTaxCodes(body).Should().Contain(expected);

    [Fact]
    public async Task Process_MstFallback_BranchTaxCode_MatchesCase()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var kase = SeedCase(db, "brc-cc33dd44@hs.x");
        kase.RecordIssuance("0109999888-001");
        await db.SaveChangesAsync();

        var mail = await NewIngest(db).ProcessAsync(new RawMail("<mst1@x>",
            Encoding.UTF8.GetBytes(Eml("dkkd.vanan@gmail.com", "Ket qua",
                body: "Ma so doanh nghiep 0109999888-001 da duoc cap.")),
            DateTime.UtcNow, "gmail"));

        mail.Should().NotBeNull();
        mail!.CaseId.Should().Be(kase.Id);
    }

    // ── Ingest: match / dedup / unmatched ─────────────────────────────────

    [Fact]
    public async Task Process_AliasMatch_LinksCase_CreatesEmlDoc()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var id8 = Guid.NewGuid().ToString("N")[..8];
        var kase = SeedCase(db, $"brc-{id8}@hs.timlathay.com");
        await db.SaveChangesAsync();

        var r2 = new FakeR2();
        var mail = await NewIngest(db, r2).ProcessAsync(new RawMail("<t1@x>",
            Encoding.UTF8.GetBytes(Eml($"brc-{id8}@hs.timlathay.com", "Bổ sung hồ sơ")),
            DateTime.UtcNow, "brevo"));

        mail.Should().NotBeNull();
        mail!.CaseId.Should().Be(kase.Id);
        mail.Confidence.Should().Be(1.0);
        mail.Suggestion.Should().Be(RegistrationMail.SuggestionState.Pending);
        r2.Uploaded.Should().Contain(u => u.Key.EndsWith(".eml"));

        var doc = await db.BusinessRegistrationCaseDocuments.IgnoreQueryFilters()
            .FirstAsync(d => d.CaseId == kase.Id);
        doc.DocKind.Should().Be("email");
        mail.MailDocId.Should().Be(doc.Id);
    }

    [Fact]
    public async Task Process_GmailPlusAlias_StripsAndMatches()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var kase = SeedCase(db, "dkkd.vanan+brcbb11cc22@gmail.com");
        await db.SaveChangesAsync();

        var mail = await NewIngest(db).ProcessAsync(new RawMail("<t2@x>",
            Encoding.UTF8.GetBytes(Eml("dkkd.vanan+brcbb11cc22@gmail.com", "x")),
            DateTime.UtcNow, "gmail"));

        mail!.CaseId.Should().Be(kase.Id);
    }

    [Fact]
    public async Task Process_UnmatchedMail_GoesToUnmatchedQueue()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var mail = await NewIngest(db).ProcessAsync(new RawMail("<t3@x>",
            Encoding.UTF8.GetBytes(Eml("someone@gmail.com", "random")),
            DateTime.UtcNow, "gmail"));

        mail.Should().NotBeNull();
        mail!.CaseId.Should().BeNull();
        mail.Classification.Should().Be("other");
        (await db.BusinessRegistrationMails.IgnoreQueryFilters()
            .CountAsync(m => m.CaseId == null)).Should().Be(1);
    }

    [Fact]
    public async Task Process_DuplicateMessageId_Deduped()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var raw = new RawMail("<dup@x>", Encoding.UTF8.GetBytes(Eml("a@b.c", "s")),
            DateTime.UtcNow, "gmail");

        var first = await NewIngest(db).ProcessAsync(raw);
        var second = await NewIngest(db).ProcessAsync(raw);

        first.Should().NotBeNull();
        second.Should().BeNull(); // dedup toàn cục
        (await db.BusinessRegistrationMails.IgnoreQueryFilters().CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Process_Fallback_PortalDossierRef_Matches()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var kase = SeedCase(db, "brc-aa11bb22@hs.x");
        kase.SetPortalDossierRef("HS-2026-987654");
        await db.SaveChangesAsync();

        var mail = await NewIngest(db).ProcessAsync(new RawMail("<t5@x>",
            Encoding.UTF8.GetBytes(Eml("noreply@dangkykinhdoanh.gov.vn",
                "Thông báo hồ sơ HS-2026-987654", body: "Hồ sơ HS-2026-987654 đã tiếp nhận")),
            DateTime.UtcNow, "gmail"));

        mail!.CaseId.Should().Be(kase.Id);
        mail.Confidence.Should().BeGreaterThan(0.5).And.BeLessThan(1.0);
    }

    // ── Suggestion apply/dismiss (human-in-the-loop) ──────────────────────

    [Fact]
    public async Task ApplySuggestion_TransitionsCase_WithMailSource()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var id8 = Guid.NewGuid().ToString("N")[..8];
        var kase = SeedCase(db, $"brc-{id8}@x");
        kase.TransitionTo(CaseStatus.CollectingDocs, note: "t");
        await db.SaveChangesAsync();

        var ingest = NewIngest(db);
        var mail = await ingest.ProcessAsync(new RawMail("<t6@x>",
            Encoding.UTF8.GetBytes(Eml($"brc-{id8}@x", "s")),
            DateTime.UtcNow, "gmail"));

        // suggestion classify=other → không auto-suggest status; admin đề xuất thủ công
        var userId = Guid.NewGuid();
        var applied = await ingest.ApplySuggestionAsync(mail!.Id, CaseStatus.DocsReady, userId);

        applied.Status.Should().Be(CaseStatus.DocsReady);
        mail.Suggestion.Should().Be(RegistrationMail.SuggestionState.Applied);
        var h = await db.BusinessRegistrationCaseStatusHistories.IgnoreQueryFilters()
            .OrderByDescending(x => x.At).FirstAsync(x => x.CaseId == kase.Id);
        h.Source.Should().StartWith("mail:");
    }

    [Fact]
    public async Task ApplySuggestion_Twice_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var id8 = Guid.NewGuid().ToString("N")[..8];
        var kase = SeedCase(db, $"brc-{id8}@x");
        kase.TransitionTo(CaseStatus.CollectingDocs, note: "t");
        await db.SaveChangesAsync();

        var ingest = NewIngest(db);
        var mail = await ingest.ProcessAsync(new RawMail("<t7@x>",
            Encoding.UTF8.GetBytes(Eml($"brc-{id8}@x", "s")), DateTime.UtcNow, "gmail"));
        await ingest.ApplySuggestionAsync(mail!.Id, CaseStatus.DocsReady, Guid.NewGuid());

        var act = () => ingest.ApplySuggestionAsync(mail.Id, CaseStatus.PackGenerated, Guid.NewGuid());
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task DismissSuggestion_MarksState_NoTransition()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var id8 = Guid.NewGuid().ToString("N")[..8];
        var kase = SeedCase(db, $"brc-{id8}@x");
        await db.SaveChangesAsync();

        var ingest = NewIngest(db);
        var mail = await ingest.ProcessAsync(new RawMail("<t8@x>",
            Encoding.UTF8.GetBytes(Eml($"brc-{id8}@x", "s")), DateTime.UtcNow, "gmail"));
        await ingest.DismissSuggestionAsync(mail!.Id);

        var reloaded = await db.BusinessRegistrationMails.IgnoreQueryFilters()
            .FirstAsync(m => m.Id == mail.Id);
        reloaded.Suggestion.Should().Be(RegistrationMail.SuggestionState.Dismissed);
        (await db.BusinessRegistrationCases.IgnoreQueryFilters().FirstAsync(c => c.Id == kase.Id))
            .Status.Should().Be(CaseStatus.Draft);
    }

    // ── Provider toggle + worker settings (shape only) ────────────────────

    [Fact]
    public void ProviderIds_AreStable()
    {
        RegistrationMailIngestService.Providers.Should().Contain(new[] { "gmail", "brevo", "cloudflare" });
    }
}
