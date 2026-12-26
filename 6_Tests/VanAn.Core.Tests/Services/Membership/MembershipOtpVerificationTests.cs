using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services.Membership;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using Xunit;

namespace VanAn.Core.Tests.Services.Membership;

/// <summary>
/// QC #210 (P0, 2026-12-25): Level1Otp phải EARN sau OTP-verify thật — guest chưa OTP
/// không được mặc định có level trong thang tin cậy.
/// QC #213 (P1): approve applicant đã-là-member → 409 nghiệp vụ rõ, không nổ 500 DB constraint;
/// member active không nộp được đơn mới (anti-gaming).
/// </summary>
public class MembershipOtpVerificationTests
{
    private static readonly TenantId HtxId = new(Guid.NewGuid());
    private static readonly Guid OfficerId = Guid.NewGuid();

    private static CreateMembershipApplicationRequest NewRequest(Guid customerId) =>
        new(HtxId.Value, customerId, MembershipType.OfficialMember,
            "Nguyễn Văn A", "0901234567", null, "Quận 1", ExpectedRole.Seller,
            null, "v1", "v1");

    private async Task<(TestContextScope scope, MembershipApplicationService sut, Customer customer)> SetupAsync(
        bool otpVerified)
    {
        var scope = VanAnDbContextTestFactory.Create();
        var htx = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant.CreateCompany(HtxId, "HTX OTP Test");
        htx.MarkAsHtx();
        scope.Context.Tenants.Add(htx);
        var customer = new Customer(HtxId, "Nguyễn Văn A", "0901234567");
        if (otpVerified) customer.MarkOtpVerified();
        scope.Context.Customers.Add(customer);
        await scope.Context.SaveChangesAsync();
        var sut = new MembershipApplicationService(scope.Context, NullLogger<MembershipApplicationService>.Instance);
        return (scope, sut, customer);
    }

    private void SeedLevel1Rule(TestContextScope scope)
    {
        var rs = HtxAdmissionRuleSet.Create(
            HtxId, MembershipType.OfficialMember, DateTime.UtcNow.Date.AddDays(-1),
            IdentityVerificationLevel.Level1Otp, false, null, null, null);
        scope.Context.HtxAdmissionRuleSets.Add(rs);
        scope.Context.SaveChanges();
    }

    // ══════════════ #210: OTP verification level ══════════════

    [Fact(DisplayName = "#210: guest chưa OTP → application Unverified, KHÔNG phải Level1Otp")]
    public async Task Create_GuestNoOtp_LevelUnverified()
    {
        var (scope, sut, customer) = await SetupAsync(otpVerified: false);
        using (scope)
        {
            var appId = await sut.CreateApplicationAsync(NewRequest(customer.Id));
            var app = await scope.Context.MembershipApplications.FindAsync(appId);
            app!.IdentityVerificationLevel.Should().Be(IdentityVerificationLevel.Unverified,
                "Level1Otp là bậc thang tin cậy phải earn — không được cấp mặc định cho guest");
        }
    }

    [Fact(DisplayName = "#210: customer đã OTP-verify → application Level1Otp")]
    public async Task Create_OtpVerified_Level1()
    {
        var (scope, sut, customer) = await SetupAsync(otpVerified: true);
        using (scope)
        {
            var appId = await sut.CreateApplicationAsync(NewRequest(customer.Id));
            var app = await scope.Context.MembershipApplications.FindAsync(appId);
            app!.IdentityVerificationLevel.Should().Be(IdentityVerificationLevel.Level1Otp);
        }
    }

    [Fact(DisplayName = "#210: rule yêu cầu Level1 + guest chưa OTP → approve bị CHẶN")]
    public async Task Approve_GuestNoOtp_WithLevel1Rule_Blocked()
    {
        var (scope, sut, customer) = await SetupAsync(otpVerified: false);
        using (scope)
        {
            SeedLevel1Rule(scope);
            var appId = await sut.CreateApplicationAsync(NewRequest(customer.Id));
            await sut.SubmitAsync(appId);

            await Assert.ThrowsAsync<AdmissionRuleViolationException>(
                () => sut.ApproveAsync(appId, OfficerId));
        }
    }

    [Fact(DisplayName = "#210: nộp hồ sơ khi chưa OTP nhưng verify TRƯỚC duyệt → approve được")]
    public async Task Approve_OtpAfterSubmit_ReSyncsAndPasses()
    {
        var (scope, sut, customer) = await SetupAsync(otpVerified: false);
        using (scope)
        {
            SeedLevel1Rule(scope);
            var appId = await sut.CreateApplicationAsync(NewRequest(customer.Id));
            await sut.SubmitAsync(appId);

            // Customer verify OTP sau khi nộp — đây là flow thật: wizard bắt OTP rồi mới duyệt
            var tracked = await scope.Context.Customers.FindAsync(customer.Id);
            tracked!.MarkOtpVerified();
            await scope.Context.SaveChangesAsync();

            var memberId = await sut.ApproveAsync(appId, OfficerId);
            memberId.Should().NotBeEmpty();
            var app = await scope.Context.MembershipApplications.FindAsync(appId);
            app!.IdentityVerificationLevel.Should().Be(IdentityVerificationLevel.Level1Otp,
                "evaluation phải re-sync level từ OTP hiện tại, không tin snapshot cũ");
        }
    }

    // ══════════════ #213: member collision ══════════════

    [Fact(DisplayName = "#213: member active không nộp được đơn mới (anti-gaming)")]
    public async Task Create_AlreadyActiveMember_Throws()
    {
        var (scope, sut, customer) = await SetupAsync(otpVerified: true);
        using (scope)
        {
            scope.Context.Members.Add(Member.CreateActive(
                HtxId, "HTX-0001", MembershipType.OfficialMember, memberCustomerId: customer.Id));
            await scope.Context.SaveChangesAsync();

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => sut.CreateApplicationAsync(NewRequest(customer.Id)));
            ex.Message.Should().Contain("đã là thành viên");
        }
    }

    [Fact(DisplayName = "#213: approve applicant đã-là-member → 409 nghiệp vụ rõ, không phải 500")]
    public async Task Approve_ApplicantAlreadyMember_ThrowsBusinessError()
    {
        var (scope, sut, customer) = await SetupAsync(otpVerified: true);
        using (scope)
        {
            var appId = await sut.CreateApplicationAsync(NewRequest(customer.Id));
            await sut.SubmitAsync(appId);

            // Member xuất hiện SAU khi nộp hồ sơ (vd approve song song / seed collision)
            scope.Context.Members.Add(Member.CreateActive(
                HtxId, "HTX-0002", MembershipType.OfficialMember, memberCustomerId: customer.Id));
            await scope.Context.SaveChangesAsync();

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => sut.ApproveAsync(appId, OfficerId));
            ex.Message.Should().Contain("đã là thành viên active",
                "phải là message nghiệp vụ rõ ràng — controller map 409 — không để DB constraint nổ 500");
        }
    }

    [Fact(DisplayName = "#213 regression: positive path vẫn approve bình thường")]
    public async Task Approve_NotMember_Approves()
    {
        var (scope, sut, customer) = await SetupAsync(otpVerified: true);
        using (scope)
        {
            var appId = await sut.CreateApplicationAsync(NewRequest(customer.Id));
            await sut.SubmitAsync(appId);
            var memberId = await sut.ApproveAsync(appId, OfficerId);
            memberId.Should().NotBeEmpty();
        }
    }
}
