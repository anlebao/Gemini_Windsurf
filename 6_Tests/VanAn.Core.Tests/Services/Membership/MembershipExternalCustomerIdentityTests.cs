using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services.Membership;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using Xunit;

namespace VanAn.Core.Tests.Services.Membership;

/// <summary>
/// 2026-12-14 regression (prod incident): ApplicantCustomerId là EXTERNAL identity reference —
/// customer master nằm ở ShopERP SQLite per-tenant (multi-VPS), KHÔNG bắt buộc row trong PG
/// Customers. Trước fix: FK cứng ConsentRecords/MembershipApplications/Members → Customers
/// gây 500 cho mọi customer chưa sync PG → user thấy "Không thể ghi nhận xác nhận Điều lệ".
///
/// SQLite in-memory enforce FK thật → nếu FK quay lại (regression), các test này FAIL.
/// </summary>
public class MembershipExternalCustomerIdentityTests
{
    private static readonly TenantId HtxId = new(Guid.NewGuid());

    /// <summary>Seed CHỈ tenant HTX — cố ý KHÔNG seed customer (giả lập customer chưa sync PG).</summary>
    private static async Task<TestContextScope> SetupHtxOnlyAsync()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var htx = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant.CreateCompany(HtxId, "HTX Test");
        htx.MarkAsHtx();
        scope.Context.Tenants.Add(htx);
        await scope.Context.SaveChangesAsync();
        return scope;
    }

    [Fact(DisplayName = "Consent ghi nhận được khi customer KHÔNG có row trong PG Customers")]
    public async Task Consent_WithoutPgCustomer_Succeeds()
    {
        using var scope = await SetupHtxOnlyAsync();
        var externalCustomerId = Guid.NewGuid();   // customer chỉ tồn tại ở ShopERP SQLite
        var sut = new ConsentService(scope.Context, NullLogger<ConsentService>.Instance);

        var consentId = await sut.RecordConsentAsync(
            HtxId.Value, externalCustomerId, ConsentDocumentType.Charter, "v2026-09-01");

        consentId.Should().NotBeEmpty();
    }

    [Fact(DisplayName = "Tạo hồ sơ được khi customer KHÔNG có row trong PG Customers")]
    public async Task CreateApplication_WithoutPgCustomer_Succeeds()
    {
        using var scope = await SetupHtxOnlyAsync();
        var externalCustomerId = Guid.NewGuid();
        var sut = new MembershipApplicationService(scope.Context, NullLogger<MembershipApplicationService>.Instance);

        var appId = await sut.CreateApplicationAsync(new CreateMembershipApplicationRequest(
            HtxTenantId: HtxId.Value,
            ApplicantCustomerId: externalCustomerId,
            MembershipType: MembershipType.OfficialMember,
            FullName: "Nguyễn Văn A",
            PhoneNumber: "0901234567",
            Email: null,
            Region: null,
            ExpectedRole: ExpectedRole.Seller,
            CharterVersion: "v2026-09-01",
            ConsentVersion: "v1"));

        appId.Should().NotBeEmpty();
    }

    [Fact(DisplayName = "Member (approve flow) tạo được khi customer KHÔNG có row trong PG Customers")]
    public async Task Member_WithoutPgCustomer_Succeeds()
    {
        using var scope = await SetupHtxOnlyAsync();
        var externalCustomerId = Guid.NewGuid();

        var member = Member.CreateActive(
            HtxId, "MEM-0001", MembershipType.OfficialMember, memberCustomerId: externalCustomerId);
        scope.Context.Members.Add(member);
        var act = async () => await scope.Context.SaveChangesAsync();

        await act.Should().NotThrowAsync();
    }
}
