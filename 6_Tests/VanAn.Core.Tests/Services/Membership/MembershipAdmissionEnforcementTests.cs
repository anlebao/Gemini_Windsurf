using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services.Membership;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using Xunit;
namespace VanAn.Core.Tests.Services.Membership;

/// <summary>
/// HTX Admission Rules Phase 2b (task card: htx_admission_rules — 2026-12-24):
/// enforcement trong MembershipApplicationService.ApproveAsync — fail-closed + override có audit.
/// </summary>
public class MembershipAdmissionEnforcementTests
{
    private static readonly TenantId HtxId = new(Guid.NewGuid());
    private static readonly Guid OfficerId = Guid.NewGuid();

    private async Task<(TestContextScope scope, MembershipApplicationService sut, Guid applicationId)> SetupAsync(
        Action<TestContextScope>? seedExtra = null,
        string? region = "Quận 1",
        ExpectedRole role = ExpectedRole.Seller)
    {
        var scope = VanAnDbContextTestFactory.Create();
        var htx = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant.CreateCompany(HtxId, "HTX Admission Test");
        htx.MarkAsHtx();
        scope.Context.Tenants.Add(htx);
        var customer = new Customer(HtxId, "Nguyễn Văn A", "0901234567");
        // QC #210: applicant thực tế đã OTP-verify (wizard bắt) — tests ở đây không nhắm vào
        // verification level nên seed verified sẵn; level rules vẫn đúng nghĩa (Level1 < Level3
        // vẫn bị chặn như cũ). Test riêng cho #210: MembershipOtpVerificationTests.
        customer.MarkOtpVerified();
        scope.Context.Customers.Add(customer);
        await scope.Context.SaveChangesAsync();

        var app = MembershipApplication.Create(
            HtxId, customer.Id, MembershipType.OfficialMember,
            "Nguyễn Văn A", "0901234567", null, region, role);
        app.Submit();
        scope.Context.MembershipApplications.Add(app);
        await scope.Context.SaveChangesAsync();

        seedExtra?.Invoke(scope);

        var sut = new MembershipApplicationService(scope.Context, NullLogger<MembershipApplicationService>.Instance);
        return (scope, sut, app.Id);
    }

    private void SeedRuleSet(TestContextScope scope,
        IdentityVerificationLevel? requiredVerification = null,
        bool capitalFeeRequired = false,
        string? allowedRegions = null,
        string? allowedRoles = null,
        int? maxActiveMembers = null,
        bool isActive = true,
        MembershipType appliesTo = MembershipType.OfficialMember)
    {
        var rs = HtxAdmissionRuleSet.Create(
            HtxId, appliesTo, DateTime.UtcNow.Date.AddDays(-1),
            requiredVerification, capitalFeeRequired, allowedRegions, allowedRoles, maxActiveMembers);
        if (!isActive) rs.Deactivate();
        scope.Context.HtxAdmissionRuleSets.Add(rs);
        scope.Context.SaveChanges();
    }

    [Fact(DisplayName = "Backward compat: không có ruleset → approve bình thường như hiện tại")]
    public async Task Approve_NoRuleSet_Works()
    {
        var (scope, sut, appId) = await SetupAsync();
        using (scope)
        {
            var memberId = await sut.ApproveAsync(appId, OfficerId);
            memberId.Should().NotBeEmpty();
            var app = await scope.Context.MembershipApplications.FindAsync(appId);
            app!.Status.Should().Be(ApplicationStatus.Approved);
            app.AdmissionOverrideReason.Should().BeNull();
            app.AdmissionRuleViolationsSnapshot.Should().BeNull();
        }
    }

    [Fact(DisplayName = "Blocker violation + không override → throw, hồ sơ vẫn Submitted, không tạo member")]
    public async Task Approve_BlockerNoOverride_Throws()
    {
        var (scope, sut, appId) = await SetupAsync(seedExtra: sc =>
            SeedRuleSet(sc, requiredVerification: IdentityVerificationLevel.Level3Kyc));
        using (scope)
        {
            var act = () => sut.ApproveAsync(appId, OfficerId);
            var ex = (await act.Should().ThrowAsync<AdmissionRuleViolationException>()).Which;
            ex.Violations.Should().ContainSingle();
            ex.Message.Should().Contain("Xác minh danh tính");

            var app = await scope.Context.MembershipApplications.FindAsync(appId);
            app!.Status.Should().Be(ApplicationStatus.Submitted, "hồ sơ không được approve khi bị chặn");
            scope.Context.Members.Count().Should().Be(0, "không được tạo member khi bị chặn");
        }
    }

    [Fact(DisplayName = "Blocker violation + có override → approve thành công, audit ghi đủ reason + snapshot")]
    public async Task Approve_BlockerWithOverride_SucceedsWithAudit()
    {
        var (scope, sut, appId) = await SetupAsync(seedExtra: sc =>
            SeedRuleSet(sc, requiredVerification: IdentityVerificationLevel.Level3Kyc));
        using (scope)
        {
            var memberId = await sut.ApproveAsync(appId, OfficerId, overrideReason: "Hội đồng quản trị họp ngày 20/12 quyết định kết nạp ngoại lệ theo Điều 12");
            memberId.Should().NotBeEmpty();

            var app = await scope.Context.MembershipApplications.FindAsync(appId);
            app!.Status.Should().Be(ApplicationStatus.Approved);
            app.AdmissionOverrideReason.Should().Contain("kết nạp ngoại lệ");
            app.AdmissionRuleViolationsSnapshot.Should().Contain("[CHẶN]");
            app.AdmissionRuleViolationsSnapshot.Should().Contain("Xác minh danh tính");
        }
    }

