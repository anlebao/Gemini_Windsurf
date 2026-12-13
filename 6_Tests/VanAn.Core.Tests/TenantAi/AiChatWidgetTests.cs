using Bunit;
using Bunit.JSInterop;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Components.Ai;
using VanAn.UI.Platform.Components.Realtime;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Realtime;
using Xunit;

namespace VanAn.Core.Tests.TenantAi;

/// <summary>
/// Task AI-P4 — AiChatWidget bUnit tests: render gate (aiEnabled), product card →
/// cart callback, fallback khi AI down.
/// </summary>
public class AiChatWidgetTests : TestContext
{
    private static readonly Guid TenantId = Guid.NewGuid();

    public AiChatWidgetTests()
    {
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        JSInterop.Mode = JSRuntimeMode.Loose; // localStorage + scrollToBottom → default
    }

    private sealed class FakeAiChatClient : IAiChatClient
    {
        public AiWidgetConfig? Config { get; set; } =
            new(true, "Bé AI", "Chào bạn!", ["Menu hôm nay?"]);
        public AiChatResult? ChatResult { get; set; }
        public int SendCalls { get; private set; }
        public string? LastSessionId { get; private set; }
        public string? LastMessageId { get; private set; }
        public string? LastText { get; private set; }
        public string? LastChannel { get; private set; }

        public Task<AiWidgetConfig?> GetWidgetConfigAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(Config);

        public Task<IReadOnlyList<AiSessionMessage>?> GetSessionMessagesAsync(Guid tenantId,
            string sessionId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiSessionMessage>?>([]);

        public Task<AiChatResult?> SendChatAsync(Guid tenantId, string sessionId, string messageId,
            string text, string? locale = null, string? channel = null, CancellationToken ct = default)
        {
            SendCalls++;
            LastSessionId = sessionId;
            LastMessageId = messageId;
            LastText = text;
            LastChannel = channel;
            return Task.FromResult(ChatResult);
        }

        public Task<AiChatResult?> SearchAiAsync(Guid tenantId, string query, CancellationToken ct = default)
            => Task.FromResult<AiChatResult?>(null);
    }

    private IRenderedComponent<AiChatWidget> Render(FakeAiChatClient client,
        Action<AiProductCardItem>? onAddToCart = null, string? channel = null)
    {
        Services.AddSingleton<IAiChatClient>(client);
        return RenderComponent<AiChatWidget>(p => p
            .Add(w => w.TenantId, TenantId)
            .Add(w => w.Channel, channel)
            .Add(w => w.OnAddToCart, onAddToCart ?? (_ => { })));
    }

    [Fact]
    public void Widget_RendersBubble_WhenAiEnabled()
    {
        var cut = Render(new FakeAiChatClient());
        cut.WaitForAssertion(() =>
            cut.Find("button.vanan-ai-bubble-btn").Should().NotBeNull());
    }

    [Fact]
    public void Widget_RendersNothing_WhenAiDisabled()
    {
        var cut = Render(new FakeAiChatClient { Config = new AiWidgetConfig(false, null, null, null) });
        cut.WaitForAssertion(() =>
            cut.Markup.Should().NotContain("vanan-ai-bubble-btn"));
    }

    [Fact]
    public void Widget_RendersNothing_WhenServiceDown_NullConfig()
    {
        var cut = Render(new FakeAiChatClient { Config = null });
        cut.WaitForAssertion(() =>
            cut.Markup.Should().NotContain("vanan-ai-bubble-btn"));
    }

