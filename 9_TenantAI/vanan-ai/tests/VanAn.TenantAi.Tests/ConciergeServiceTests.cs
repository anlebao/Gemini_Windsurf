using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.TenantAi.Api.Services;
using VanAn.TenantAi.Contracts;
using VanAn.TenantAi.Domain;
using VanAn.TenantAi.Infra;
using Xunit;

namespace VanAn.TenantAi.Tests;

/// <summary>
/// Interaction Ecosystem I3 — platform concierge pipeline (/v1/concierge/chat).
///   T1 — LLM off → degraded fallback, ai.chat.degraded MeterOnly
///   T2 — LLM on → answer + ai.chat.message; tenant text sanitized into the prompt (T-I8)
///   T3 — messageId replay dedupes (no second LLM call, stored answer returned)
///   T4 — context sanitize strips injection chars (defense-in-depth, T-I8)
///   T5 — session persists under the ctx tenant (platform pseudo-tenant), channel "concierge"
/// </summary>
public sealed class ConciergeServiceTests
{
    private static readonly Guid PlatformTenant = Guid.Parse("00000000-0000-0000-0000-00000000c1e1");

    private static TenantAiDbContext NewDb()
    {
        var options = new DbContextOptionsBuilder<TenantAiDbContext>()
            .UseInMemoryDatabase($"concierge-{Guid.NewGuid()}")
            .Options;
        return new TenantAiDbContext(options);
    }

    private static ConciergeService NewService(TenantAiDbContext db, FakeLlmChatClient llm, RecordingIngestQueue ingest)
        => new(db, llm, ingest, new ConfigurationBuilder().Build(), NullLogger<ConciergeService>.Instance);

    [Fact(DisplayName = "T1: LLM disabled → degraded fallback + ai.chat.degraded MeterOnly")]
    public async Task Chat_LlmOff_Degrades()
    {
        var db = NewDb();
        var llm = new FakeLlmChatClient { Enabled = false };
        var ingest = new RecordingIngestQueue();
        var svc = NewService(db, llm, ingest);

        var resp = await svc.ChatAsync(PlatformTenant, "sess-1", "m1", "tìm quán phở",
            [new ConciergeContextItem("store", "Phở An Tâm", "12 Lê Lợi")], CancellationToken.None);

        Assert.True(resp.Degraded);
        Assert.Contains("kết quả", resp.Answer);
        Assert.Equal(0, llm.Calls);
        var evt = Assert.Single(ingest.Events);
        Assert.Equal(MeteringServiceCodes.ChatDegraded, evt.ServiceCode);
        Assert.Equal(PlatformTenant, evt.TenantId);
    }

    [Fact(DisplayName = "T2: LLM on → answer + ai.chat.message; prompt cites only sanitized candidates")]
    public async Task Chat_LlmOn_AnswersWithSanitizedContext()
    {
        var db = NewDb();
        var llm = new FakeLlmChatClient();
        var ingest = new RecordingIngestQueue();
        var svc = NewService(db, llm, ingest);

        var resp = await svc.ChatAsync(PlatformTenant, "sess-2", "m2", "quán nào gần đây",
            [new ConciergeContextItem("store", "Phở <script>inject</script> Tâm", "{evil}|`cmd`")],
            CancellationToken.None);

        Assert.False(resp.Degraded);
        Assert.Equal(1, llm.Calls);
        var prompt = llm.Prompts[0];
        Assert.Contains("Phở", prompt);
        Assert.DoesNotContain("<script>", prompt);   // T-I8: structural chars stripped
        Assert.DoesNotContain("{evil}", prompt);
        var evt = Assert.Single(ingest.Events);
        Assert.Equal(MeteringServiceCodes.ChatMessage, evt.ServiceCode);
    }

    [Fact(DisplayName = "T3: messageId replay → stored answer, no second LLM call (G8)")]
    public async Task Chat_Replay_Dedupes()
    {
        var db = NewDb();
        var llm = new FakeLlmChatClient();
        var ingest = new RecordingIngestQueue();
        var svc = NewService(db, llm, ingest);

        var first = await svc.ChatAsync(PlatformTenant, "sess-3", "m3", "xin chào", [], CancellationToken.None);
        var second = await svc.ChatAsync(PlatformTenant, "sess-3", "m3", "xin chào", [], CancellationToken.None);

        Assert.Equal(first.Answer, second.Answer);
        Assert.Equal(1, llm.Calls);
    }

    [Fact(DisplayName = "T4: context sanitize — length cap + blank detail dropped from prompt")]
    public async Task Chat_SanitizesContextLength()
    {
        var db = NewDb();
        var llm = new FakeLlmChatClient();
        var svc = NewService(db, llm, new RecordingIngestQueue());

        var longName = new string('x', 300);
        await svc.ChatAsync(PlatformTenant, "sess-4", "m4", "tìm gì đó",
            [new ConciergeContextItem("store", longName, "   "),
             new ConciergeContextItem("store", "   ", "name trắng — phải bị loại")],
            CancellationToken.None);

        var prompt = llm.Prompts[0];
        Assert.DoesNotContain(longName, prompt);                    // capped at 120 chars
        Assert.DoesNotContain("name trắng", prompt);                // blank-name item dropped
        Assert.DoesNotContain("—   ", prompt);                      // blank detail never renders
    }

    [Fact(DisplayName = "T5: session persists under the ctx tenant with channel concierge")]
    public async Task Chat_PersistsPlatformSession()
    {
        var db = NewDb();
        var svc = NewService(db, new FakeLlmChatClient(), new RecordingIngestQueue());

        await svc.ChatAsync(PlatformTenant, "sess-5", "m5", "hi", [], CancellationToken.None);

        var session = await db.ConversationSessions.SingleAsync();
        Assert.Equal(PlatformTenant, session.TenantId);
        Assert.Equal("concierge", session.Channel);
        Assert.Equal(2, await db.ConversationMessages.CountAsync()); // user + assistant turn
    }

    [Fact(DisplayName = "T6: prompt cấm liệt kê lại tên/địa chỉ — thẻ kết quả đã hiển thị (dư thông tin)")]
    public async Task Chat_Prompt_ForbidsReListing()
    {
        var db = NewDb();
        var llm = new FakeLlmChatClient();
        var svc = NewService(db, llm, new RecordingIngestQueue());

        await svc.ChatAsync(PlatformTenant, "sess-6", "m6", "có quán cà phê nào",
            [new ConciergeContextItem("store", "Vạn An Cafe", "12 Nguyễn thị Dưỡng")],
            CancellationToken.None);

        var prompt = llm.Prompts[0];
        Assert.Contains("KHÔNG liệt kê lại", prompt);   // card renders listing — text must not repeat
        Assert.Contains("thẻ kết quả", prompt);
        Assert.Contains("tối đa 2 câu", prompt);
    }
}
