using Moq;
using VanAn.ShopERP.Components.Pages.Priority;
using VanAn.ShopERP.Modules.Priority;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR2B (task_pr2b §6): PriorityInbox bUnit — T28, T29. Positive-data asserts only:
/// T28 sees the consented name/tier/constraint chip; T29 sees the generic card with
/// actions and NO name/preferences when enforcement denies.
/// </summary>
public class PriorityInboxComponentTests : ComponentTestBase
{
    private static readonly Guid SessionA = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private sealed class StubInboxService : IPriorityStaffInboxService
    {
        public List<PriorityInboxItem> Items { get; set; } = new();
        public Task<PriorityInboxResult> GetInboxAsync(
            Guid tenantId, Guid staffUserId, bool includeCompleted, int take, CancellationToken ct)
            => Task.FromResult(new PriorityInboxResult(true, Items));
        public Task<PriorityMutationResult> AcknowledgeAsync(Guid tenantId, Guid sessionId, Guid staffUserId, CancellationToken ct)
            => Task.FromResult(PriorityMutationResult.Ok());
        public Task<PriorityMutationResult> AssignAsync(Guid tenantId, Guid sessionId, Guid actorUserId, bool actorIsOwner, Guid targetStaffUserId, CancellationToken ct)
            => Task.FromResult(PriorityMutationResult.Ok());
        public Task<PriorityMutationResult> CompleteAsync(Guid tenantId, Guid sessionId, Guid staffUserId, bool actorIsOwner, CancellationToken ct)
            => Task.FromResult(PriorityMutationResult.Ok());
    }

    private sealed class StubGuidanceService : IPriorityGuidanceService
    {
        public Task<PriorityGuidanceResult> GetForStaffAsync(
            Guid staffUserId, Guid tenantId, Guid sessionId, bool includeAi, CancellationToken ct)
            => Task.FromResult(new PriorityGuidanceResult(false, "feature_off", null));
    }

    private StubInboxService RegisterInbox(List<PriorityInboxItem> items)
    {
        var stub = new StubInboxService { Items = items };
        Services.AddSingleton<IPriorityStaffInboxService>(stub);
        // PR4B: PriorityInbox render PriorityGuidancePanel — inject dep bắt buộc (T2).
        Services.AddSingleton<IPriorityGuidanceService, StubGuidanceService>();
        // PR4A: card render PriorityConciergeCallbackPanel → VoiceCallPanel.
        Services.AddSingleton(new Mock<IPriorityConciergeShopClient>().Object);
        Services.AddSingleton<VanAn.UI.Platform.Components.Realtime.VoiceCallCoordinator>();
        return stub;
    }

    private static PriorityInboxItem Item(
        string displayName,
        string? salutation = null,
        string? tier = null,
        int? points = null,
        IReadOnlyList<PriorityPreferenceChip>? prefs = null,
        int? visitCount = null,
        DateTime? lastVisit = null)
        => new(SessionA, "Active", "Qr", DateTime.UtcNow.AddMinutes(-12), DateTime.UtcNow.AddHours(3),
            null, null,
            new PriorityMiniProfile(SessionA, displayName, salutation, tier, points,
                prefs ?? Array.Empty<PriorityPreferenceChip>(), visitCount, lastVisit,
                new List<string> { "BasicProfile" }));

    // ── T28: positive data — consented fields render ─────────────────────────

    [Fact(DisplayName = "T28: consented profile renders preferred name, salutation, tier, constraint chip first")]
    public void T28_Renders_Consented_Profile()
    {
        RegisterInbox(new List<PriorityInboxItem>
        {
            Item("Hùng", "anh", "Gold", 240,
                prefs: new List<PriorityPreferenceChip>
                {
                    new("Constraint", "Dị ứng đậu phộng"),
                    new("Like", "Trà đào"),
                },
                visitCount: 4, lastVisit: DateTime.UtcNow.AddDays(-2))
        });

        var cut = RenderComponent<PriorityInbox>();
        var markup = cut.Markup;

        Assert.Contains("Hùng", markup);
        Assert.Contains("anh", markup);
        Assert.Contains("Gold", markup);
        Assert.Contains("240", markup);
        Assert.Contains("Dị ứng đậu phộng", markup);
        Assert.Contains("Trà đào", markup);
        Assert.Contains("4", markup);

        // Constraint chip renders before Like chip (INV-03 order).
        Assert.True(
            markup.IndexOf("Dị ứng đậu phộng", StringComparison.Ordinal)
            < markup.IndexOf("Trà đào", StringComparison.Ordinal));

        // Positive-data structure: the card exists + action buttons.
        Assert.NotEmpty(cut.FindAll("[data-testid='priority-inbox-card']"));
        Assert.NotEmpty(cut.FindAll("[data-testid='priority-acknowledge-btn']"));
        Assert.NotEmpty(cut.FindAll("[data-testid='priority-complete-btn']"));
    }

    // ── T29: denied → generic card, no name/prefs, actions still work ────────

    [Fact(DisplayName = "T29: enforcement denied → generic card only — no name/tier/prefs, actions present")]
    public void T29_Generic_Card_When_Denied()
    {
        RegisterInbox(new List<PriorityInboxItem>
        {
            Item("Khách Priority") // all profile fields null
        });

        var cut = RenderComponent<PriorityInbox>();
        var markup = cut.Markup;

        Assert.Contains("Khách Priority", markup);
        Assert.DoesNotContain("Hùng", markup);
        Assert.DoesNotContain("Gold", markup);
        Assert.DoesNotContain("Dị ứng", markup);
        Assert.Empty(cut.FindAll("[data-testid='priority-chip']"));

        // Card + actions still render — staff can still acknowledge/complete.
        Assert.NotEmpty(cut.FindAll("[data-testid='priority-inbox-card']"));
        Assert.NotEmpty(cut.FindAll("[data-testid='priority-acknowledge-btn']"));
        Assert.NotEmpty(cut.FindAll("[data-testid='priority-complete-btn']"));
    }

    [Fact(DisplayName = "T29b: empty inbox → positive empty state, no cards")]
    public void T29b_Empty_State()
    {
        RegisterInbox(new List<PriorityInboxItem>());
        var cut = RenderComponent<PriorityInbox>();
        Assert.Contains("Chưa có khách Priority", cut.Markup);
        Assert.Empty(cut.FindAll("[data-testid='priority-inbox-card']"));
    }
}