    [Fact]
    public void Open_ShowsPanel_GreetingAndSuggestions()
    {
        var cut = Render(new FakeAiChatClient());
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Bé AI");
            cut.Markup.Should().Contain("Chào bạn!");
            cut.Markup.Should().Contain("Menu hôm nay?");
        });
    }

    [Fact]
    public void Send_AppendsUserAndAssistantMessages()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Quán có phở chay 80k.", [], [], 0.9, false, null, false, false)
        };
        var cut = Render(client);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        cut.Find(".vanan-ai-panel input").Input("Quán có phở chay không?");
        cut.Find("button.vanan-ai-send").Click();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Quán có phở chay không?");
            cut.Markup.Should().Contain("Quán có phở chay 80k.");
        });
        client.SendCalls.Should().Be(1);
        client.LastText.Should().Be("Quán có phở chay không?");
        client.LastSessionId.Should().NotBeNullOrEmpty();
        client.LastMessageId.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void SuggestionChip_ResendsCorrectedTerm()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Mình chưa rõ ý bạn.", [], [], 0.1, false, null, false, false,
                Suggestion: "Phở bò")
        };
        var cut = Render(client);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        cut.Find(".vanan-ai-panel input").Input("quán có món pho bot không");
        cut.Find("button.vanan-ai-send").Click();

        var chips = cut.FindAll("[data-testid^='btn-suggest-']");
        chips.Should().HaveCount(1);
        chips.First().TextContent.Should().Contain("Phở bò");

        chips.First().Click();
        cut.WaitForAssertion(() => client.SendCalls.Should().Be(2));
        client.LastText.Should().Be("Phở bò");
    }

    [Fact]
    public void NoSuggestionChip_WhenResultHasNone()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("ok", [], [], 0.9, false, null, false, false)
        };
        var cut = Render(client);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        cut.Find(".vanan-ai-panel input").Input("xin chào");
        cut.Find("button.vanan-ai-send").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("ok"));
        cut.FindAll("[data-testid^='btn-suggest-']").Should().BeEmpty();
    }

    [Fact]
    public void Send_ForwardsChannelParameter_ForAttribution()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("ok", [], [], 0.9, false, null, false, false)
        };
        var cut = Render(client, channel: "ai_link");
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        cut.Find(".vanan-ai-panel input").Input("Xin chào");
        cut.Find("button.vanan-ai-send").Click();

        cut.WaitForAssertion(() => client.LastChannel.Should().Be("ai_link"));
    }

    [Fact]
    public void ProductCard_AddToCart_InvokesCallbackWithSnapshot()
    {
        var product = new AiProductCardItem(Guid.NewGuid(), "Phở chay", 80_000m, null);
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Gợi ý:", [product], ["product:1"], 0.9, false, null, false, false)
        };
        AiProductCardItem? added = null;
        var cut = Render(client, p => added = p);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        cut.Find(".vanan-ai-panel input").Input("Có món chay không?");
        cut.Find("button.vanan-ai-send").Click();

        cut.WaitForAssertion(() => cut.Find(".vanan-ai-product-card"));
        cut.Markup.Should().Contain("Phở chay");
        cut.Markup.Should().Contain("80.000");

        cut.Find(".vanan-ai-product-card button").Click();
        cut.WaitForAssertion(() => added.Should().NotBeNull());
        added!.ProductId.Should().Be(product.ProductId);
        added.Name.Should().Be("Phở chay");
        added.Price.Should().Be(80_000m);
        cut.Markup.Should().Contain("Đã thêm");
    }

    [Fact]
    public void Send_ClientError_ShowsFallbackMessage()
    {
        var client = new FakeAiChatClient { ChatResult = null }; // transport error → null
        var cut = Render(client);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        cut.Find(".vanan-ai-panel input").Input("test");
        cut.Find("button.vanan-ai-send").Click();

        cut.WaitForAssertion(() =>
            cut.Markup.Should().Contain("Trợ lý AI tạm nghỉ"));
    }

    // === Task AI-P8 — unified widget: AI-first + human handoff ===

    private IRenderedComponent<AiChatWidget> RenderUnified(
        FakeAiChatClient client,
        Action<string?>? onDraft = null,
        bool humanAvailable = true,
        RenderFragment? humanContent = null)
    {
        Services.AddSingleton<IAiChatClient>(client);
        return RenderComponent<AiChatWidget>(p => p
            .Add(w => w.TenantId, TenantId)
            .Add(w => w.HumanChatAvailable, humanAvailable)
            .Add(w => w.OnDraftRequest, onDraft ?? (_ => { }))
            .Add(w => w.HumanContent, humanContent ?? (builder => builder.AddContent(0, "HUMAN-PANEL"))));
    }

    [Fact]
    public void Handoff_ButtonShown_SwitchesToHumanMode()
    {
        var cut = RenderUnified(new FakeAiChatClient());
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        cut.Find("button.vanan-ai-tab-human").Click();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Cửa hàng");
            cut.Markup.Should().Contain("HUMAN-PANEL");
            cut.Find("button.vanan-ai-tab-human.active").Should().NotBeNull();
            cut.Find("button.vanan-ai-tab-ai").Should().NotBeNull();
        });
    }

    [Fact]
    public void Handoff_BackToAi_KeepsAiHistory()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Câu trả lời AI.", [], [], 0.9, false, null, false, false)
        };
        var cut = RenderUnified(client);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));
        cut.Find(".vanan-ai-panel input").Input("Có phở chay không?");
        cut.Find("button.vanan-ai-send").Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Câu trả lời AI."));

        cut.Find("button.vanan-ai-tab-human").Click();
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-tab-ai"));
        cut.Find("button.vanan-ai-tab-ai").Click();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Câu trả lời AI.");
            cut.Markup.Should().Contain("Có phở chay không?");
        });
    }

    [Fact]
    public void Handoff_RefusedMessage_ChipEscalatesWithUserText()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Xin lỗi, mình không biết.", [], [], 0.1, true, "out_of_scope", false, false)
        };
        string? draft = "UNSET";
        var cut = RenderUnified(client, d => draft = d);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        cut.Find(".vanan-ai-panel input").Input("Quán có nhận order 200 phần không?");
        cut.Find("button.vanan-ai-send").Click();

        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-escalate"));
        cut.Find("button.vanan-ai-escalate").Click();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("HUMAN-PANEL");
            cut.Markup.Should().Contain("Cửa hàng");
        });
        draft.Should().Be("Quán có nhận order 200 phần không?");
    }

    [Fact]
    public void Handoff_RefusedChip_DraftTruncatedTo500()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Từ chối.", [], [], 0.1, true, "out_of_scope", false, false)
        };
        string? draft = null;
        var cut = RenderUnified(client, d => draft = d);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        var longText = new string('x', 800);
        cut.Find(".vanan-ai-panel input").Input(longText);
        cut.Find("button.vanan-ai-send").Click();

        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-escalate").Click());
        cut.WaitForAssertion(() => draft.Should().HaveLength(500));
    }

    [Fact]
    public void Handoff_Disabled_NoButtonsNoChips()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Từ chối.", [], [], 0.1, true, "out_of_scope", false, false)
        };
        var cut = RenderUnified(client, humanAvailable: false);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        cut.Find(".vanan-ai-panel input").Input("test refuse");
        cut.Find("button.vanan-ai-send").Click();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Từ chối.");
            cut.Markup.Should().NotContain("vanan-ai-tab"); // no human channel → no mode tabs
            cut.Markup.Should().NotContain("vanan-ai-escalate");
            cut.Markup.Should().NotContain("HUMAN-PANEL");
        });
    }

    [Fact]
    public void Handoff_AiDisabled_OpensStraightToHumanMode()
    {
        var client = new FakeAiChatClient { Config = new AiWidgetConfig(false, null, null, null) };
        var cut = RenderUnified(client);

        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Cửa hàng");
            cut.Markup.Should().Contain("HUMAN-PANEL");
            cut.Markup.Should().NotContain("vanan-ai-tab"); // no tabs — human only
        });
    }

    [Fact]
    public void Handoff_AiDown_NullConfig_StillShowsHumanBubble()
    {
        var client = new FakeAiChatClient { Config = null }; // service down
        var cut = RenderUnified(client);

        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HUMAN-PANEL"));
    }

    [Fact]
    public void Handoff_EscalateToRealtimePanel_PrefillsDraft()
    {
        // Store-level flow: refuse CTA → OnDraftRequest → host passes draft to
        // RealtimeChatPanel.InitialDraft → input prefilled for the customer.
        Services.AddSingleton<IRealtimeChatClient>(new FakeRealtimeChatClient());
        Services.AddSingleton<IRealtimeEndpointProvider>(new StubEndpoints());
        var subjectId = Guid.NewGuid();
        string? draft = null;

        RenderFragment humanContent = builder =>
        {
            builder.OpenComponent<RealtimeChatPanel>(0);
            builder.AddAttribute(1, "SubjectType", "Shop");
            builder.AddAttribute(2, "SubjectId", subjectId);
            builder.AddAttribute(3, "InitialDraft", draft);
            builder.CloseComponent();
        };

        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Mình không trả lời được câu này.", [], [], 0.1, true, "out_of_scope", false, false)
        };
        var cut = RenderUnified(client, d => draft = d, humanContent: humanContent);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        cut.Find(".vanan-ai-panel input").Input("Có giao hàng tận nơi không?");
        cut.Find("button.vanan-ai-send").Click();
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-escalate").Click());

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("chat-panel");
            draft.Should().Be("Có giao hàng tận nơi không?");
            cut.Find(".chat-panel input").GetAttribute("value")
                .Should().Be("Có giao hàng tận nơi không?");
        });
    }

    // === SF-W1 — PendingQuestion / unread badge / OnHumanOpened ===

    private IRenderedComponent<AiChatWidget> RenderW1(
        FakeAiChatClient client,
        string? pendingQuestion = null,
        Action<string?>? onPendingChanged = null,
        int unread = 0,
        Action? onHumanOpened = null)
    {
        Services.AddSingleton<IAiChatClient>(client);
        return RenderComponent<AiChatWidget>(p => p
            .Add(w => w.TenantId, TenantId)
            .Add(w => w.PendingQuestion, pendingQuestion)
            .Add(w => w.PendingQuestionChanged, onPendingChanged ?? (_ => { }))
            .Add(w => w.HumanUnreadCount, unread)
            .Add(w => w.OnHumanOpened, onHumanOpened ?? (() => { })));
    }

    [Fact]
    public void PendingQuestion_OpensPanel_AutoSends_Once()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Còn slot 3h chiều.", [], [], 0.9, false, null, false, false)
        };
        string? bound = "UNSET";
        var cut = RenderW1(client, "Còn lịch trống chiều nay?", v => bound = v);

        cut.WaitForAssertion(() =>
        {
            client.SendCalls.Should().Be(1);
            client.LastText.Should().Be("Còn lịch trống chiều nay?");
            bound.Should().BeNull(); // PendingQuestionChanged fired → host clears
            cut.Markup.Should().Contain("vanan-ai-panel");
            cut.Markup.Should().Contain("Còn lịch trống chiều nay?");
        });
    }

    [Fact]
    public void PendingQuestion_AiDisabled_NeverSends()
    {
        var client = new FakeAiChatClient { Config = new AiWidgetConfig(false, null, null, null) };
        var cut = RenderW1(client, "test question");
        // Give the component a beat — must NOT send (no session in human-only mode).
        cut.WaitForAssertion(() => cut.Markup.Should().BeEmpty());
        client.SendCalls.Should().Be(0);
    }

    [Fact]
    public void UnreadBadge_Renders_WhenPositive()
    {
        var cut = RenderW1(new FakeAiChatClient(), unread: 3);
        cut.WaitForAssertion(() =>
            cut.Find(".vanan-ai-unread").TextContent.Trim().Should().Be("3"));
    }

    [Fact]
    public void UnreadBadge_Hidden_WhenZero()
    {
        var cut = RenderW1(new FakeAiChatClient(), unread: 0);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Should().NotBeNull());
        cut.FindAll(".vanan-ai-unread").Should().BeEmpty();
    }

    [Fact]
    public void UnreadBadge_Capped9Plus()
    {
        var cut = RenderW1(new FakeAiChatClient(), unread: 12);
        cut.WaitForAssertion(() =>
            cut.Find(".vanan-ai-unread").TextContent.Trim().Should().Be("9+"));
    }

    [Fact]
    public void OnHumanOpened_Fired_WhenSwitchingToHuman()
    {
        var calls = 0;
        Services.AddSingleton<IAiChatClient>(new FakeAiChatClient());
        var cut = RenderComponent<AiChatWidget>(p => p
            .Add(w => w.TenantId, TenantId)
            .Add(w => w.HumanChatAvailable, true)
            .Add(w => w.OnHumanOpened, () => calls++)
            .Add(w => w.HumanContent, builder => builder.AddContent(0, "HUMAN")));

        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-tab-human").Click());
        cut.WaitForAssertion(() => calls.Should().Be(1));
    }

    // === Task W3f — TTS speak modes: off | summary | full + persist + stop affordance ===

    private IRenderedComponent<AiChatWidget> RenderTts(
        FakeAiChatClient client, string? storedMode = null, bool speakOk = true)
    {
        JSInterop.Setup<bool>("vananVoiceInput.isSupported").SetResult(false);
        JSInterop.Setup<bool>("vananVoiceTts.isSupported").SetResult(true);
        if (storedMode is not null)
            JSInterop.Setup<string>("vananVoiceTts.getMode").SetResult(storedMode);
        JSInterop.Setup<bool>("vananVoiceTts.speak", _ => true).SetResult(speakOk);
        Services.AddSingleton<IAiChatClient>(client);
        return RenderComponent<AiChatWidget>(p => p
            .Add(w => w.TenantId, TenantId)
            .Add(w => w.VoiceEnabled, true)
            .Add(w => w.OnAddToCart, _ => { }));
    }

    private static void OpenPanel(IRenderedComponent<AiChatWidget> cut)
    {
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));
    }

    private static void SendAndWaitForReply(IRenderedComponent<AiChatWidget> cut, string reply)
    {
        OpenPanel(cut);
        cut.Find(".vanan-ai-panel input").Input("câu hỏi");
        cut.Find("button.vanan-ai-send").Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain(reply));
    }

    private static string AutoSpeakIcon(IRenderedComponent<AiChatWidget> cut)
        => cut.Find("[data-testid='btn-tts-autospeak'] i").GetAttribute("class") ?? string.Empty;

    [Fact]
    public void TtsMode_DefaultSummary_WhenStorageEmpty()
    {
        var cut = RenderTts(new FakeAiChatClient()); // getMode Loose → null
        OpenPanel(cut);
        cut.WaitForAssertion(() =>
        {
            var icon = AutoSpeakIcon(cut);
            icon.Should().Contain("bi-megaphone");
            icon.Should().NotContain("bi-megaphone-fill");
            icon.Should().NotContain("bi-volume-mute");
        });
        JSInterop.Invocations.Should().Contain(i => i.Identifier == "vananVoiceTts.getMode");
    }

    [Fact]
    public void TtsMode_LoadedFromStorage()
    {
        var cut = RenderTts(new FakeAiChatClient(), storedMode: "full");
        OpenPanel(cut);
        cut.WaitForAssertion(() => AutoSpeakIcon(cut).Should().Contain("bi-megaphone-fill"));
    }

    [Fact]
    public void TtsMode_Cycle_WritesSetModeInOrder()
    {
        var cut = RenderTts(new FakeAiChatClient(), storedMode: "summary");
        OpenPanel(cut);
        cut.WaitForAssertion(() => cut.Find("[data-testid='btn-tts-autospeak']").Should().NotBeNull());
        cut.Find("[data-testid='btn-tts-autospeak']").Click(); // summary→full
        cut.Find("[data-testid='btn-tts-autospeak']").Click(); // full→off
        cut.Find("[data-testid='btn-tts-autospeak']").Click(); // off→summary

        var sets = JSInterop.Invocations
            .Where(i => i.Identifier == "vananVoiceTts.setMode")
            .Select(i => (string)i.Arguments[0]!).ToList();
        sets.Should().Equal("full", "off", "summary"); // summary→full→off→summary
    }

    [Fact]
    public void SpeakAuto_OffMode_NeverSpeaks()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Câu trả lời.", [], [], 0.9, false, null, false, false)
        };
        var cut = RenderTts(client, storedMode: "off");
        SendAndWaitForReply(cut, "Câu trả lời.");
        JSInterop.Invocations.Should().NotContain(i => i.Identifier == "vananVoiceTts.speak");
    }

    [Fact]
    public void SpeakAuto_Summary_PassesModeSummary()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Câu trả lời dài. Chi tiết phụ.", [], [], 0.9, false, null, false, false)
        };
        var cut = RenderTts(client, storedMode: "summary");
        SendAndWaitForReply(cut, "Câu trả lời dài");
        var speak = JSInterop.Invocations.Last(i => i.Identifier == "vananVoiceTts.speak");
        speak.Arguments[1].Should().Be("summary");
    }

    [Fact]
    public void Speaking_ShowsStopButton_ClickStops()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Câu trả lời.", [], [], 0.9, false, null, false, false)
        };
        var cut = RenderTts(client, speakOk: true);
        SendAndWaitForReply(cut, "Câu trả lời.");

        cut.WaitForAssertion(() => AutoSpeakIcon(cut).Should().Contain("bi-stop-circle-fill"));
        cut.Find("[data-testid='btn-tts-autospeak']").Click();
        JSInterop.Invocations.Should().Contain(i => i.Identifier == "vananVoiceTts.stop");
        cut.WaitForAssertion(() => AutoSpeakIcon(cut).Should().Contain("bi-megaphone"));
    }

    [Fact]
    public void ManualSpeaker_AlwaysSpeaksFull()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Nội dung đầy đủ.", [], [], 0.9, false, null, false, false)
        };
        var cut = RenderTts(client, storedMode: "off"); // mode off — manual vẫn đọc full
        SendAndWaitForReply(cut, "Nội dung đầy đủ.");

        cut.Find("[data-testid='btn-tts-1']").Click(); // msg 0 = user, msg 1 = reply
        cut.WaitForAssertion(() =>
        {
            var speak = JSInterop.Invocations.Last(i => i.Identifier == "vananVoiceTts.speak");
            speak.Arguments[0].Should().Be("Nội dung đầy đủ.");
            speak.Arguments[1].Should().Be("full");
        });
    }

    [Fact]
    public void OnTtsEnded_ClearsSpeakingState()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Câu trả lời.", [], [], 0.9, false, null, false, false)
        };
        var cut = RenderTts(client);
        SendAndWaitForReply(cut, "Câu trả lời.");
        cut.WaitForAssertion(() => AutoSpeakIcon(cut).Should().Contain("bi-stop-circle-fill"));

        cut.InvokeAsync(() => cut.Instance.OnTtsEnded());
        cut.WaitForAssertion(() => AutoSpeakIcon(cut).Should().Contain("bi-megaphone"));
    }

    // === Clear-chat affordance — xóa session ẩn danh, mint session mới ===

    [Fact]
    public void ClearChat_RemovesMessages_AndResetsSession()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Câu trả lời.", [], [], 0.9, false, null, false, false)
        };
        Services.AddSingleton<IAiChatClient>(client);
        var cut = RenderComponent<AiChatWidget>(p => p
            .Add(w => w.TenantId, TenantId)
            .Add(w => w.OnAddToCart, _ => { }));

        OpenPanel(cut);
        cut.Find(".vanan-ai-panel input").Input("câu hỏi");
        cut.Find("button.vanan-ai-send").Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Câu trả lời."));

        cut.Find("[data-testid='btn-clear-chat']").Click();

        // _messages xóa → reply biến mất; greeting welcome-state quay lại.
        cut.WaitForAssertion(() => cut.Markup.Should().NotContain("Câu trả lời."));
        cut.Markup.Should().Contain("vanan-ai-welcome");
        // session key bị clear trong localStorage → lần chat sau mint session mới
        JSInterop.Invocations.Should().Contain(i =>
            i.Identifier == "localStorage.removeItem" &&
            i.Arguments.Cast<object>().Any(a => a != null && a.ToString() == "vanan_ai_session"));
        // setItem lại để lưu session id mới (khác session cũ)
        var sets = JSInterop.Invocations
            .Where(i => i.Identifier == "localStorage.setItem")
            .Select(i => (string)i.Arguments[1]!).ToList();
        sets.Should().NotBeEmpty();
    }

    [Fact]
    public void ClearChat_AfterClear_NewSendUsesNewSession()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("OK", [], [], 0.9, false, null, false, false)
        };
        Services.AddSingleton<IAiChatClient>(client);
        var cut = RenderComponent<AiChatWidget>(p => p
            .Add(w => w.TenantId, TenantId)
            .Add(w => w.OnAddToCart, _ => { }));

        OpenPanel(cut);
        cut.Find(".vanan-ai-panel input").Input("câu hỏi");
        cut.Find("button.vanan-ai-send").Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("OK"));
        var oldSession = client.LastSessionId!;

        cut.Find("[data-testid='btn-clear-chat']").Click();
        cut.WaitForAssertion(() => cut.Markup.Should().NotContain(">OK<"));

        // tin mới sau clear phải đi trên session id khác
        cut.Find(".vanan-ai-panel input").Input("câu hỏi 2");
        cut.Find("button.vanan-ai-send").Click();
        cut.WaitForAssertion(() => client.LastSessionId.Should().NotBe(oldSession));
    }

    // === SF-W3 — voice input (nói thay vì gõ) ===

    private IRenderedComponent<AiChatWidget> RenderVoice(
        FakeAiChatClient client, bool voiceEnabled, bool speechSupported)
    {
        Services.AddSingleton<IAiChatClient>(client);
        if (speechSupported)
            JSInterop.Setup<bool>("vananVoiceInput.isSupported").SetResult(true);
        return RenderComponent<AiChatWidget>(p => p
            .Add(w => w.TenantId, TenantId)
            .Add(w => w.VoiceEnabled, voiceEnabled)
            .Add(w => w.OnAddToCart, _ => { }));
    }

    [Fact]
    public void VoiceMic_Hidden_WhenVoiceDisabled()
    {
        var cut = RenderVoice(new FakeAiChatClient(), voiceEnabled: false, speechSupported: true);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        cut.FindAll(".vanan-ai-mic").Should().BeEmpty("tenant flag off → mic hidden");
    }

    [Fact]
    public void VoiceMic_Hidden_WhenBrowserUnsupported()
    {
        // Loose JSInterop → isSupported returns default(false) — mic stays hidden.
        var cut = RenderVoice(new FakeAiChatClient(), voiceEnabled: true, speechSupported: false);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        cut.FindAll(".vanan-ai-mic").Should().BeEmpty();
    }

    [Fact]
    public void VoiceMic_Renders_WhenEnabledAndSupported()
    {
        var cut = RenderVoice(new FakeAiChatClient(), voiceEnabled: true, speechSupported: true);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());

        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-mic").Should().NotBeNull());
    }

    [Fact]
    public async Task VoiceFinal_Transcript_AutoSends()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Dạ có ạ.", [], [], 0.9, false, null, false, false)
        };
        var cut = RenderVoice(client, voiceEnabled: true, speechSupported: true);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        await cut.InvokeAsync(() => cut.Instance.OnVoiceFinal("phở chay bao nhiêu"));

        cut.WaitForAssertion(() => client.SendCalls.Should().Be(1));
        client.LastText.Should().Be("phở chay bao nhiêu");
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Dạ có ạ."));
    }

    [Fact]
    public async Task VoiceInterim_FillsInput_WithoutSending()
    {
        var client = new FakeAiChatClient();
        var cut = RenderVoice(client, voiceEnabled: true, speechSupported: true);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        await cut.InvokeAsync(() => cut.Instance.OnVoiceInterim("phở"));

        cut.Find(".vanan-ai-panel input").GetAttribute("value").Should().Be("phở");
        client.SendCalls.Should().Be(0, "interim text must not send");
    }

    [Fact]
    public void Messages_Render_OldestFirst()
    {
        var client = new FakeAiChatClient
        {
            ChatResult = new AiChatResult("Dạ.", [], [], 0.9, false, null, false, false)
        };
        var cut = Render(client);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find(".vanan-ai-panel"));

        cut.Find(".vanan-ai-panel input").Input("câu một");
        cut.Find("button.vanan-ai-send").Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("câu một"));

        cut.Find(".vanan-ai-panel input").Input("câu hai");
        cut.Find("button.vanan-ai-send").Click();

        cut.WaitForAssertion(() =>
        {
            var markup = cut.Markup;
            markup.Should().Contain("câu hai");
            markup.IndexOf("câu hai", StringComparison.Ordinal)
                .Should().BeGreaterThan(markup.IndexOf("câu một", StringComparison.Ordinal),
                    "oldest-first (P0 unify 2026-11-21): tin mới nhất render cuối danh sách");
        });
    }

    [Fact]
    public async Task Dispose_StopsActiveVoiceSession()
    {
        JSInterop.Setup<bool>("vananVoiceInput.start", _ => true).SetResult(true);
        JSInterop.SetupVoid("vananVoiceInput.stop", _ => true).SetVoidResult();
        var cut = RenderVoice(new FakeAiChatClient(), voiceEnabled: true, speechSupported: true);
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-bubble-btn").Click());
        cut.WaitForAssertion(() => cut.Find("button.vanan-ai-mic"));

        cut.Find("button.vanan-ai-mic").Click();
        cut.WaitForAssertion(() =>
            cut.Find("button.vanan-ai-mic").ClassList.Should().Contain("listening"));

        await cut.Instance.DisposeAsync();

        JSInterop.VerifyInvoke("vananVoiceInput.stop");
    }

    private sealed class FakeRealtimeChatClient : IRealtimeChatClient
    {
        public Task<RealtimeChatHistoryResult> GetHistoryAsync(string subjectType, Guid subjectId,
            string? customerToken, Guid? customerDeviceId, int take = 100, string? staffToken = null,
            Guid? peerId = null, CancellationToken ct = default)
            => Task.FromResult(new RealtimeChatHistoryResult { Success = true });

        public Task<RealtimeSendResult> SendMessageAsync(string subjectType, Guid subjectId, string content,
            string? customerToken, Guid? customerDeviceId, string? staffToken = null,
            Guid? peerId = null, string? aiSessionId = null, CancellationToken ct = default)
            => Task.FromResult(new RealtimeSendResult { Success = true });
    }

    private sealed class StubEndpoints : IRealtimeEndpointProvider
    {
        public string GetGatewayBaseUrl() => "http://localhost";
        public string GetMessagingHubUrl() => "http://localhost/hubs/messaging";
        public string GetTrackingHubUrl() => "http://localhost/hubs/tracking";
    }
}
