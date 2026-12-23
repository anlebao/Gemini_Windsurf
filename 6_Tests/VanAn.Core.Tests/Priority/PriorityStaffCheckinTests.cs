using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Gateway.Services.Priority;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR6E TDD (SRS v2.1 CI-D): staff-initiated check-in — double-gate VIP+eligibility,
/// audit append-only, rate-limit 30/phút/staff, mechanism gate.
/// </summary>
public class PriorityStaffCheckinTests
{
    private static readonly Guid TenantX = Guid.Parse("20000000-0000-0000-0000-0000000000b1");
    private static readonly Guid Staff1 = Guid.Parse("50000000-0000-0000-0000-000000000001");
    private static readonly Guid Session1 = Guid.Parse("40000000-0000-0000-0000-000000000001");
    private static readonly DateTime T0 = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
    private const string Phone = "0901234567";

    private sealed class Fixture : IDisposable
    {
        public TestContextScope Scope { get; }
        public PriorityStaffCheckinService Svc { get; }
        public Guid CustomerId { get; }
        public Mock<IPrioritySessionGatewayService> Sessions { get; }

        public Fixture(
            bool vipActive = true,
            PriorityEligibility eligibility = PriorityEligibility.Allowed,
            bool forwardOk = true,
            bool mechanismOn = true)
        {
            Scope = VanAnDbContextTestFactory.Create();

            var customer = new Customer(new TenantId(Guid.Empty), "Khách Test", Phone, null);
            Scope.Context.Customers.Add(customer);
            Scope.Context.SaveChanges();
            CustomerId = customer.Id;

            if (vipActive)
            {
                var m = PriorityMembership.Create(CustomerId, T0.AddDays(-1));
                m.SetLevel(PriorityMembershipLevel.Premium, T0.AddDays(-1));
                m.SetStatus(PriorityMembershipStatus.Active, T0.AddDays(-1));
                Scope.Context.PriorityMemberships.Add(m);
                Scope.Context.SaveChanges();
            }

            Sessions = new Mock<IPrioritySessionGatewayService>();
            Sessions.Setup(s => s.EvaluateEligibilityAsync(TenantX, CustomerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(eligibility);
            Sessions.Setup(s => s.ForwardCheckInAsync(TenantX, It.IsAny<InternalCheckInForward>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() =>
                {
                    var resp = new HttpResponseMessage(forwardOk
                        ? System.Net.HttpStatusCode.Created
                        : System.Net.HttpStatusCode.InternalServerError);
                    if (forwardOk)
                        resp.Content = new StringContent(
                            $"{{\"sessionId\":\"{Session1}\",\"existing\":false}}", null, "application/json");
                    return resp;
                });

            var gate = new Mock<VanAn.CoreHub.Services.Priority.IPriorityMechanismGate>();
            gate.Setup(g => g.IsActiveAsync(PriorityMechanism.CheckinStaffInitiated, TenantX, It.IsAny<CancellationToken>()))
                .ReturnsAsync(mechanismOn);

            Svc = new PriorityStaffCheckinService(Scope.Context, Sessions.Object, gate.Object, new StaffCheckinRateLimiter());
        }

        public void Dispose() => Scope.Dispose();
    }

    [Fact(DisplayName = "PR6E-T6: VIP + eligibility OK → check-in thành công + audit row đủ fields")]
    public async Task HappyPath_CreatesAuditRow()
    {
        using var f = new Fixture();
        var result = await f.Svc.CheckInAsync(TenantX, Staff1, Phone, T0);

        result.Success.Should().BeTrue();
        result.SessionId.Should().Be(Session1);

        var audit = f.Scope.Context.PriorityStaffCheckinAudits.IgnoreQueryFilters().Single();
        audit.TenantRef.Should().Be(TenantX);
        audit.StaffUserId.Should().Be(Staff1);
        audit.CustomerId.Should().Be(f.CustomerId);
        audit.SessionId.Should().Be(Session1);
        audit.CreatedAtUtc.Should().Be(T0);
    }

    [Fact(DisplayName = "PR6E-T6b: forward nhận đúng method Manual + source staff")]
    public async Task Forward_ReceivesManualStaffSource()
    {
        using var f = new Fixture();
        await f.Svc.CheckInAsync(TenantX, Staff1, Phone, T0);

        f.Sessions.Verify(s => s.ForwardCheckInAsync(TenantX,
            It.Is<InternalCheckInForward>(fwd =>
                fwd.Method == nameof(PriorityCheckInMethod.Manual) && fwd.Source == "staff"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(DisplayName = "PR6E-T7a: khách không phải VIP → not_vip, không forward không audit")]
    public async Task NotVip_Refused()
    {
        using var f = new Fixture(vipActive: false);
        var result = await f.Svc.CheckInAsync(TenantX, Staff1, Phone, T0);

        result.Success.Should().BeFalse();
        result.Error.Should().Be("not_vip");
        f.Scope.Context.PriorityStaffCheckinAudits.IgnoreQueryFilters().Should().BeEmpty();
        f.Sessions.Verify(s => s.ForwardCheckInAsync(It.IsAny<Guid>(), It.IsAny<InternalCheckInForward>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact(DisplayName = "PR6E-T7b: consent bị từ chối → consent_denied")]
    public async Task ConsentDenied_Refused()
    {
        using var f = new Fixture(eligibility: PriorityEligibility.ConsentDenied);
        var result = await f.Svc.CheckInAsync(TenantX, Staff1, Phone, T0);
        result.Error.Should().Be("consent_denied");
    }

    [Fact(DisplayName = "PR6E-T7c: mechanism OFF → mechanism_disabled")]
    public async Task MechanismOff_Refused()
    {
        using var f = new Fixture(mechanismOn: false);
        var result = await f.Svc.CheckInAsync(TenantX, Staff1, Phone, T0);
        result.Error.Should().Be("mechanism_disabled");
    }

    [Fact(DisplayName = "PR6E-T8: forward fail → forward_failed, không audit row")]
    public async Task ForwardFail_NoAudit()
    {
        using var f = new Fixture(forwardOk: false);
        var result = await f.Svc.CheckInAsync(TenantX, Staff1, Phone, T0);

        result.Error.Should().Be("forward_failed");
        f.Scope.Context.PriorityStaffCheckinAudits.IgnoreQueryFilters().Should().BeEmpty();
    }

    [Fact(DisplayName = "PR6E-T9: rate-limit — 30 lần đầu OK, lần 31 trong cùng phút → chặn; window trượt sau 1 phút")]
    public void RateLimit_30PerMinute()
    {
        var limiter = new StaffCheckinRateLimiter();
        for (var i = 0; i < 30; i++)
            limiter.TryAcquire(Staff1, T0.AddSeconds(i)).Should().BeTrue($"request #{i + 1} trong limit");

        limiter.TryAcquire(Staff1, T0.AddSeconds(30)).Should().BeFalse("request 31 vượt 30/phút");
        limiter.TryAcquire(Guid.NewGuid(), T0.AddSeconds(30)).Should().BeTrue("staff khác không bị ảnh hưởng");
        limiter.TryAcquire(Staff1, T0.AddSeconds(61)).Should().BeTrue("window trượt sau 1 phút");
    }

    [Fact(DisplayName = "PR6E-T9b: phone không tồn tại → customer_not_found")]
    public async Task PhoneNotFound()
    {
        using var f = new Fixture();
        var result = await f.Svc.CheckInAsync(TenantX, Staff1, "0909999999", T0);
        result.Error.Should().Be("customer_not_found");
    }

    [Fact(DisplayName = "PR6E-T10: phone format +84 vẫn resolve được (tail-9 match)")]
    public async Task PhonePlus84_Resolves()
    {
        using var f = new Fixture();
        var result = await f.Svc.CheckInAsync(TenantX, Staff1, "+84901234567", T0);
        result.Success.Should().BeTrue();
    }
}
