using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.CoreHub.Services.Privacy;
using PrivacyRequestPagedResult = VanAn.CoreHub.Services.Privacy.PagedResult<VanAn.CoreHub.Services.Privacy.PrivacyRequestDto>;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;
using VanAn.ShopERP.Components.Pages.Admin;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR5C T4: Admin Privacy Requests page — SLA 72h badges (OnTrack/DueSoon/Overdue),
/// StartReview, Complete (Fulfilled + resolution notes), and filter queries.
/// </summary>
public sealed class PrivacyRequestsAdminTests : ComponentTestBase
{
    private static PrivacyRequestDto MakeRequest(
        Guid id,
        PrivacyRequestType type,
        PrivacyRequestStatus status,
        PrivacySlaState sla,
        double remainingHours,
        string? customerNote = null) => new(
        RequestId: id,
        CustomerId: Guid.NewGuid(),
        Type: type,
        Status: status,
        Outcome: PrivacyRequestOutcome.None,
        RequestedAtUtc: DateTime.UtcNow.AddHours(-10),
        DueAtUtc: DateTime.UtcNow.AddHours(remainingHours),
        StartedReviewAtUtc: status == PrivacyRequestStatus.UnderReview ? DateTime.UtcNow.AddHours(-2) : null,
        CompletedAtUtc: null,
        CancelledAtUtc: null,
        ResolutionNotes: null,
        SlaState: sla,
        SlaRemainingHours: remainingHours,
        CustomerNote: customerNote);