    [Fact(DisplayName = "Rules pass hoàn toàn → approve, không ghi audit fields")]
    public async Task Approve_RulesPass_NoAuditFields()
    {
        var (scope, sut, appId) = await SetupAsync(seedExtra: sc =>
            SeedRuleSet(sc, requiredVerification: IdentityVerificationLevel.Level1Otp,
                allowedRegions: "Quận 1", allowedRoles: "Seller"));
        using (scope)
        {
            await sut.ApproveAsync(appId, OfficerId);
            var app = await scope.Context.MembershipApplications.FindAsync(appId);
            app!.Status.Should().Be(ApplicationStatus.Approved);
            app.AdmissionOverrideReason.Should().BeNull();
            app.AdmissionRuleViolationsSnapshot.Should().BeNull();
        }
    }

    [Fact(DisplayName = "Warning-only (region ngoài danh sách) → KHÔNG chặn, approve được, snapshot ghi cảnh báo")]
    public async Task Approve_RegionWarningOnly_DoesNotBlock()
    {
        var (scope, sut, appId) = await SetupAsync(
            seedExtra: sc => SeedRuleSet(sc, allowedRegions: "Quận 3;Quận 5"),
            region: "Hà Nội");
        using (scope)
        {
            // Không cần override — warning không bao giờ chặn
            var memberId = await sut.ApproveAsync(appId, OfficerId);
            memberId.Should().NotBeEmpty();

            var app = await scope.Context.MembershipApplications.FindAsync(appId);
            app!.Status.Should().Be(ApplicationStatus.Approved);
            app.AdmissionOverrideReason.Should().BeNull("warning không cần override");
            app.AdmissionRuleViolationsSnapshot.Should().Contain("[CẢNH BÁO]");
        }
    }

    [Fact(DisplayName = "Ruleset IsActive=false → bỏ qua, approve bình thường")]
    public async Task Approve_InactiveRuleSet_Ignored()
    {
        var (scope, sut, appId) = await SetupAsync(seedExtra: sc =>
            SeedRuleSet(sc, requiredVerification: IdentityVerificationLevel.Level4Manual, isActive: false));
        using (scope)
        {
            await sut.ApproveAsync(appId, OfficerId);
            var app = await scope.Context.MembershipApplications.FindAsync(appId);
            app!.Status.Should().Be(ApplicationStatus.Approved);
        }
    }

    [Fact(DisplayName = "Ruleset của loại thành viên khác → không áp dụng")]
    public async Task Approve_RuleSetForOtherType_Ignored()
    {
        var (scope, sut, appId) = await SetupAsync(seedExtra: sc =>
            SeedRuleSet(sc, requiredVerification: IdentityVerificationLevel.Level4Manual,
                appliesTo: MembershipType.LinkedCapitalMember));
        using (scope)
        {
            await sut.ApproveAsync(appId, OfficerId);
            var app = await scope.Context.MembershipApplications.FindAsync(appId);
            app!.Status.Should().Be(ApplicationStatus.Approved);
        }
    }

    [Fact(DisplayName = "MaxActiveMembers đạt trần → blocker chặn approve")]
    public async Task Approve_MaxMembersReached_Blocked()
    {
        var (scope, sut, appId) = await SetupAsync(seedExtra: sc =>
        {
            // Seed 2 active OfficialMembers + ruleset trần 2
            for (var i = 0; i < 2; i++)
            {
                var m = Member.CreateActive(HtxId, $"MEM-TST-{i:D6}", MembershipType.OfficialMember,
                    memberCustomerId: Guid.NewGuid(), memberTenantId: null);
                sc.Context.Members.Add(m);
            }
            sc.Context.SaveChanges();
            SeedRuleSet(sc, maxActiveMembers: 2);
        });
        using (scope)
        {
            var act = () => sut.ApproveAsync(appId, OfficerId);
            var ex = (await act.Should().ThrowAsync<AdmissionRuleViolationException>()).Which;
            ex.Message.Should().Contain("trần");
        }
    }

    [Fact(DisplayName = "MaxActiveMembers chưa đạt trần → approve bình thường")]
    public async Task Approve_MaxMembersNotReached_Passes()
    {
        var (scope, sut, appId) = await SetupAsync(seedExtra: sc =>
        {
            var m = Member.CreateActive(HtxId, "MEM-TST-000001", MembershipType.OfficialMember,
                memberCustomerId: Guid.NewGuid(), memberTenantId: null);
            sc.Context.Members.Add(m);
            sc.Context.SaveChanges();
            SeedRuleSet(sc, maxActiveMembers: 5);
        });
        using (scope)
        {
            await sut.ApproveAsync(appId, OfficerId);
            var app = await scope.Context.MembershipApplications.FindAsync(appId);
            app!.Status.Should().Be(ApplicationStatus.Approved);
        }
    }
}
