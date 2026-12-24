using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services.Membership;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using Xunit;
namespace VanAn.Core.Tests.Services.Membership;

/// <summary>
/// HTX Admission Rules Phase 2c (task card: htx_admission_rules — 2026-12-24):
/// HtxAdmissionRuleService — CRUD versioning + evaluate preview.
/// </summary>
public class HtxAdmissionRuleServiceTests
{
    private static readonly TenantId HtxId = new(Guid.NewGuid());

    private async Task<(TestContextScope scope, HtxAdmissionRuleService sut)> SetupAsync()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var htx = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant.CreateCompany(HtxId, "HTX RuleSvc Test");
        htx.MarkAsHtx();
        scope.Context.Tenants.Add(htx);
        await scope.Context.SaveChangesAsync();
        var sut = new HtxAdmissionRuleService(scope.Context, NullLogger<HtxAdmissionRuleService>.Instance);
        return (scope, sut);
    }

    private static UpsertHtxAdmissionRuleSetRequest MakeRequest(
        string membershipType = "OfficialMember",
        string? verification = "Level2PersonalInfo",
        int? maxMembers = null) =>
        new(membershipType, verification, false, null, null, maxMembers, DateTime.UtcNow.Date);

    [Fact(DisplayName = "Create + List round-trip: ruleset lưu đủ fields")]
    public async Task Create_Then_List_ReturnsRuleSet()
    {
        var (scope, sut) = await SetupAsync();
        using (scope)
        {
            var id = await sut.CreateAsync(HtxId.Value, MakeRequest(verification: "Level3Kyc", maxMembers: 50));
            id.Should().NotBeEmpty();

            var list = await sut.ListAsync(HtxId.Value);
            list.Should().ContainSingle();
            var dto = list[0];
            dto.MembershipType.Should().Be("OfficialMember");
            dto.RequiredVerificationLevel.Should().Be("Level3Kyc");
            dto.MaxActiveMembers.Should().Be(50);
            dto.IsActive.Should().BeTrue();
        }
    }

    [Fact(DisplayName = "Versioning: tạo ruleset mới cùng loại → ruleset cũ tự deactivate")]
    public async Task Create_SecondVersion_DeactivatesPrevious()
    {
        var (scope, sut) = await SetupAsync();
        using (scope)
        {
            await sut.CreateAsync(HtxId.Value, MakeRequest(verification: "Level1Otp"));
            await sut.CreateAsync(HtxId.Value, MakeRequest(verification: "Level3Kyc"));

            var list = await sut.ListAsync(HtxId.Value);
            list.Should().HaveCount(2);
            list.Count(r => r.IsActive).Should().Be(1, "chỉ version mới nhất active");
            list.Single(r => r.IsActive).RequiredVerificationLevel.Should().Be("Level3Kyc");
        }
    }

    [Fact(DisplayName = "Versioning theo loại: ruleset loại khác KHÔNG bị deactivate")]
    public async Task Create_OtherType_KeepsBothActive()
    {
        var (scope, sut) = await SetupAsync();
        using (scope)
        {
            await sut.CreateAsync(HtxId.Value, MakeRequest(membershipType: "OfficialMember"));
            await sut.CreateAsync(HtxId.Value, MakeRequest(membershipType: "LinkedCapitalMember"));

            var list = await sut.ListAsync(HtxId.Value);
            list.Count(r => r.IsActive).Should().Be(2);
        }
    }

    [Fact(DisplayName = "Deactivate: ruleset ngừng active, vẫn còn trong list (audit history)")]
    public async Task Deactivate_KeepsInHistory()
    {
        var (scope, sut) = await SetupAsync();
        using (scope)
        {
            var id = await sut.CreateAsync(HtxId.Value, MakeRequest());
            await sut.DeactivateAsync(id, HtxId.Value);

            var list = await sut.ListAsync(HtxId.Value);
            list.Should().ContainSingle();
            list[0].IsActive.Should().BeFalse();
        }
    }

    [Fact(DisplayName = "Tenant isolation: update/deactivate ruleset của HTX khác → KeyNotFound")]
    public async Task Deactivate_WrongTenant_Throws()
    {
        var (scope, sut) = await SetupAsync();
        using (scope)
        {
            var id = await sut.CreateAsync(HtxId.Value, MakeRequest());
            var act = () => sut.DeactivateAsync(id, Guid.NewGuid());
            await act.Should().ThrowAsync<KeyNotFoundException>();
        }
    }

    [Fact(DisplayName = "Invalid enum values → ArgumentException")]
    public async Task Create_InvalidType_Throws()
    {
        var (scope, sut) = await SetupAsync();
        using (scope)
        {
            var act = () => sut.CreateAsync(HtxId.Value, MakeRequest(membershipType: "NotAType"));
            await act.Should().ThrowAsync<ArgumentException>();
        }
    }

    [Fact(DisplayName = "EvaluateApplication: không ruleset → null (backward compatible)")]
    public async Task Evaluate_NoRuleSet_ReturnsNull()
    {
        var (scope, sut) = await SetupAsync();
        using (scope)
        {
            var customer = new Customer(HtxId, "Nguyễn Văn B", "0909998877");
            scope.Context.Customers.Add(customer);
            await scope.Context.SaveChangesAsync();
            var app = MembershipApplication.Create(HtxId, customer.Id, MembershipType.OfficialMember,
                "Nguyễn Văn B", "0909998877", null, null, ExpectedRole.Seller);
            scope.Context.MembershipApplications.Add(app);
            await scope.Context.SaveChangesAsync();

            var result = await sut.EvaluateApplicationAsync(app.Id);
            result.Should().BeNull();
        }
    }

    [Fact(DisplayName = "EvaluateApplication: có violation → HasViolations + HasBlockers đúng, không side effect")]
    public async Task Evaluate_WithViolation_ReturnsPreview()
    {
        var (scope, sut) = await SetupAsync();
        using (scope)
        {
            await sut.CreateAsync(HtxId.Value, MakeRequest(verification: "Level3Kyc"));
            var customer = new Customer(HtxId, "Nguyễn Văn C", "0909998866");
            scope.Context.Customers.Add(customer);
            await scope.Context.SaveChangesAsync();
            var app = MembershipApplication.Create(HtxId, customer.Id, MembershipType.OfficialMember,
                "Nguyễn Văn C", "0909998866", null, null, ExpectedRole.Seller);
            app.Submit();
            scope.Context.MembershipApplications.Add(app);
            await scope.Context.SaveChangesAsync();

            var result = await sut.EvaluateApplicationAsync(app.Id);
            result.Should().NotBeNull();
            result!.HasViolations.Should().BeTrue();
            result.HasBlockers.Should().BeTrue();
            result.Violations.Should().ContainSingle(v => v.Severity == "Blocker");

            // Không side effect: hồ sơ vẫn Submitted, không audit fields
            var reloaded = await scope.Context.MembershipApplications.FindAsync(app.Id);
            reloaded!.Status.Should().Be(ApplicationStatus.Submitted);
            reloaded.AdmissionOverrideReason.Should().BeNull();
        }
    }
}