    [Fact(DisplayName = "PR5C T4a: PrivacyRequests renders SLA badges for OnTrack, DueSoon, and Overdue")]
    public void RendersSlaBadges_ForAllSlaStates()
    {
        var onTrackId = Guid.NewGuid();
        var dueSoonId = Guid.NewGuid();
        var overdueId = Guid.NewGuid();

        var mockApi = new Mock<IPrivacyRequestsAdminApiClient>();
        mockApi.Setup(a => a.ListRequestsAsync(
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrivacyRequestPagedResult(
                new[]
                {
                    MakeRequest(onTrackId, PrivacyRequestType.Access, PrivacyRequestStatus.Submitted, PrivacySlaState.OnTrack, 60.0),
                    MakeRequest(dueSoonId, PrivacyRequestType.Erasure, PrivacyRequestStatus.UnderReview, PrivacySlaState.DueSoon, 8.5),
                    MakeRequest(overdueId, PrivacyRequestType.Restriction, PrivacyRequestStatus.UnderReview, PrivacySlaState.Overdue, -4.2)
                },
                1, 20, 3));

        Services.AddSingleton(mockApi.Object);

        var cut = RenderComponent<PrivacyRequests>();

        cut.Find($"[data-testid='privacy-sla-{onTrackId}']").TextContent.Trim().Should().Be("OnTrack");
        cut.Find($"[data-testid='privacy-sla-{onTrackId}']").ClassList.Should().Contain("bg-success");

        cut.Find($"[data-testid='privacy-sla-{dueSoonId}']").TextContent.Trim().Should().Be("DueSoon");
        cut.Find($"[data-testid='privacy-sla-{dueSoonId}']").ClassList.Should().Contain("bg-warning");

        cut.Find($"[data-testid='privacy-sla-{overdueId}']").TextContent.Trim().Should().Be("Overdue");
        cut.Find($"[data-testid='privacy-sla-{overdueId}']").ClassList.Should().Contain("bg-danger");
    }

    [Fact(DisplayName = "PR5C T4b: PrivacyRequests StartReview and Complete actions call API and reload")]
    public void StartReview_AndComplete_CallApiAndReload()
    {
        var submittedId = Guid.NewGuid();
        var inReviewId = Guid.NewGuid();
        var listCalls = 0;

        var mockApi = new Mock<IPrivacyRequestsAdminApiClient>();
        mockApi.Setup(a => a.ListRequestsAsync(
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                listCalls++;
                return new PrivacyRequestPagedResult(
                    new[]
                    {
                        MakeRequest(submittedId, PrivacyRequestType.Access, PrivacyRequestStatus.Submitted, PrivacySlaState.OnTrack, 50.0),
                        MakeRequest(inReviewId, PrivacyRequestType.Erasure, PrivacyRequestStatus.UnderReview, PrivacySlaState.DueSoon, 6.0)
                    },
                    1, 20, 2);
            });

        mockApi.Setup(a => a.StartReviewAsync(submittedId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MakeRequest(submittedId, PrivacyRequestType.Access, PrivacyRequestStatus.UnderReview, PrivacySlaState.OnTrack, 50.0));
        mockApi.Setup(a => a.CompleteAsync(inReviewId, "Fulfilled", "Đã xoá dữ liệu theo yêu cầu", It.IsAny<CancellationToken>()))
            .ReturnsAsync(MakeRequest(inReviewId, PrivacyRequestType.Erasure, PrivacyRequestStatus.Completed, PrivacySlaState.Closed, 0));

        Services.AddSingleton(mockApi.Object);

        var cut = RenderComponent<PrivacyRequests>();

        // Start review
        cut.Find($"[data-testid='privacy-start-review-{submittedId}']").Click();
        mockApi.Verify(a => a.StartReviewAsync(submittedId, It.IsAny<CancellationToken>()), Times.Once);

        // Complete with Fulfilled + notes
        cut.Find($"[data-testid='privacy-complete-{inReviewId}']").Click();
        cut.Find("[data-testid='privacy-action-notes']").Change("Đã xoá dữ liệu theo yêu cầu");
        cut.Find("[data-testid='privacy-action-confirm']").Click();
        mockApi.Verify(a => a.CompleteAsync(inReviewId, "Fulfilled", "Đã xoá dữ liệu theo yêu cầu", It.IsAny<CancellationToken>()), Times.Once);

        listCalls.Should().Be(3);
    }

    [Fact(DisplayName = "PR5C T4c: PrivacyRequests filters forward status, type, and overdueOnly to API")]
    public void Filters_ForwardQueryParametersToApi()
    {
        var mockApi = new Mock<IPrivacyRequestsAdminApiClient>();
        mockApi.Setup(a => a.ListRequestsAsync(
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrivacyRequestPagedResult(Array.Empty<PrivacyRequestDto>(), 1, 20, 0));

        Services.AddSingleton(mockApi.Object);

        var cut = RenderComponent<PrivacyRequests>();
        cut.Find("[data-testid='privacy-status-filter']").Change("UnderReview");
        cut.Find("[data-testid='privacy-overdue-filter']").Change(true);

        mockApi.Verify(a => a.ListRequestsAsync("UnderReview", null, true, 1, 20, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(DisplayName = "Review-F2: PrivacyRequests renders CustomerNote column so admin reads the customer's message")]
    public void RendersCustomerNote_WhenPresent()
    {
        var withNoteId = Guid.NewGuid();
        var noNoteId = Guid.NewGuid();

        var mockApi = new Mock<IPrivacyRequestsAdminApiClient>();
        mockApi.Setup(a => a.ListRequestsAsync(
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrivacyRequestPagedResult(
                new[]
                {
                    MakeRequest(withNoteId, PrivacyRequestType.Erasure, PrivacyRequestStatus.Submitted, PrivacySlaState.OnTrack, 60.0,
                        customerNote: "Chỉ xoá ảnh, giữ lịch sử mua hàng"),
                    MakeRequest(noNoteId, PrivacyRequestType.Access, PrivacyRequestStatus.Submitted, PrivacySlaState.OnTrack, 60.0)
                },
                1, 20, 2));

        Services.AddSingleton(mockApi.Object);

        var cut = RenderComponent<PrivacyRequests>();

        cut.Find($"[data-testid='privacy-customer-note-{withNoteId}']").TextContent.Trim()
            .Should().Be("Chỉ xoá ảnh, giữ lịch sử mua hàng");
        cut.Find($"[data-testid='privacy-customer-note-{noNoteId}']").TextContent.Trim()
            .Should().Be("—");
    }
}
