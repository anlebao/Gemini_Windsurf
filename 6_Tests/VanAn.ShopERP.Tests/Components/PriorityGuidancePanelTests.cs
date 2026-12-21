using Microsoft.Extensions.DependencyInjection;
using VanAn.ShopERP.Components.Priority;
using VanAn.ShopERP.Modules.Priority;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR4B (task_pr4b §7.4 T29–T30): PriorityGuidancePanel — consent missing → trạng
/// thái trung lập không render label; constraint trước preference; AI chỉ chạy sau click.
/// </summary>
public class PriorityGuidancePanelTests : ComponentTestBase
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid SessionId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid StaffUser = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private sealed class StubGuidance : IPriorityGuidanceService
    {
        public PriorityGuidanceResult Next { get; set; } = new(false, "missing_personalization", null);
        public int Calls;
        public bool LastIncludeAi;
        public Task<PriorityGuidanceResult> GetForStaffAsync(
            Guid staffUserId, Guid tenantId, Guid sessionId, bool includeAi, CancellationToken ct)
        {
            Calls++;
            LastIncludeAi = includeAi;
            return Task.FromResult(Next);
        }
    }

    private StubGuidance Register(PriorityGuidanceResult result)
    {
        var stub = new StubGuidance { Next = result };
        Services.AddSingleton<IPriorityGuidanceService>(stub);
        return stub;
    }

    private static readonly PriorityGuidanceResult Denied =
        new(false, "missing_personalization", null);

    private static readonly PriorityGuidanceResult WithCards = new(true, null,
        new PriorityGuidanceResponse(SessionId,
            new[]
            {
                new PriorityGuidanceCard("constraint", "Ràng buộc", "dị ứng sữa", "critical", "ev", 0),
                new PriorityGuidanceCard("preference", "Gu khách", "Ít đường", "info", "ev", 1)
            },
            null, "priority-guidance-v1"));

    [Fact(DisplayName = "T29: consent missing → trạng thái trung lập, không render label, không nút AI")]
    public void T29_ConsentMissing_NeutralState()
    {
        var stub = Register(Denied);
        var cut = RenderComponent<PriorityGuidancePanel>(p => p
            .Add(x => x.SessionId, SessionId)
            .Add(x => x.TenantId, TenantA)
            .Add(x => x.StaffUserId, StaffUser));

        Assert.Contains("chưa chia sẻ", cut.Markup);
        Assert.DoesNotContain("Ít đường", cut.Markup);
        Assert.DoesNotContain("dị ứng", cut.Markup);
        Assert.DoesNotContain("Gợi ý bằng AI", cut.Markup);
        Assert.Equal(1, stub.Calls);
        Assert.False(stub.LastIncludeAi); // lần đầu luôn rule-only
    }

    [Fact(DisplayName = "T30: constraint trước preference; AI click hiển thị disclaimer, không auto-fire")]
    public void T30_ConstraintFirst_AiExplicit()
    {
        var stub = Register(WithCards);
        var cut = RenderComponent<PriorityGuidancePanel>(p => p
            .Add(x => x.SessionId, SessionId)
            .Add(x => x.TenantId, TenantA)
            .Add(x => x.StaffUserId, StaffUser));

        var markup = cut.Markup;
        Assert.True(markup.IndexOf("dị ứng sữa") < markup.IndexOf("Ít đường"));
        Assert.Contains("Gợi ý bằng AI", markup);
        Assert.Equal(1, stub.Calls); // chưa click → AI chưa gọi

        // Click → service gọi lại với includeAi=true + disclaimer render
        var aiResult = new PriorityGuidanceResult(true, null,
            new PriorityGuidanceResponse(SessionId,
                new[] { new PriorityGuidanceCard("constraint", "Ràng buộc", "dị ứng sữa", "critical", "ev", 0) },
                new PriorityAiGuidanceResult("ready", "Nên hỏi lại vị ngọt.", new[] { "Kiểm tra dị ứng." }),
                "priority-guidance-v1"));
        stub.Next = aiResult;
        cut.Find("[data-testid='priority-guidance-ai-btn']").Click();

        Assert.True(stub.LastIncludeAi);
        Assert.Equal(2, stub.Calls);
        Assert.Contains("kiểm tra", cut.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("AI chỉ hỗ trợ", cut.Markup);
    }
}
