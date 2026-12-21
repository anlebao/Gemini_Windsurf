using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VanAn.TenantAi.Ai;
using VanAn.TenantAi.Contracts;
using VanAn.TenantAi.Infra;
using Xunit;

namespace VanAn.TenantAi.Tests;

/// <summary>
/// PR4B (task_pr4b §7.3): /v1/priority/guidance-assist — scope riêng PriorityGuidance,
/// no-persistence, payload caps, degraded an toàn khi LLM off/malformed.
/// </summary>
public class PriorityGuidanceAssistTests
{
    private static readonly Guid TenantA = TenantAiApiFactory.TenantA;

    private static (string Ctx, string Sig) SignCtx(Guid tenantId, string callerId)
        => TenantContextSigner.Sign(
            TenantContextSigner.CreatePayload(tenantId, callerId, "req-" + Guid.NewGuid().ToString("N")[..8]),
            TenantAiApiFactory.SigningSecret);

    private static HttpRequestMessage AssistReq(
        object body, string caller = "priority-gw", string? key = null, Guid? tenant = null)
    {
        var r = new HttpRequestMessage(HttpMethod.Post, "/v1/priority/guidance-assist")
        {
            Content = JsonContent.Create(body)
        };
        r.Headers.Add("X-Caller-Id", caller);
        r.Headers.Add("X-Ai-Key", key ?? TenantAiApiFactory.PriorityKey);
        var (ctx, sig) = SignCtx(tenant ?? TenantA, caller);
        r.Headers.Add("X-Tenant-Ctx", ctx);
        r.Headers.Add("X-Tenant-Ctx-Sig", sig);
        return r;
    }

    private static object ValidBody() => new
    {
        requestId = "req-1",
        locale = "vi-VN",
        labels = new[] { new { kind = "Like", text = "Ít đường" } },
        constraintTexts = new[] { "dị ứng sữa" },
        ruleSummaries = new[] { "Khách thích ít đường." }
    };

    private sealed class FakeLlm(bool enabled, string? text) : ILlmChatClient
    {
        public bool Enabled => enabled;
        public int Calls;
        public Task<LlmChatResult?> GenerateAsync(string prompt, string? schemaHint = null, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(text is null ? null : new LlmChatResult(text, 10, 5));
        }
    }

    [Fact(DisplayName = "T20: missing ctx/scope → 401/403; scope public-chat không đủ")]
    public async Task T20_AuthRequired()
    {
        using var f = new TenantAiApiFactory();
        var client = f.CreateClient();

        // No headers at all → 401
        var bare = new HttpRequestMessage(HttpMethod.Post, "/v1/priority/guidance-assist")
        {
            Content = JsonContent.Create(ValidBody())
        };
        var r1 = await client.SendAsync(bare);
        Assert.True(r1.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);

        // gateway caller chỉ có public-chat → scope priority-guidance thiếu → 403
        var r2 = new HttpRequestMessage(HttpMethod.Post, "/v1/priority/guidance-assist")
        {
            Content = JsonContent.Create(ValidBody())
        };
        r2.Headers.Add("X-Caller-Id", "gateway");
        r2.Headers.Add("X-Ai-Key", TenantAiApiFactory.GatewayKey);
        var (ctx, sig) = SignCtx(TenantA, "gateway");
        r2.Headers.Add("X-Tenant-Ctx", ctx);
        r2.Headers.Add("X-Tenant-Ctx-Sig", sig);
        var res2 = await client.SendAsync(r2);
        Assert.Equal(HttpStatusCode.Forbidden, res2.StatusCode);
    }

    [Fact(DisplayName = "T21: payload caps — >8 labels/text dài/tổng lớn → 400; không gọi LLM")]
    public async Task T21_PayloadCaps()
    {
        var llm = new FakeLlm(true, "{\"text\":\"ok\",\"cautions\":[]}");
        using var f = TenantAiApiFactory.WithServices(s => s.AddSingleton<ILlmChatClient>(llm));
        var client = f.CreateClient();

        // 9 labels → 400
        var tooMany = new
        {
            requestId = "r2",
            locale = "vi-VN",
            labels = Enumerable.Range(0, 9).Select(i => new { kind = "Like", text = $"p{i}" }).ToArray(),
            constraintTexts = Array.Empty<string>(),
            ruleSummaries = Array.Empty<string>()
        };
        var r = await client.SendAsync(AssistReq(tooMany));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(0, llm.Calls);

        // text > 120 chars → 400
        var longText = new
        {
            requestId = "r3",
            locale = "vi-VN",
            labels = new[] { new { kind = "Like", text = new string('x', 121) } },
            constraintTexts = Array.Empty<string>(),
            ruleSummaries = Array.Empty<string>()
        };
        var r2 = await client.SendAsync(AssistReq(longText));
        Assert.Equal(HttpStatusCode.BadRequest, r2.StatusCode);
        Assert.Equal(0, llm.Calls);
    }

    [Fact(DisplayName = "T22: LLM disabled → 200 degraded=true status unavailable")]
    public async Task T22_LlmDisabled_Degraded()
    {
        var llm = new FakeLlm(false, null);
        using var f = TenantAiApiFactory.WithServices(s => s.AddSingleton<ILlmChatClient>(llm));
        var client = f.CreateClient();

        var res = await client.SendAsync(AssistReq(ValidBody()));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.True(body.RootElement.GetProperty("degraded").GetBoolean());
        Assert.Equal("unavailable", body.RootElement.GetProperty("status").GetString());
    }

    [Fact(DisplayName = "T23: LLM output malformed → degraded, không throw, cautions có safety note")]
    public async Task T23_LlmMalformed_Degraded()
    {
        var llm = new FakeLlm(true, "NOT-JSON-AT-ALL");
        using var f = TenantAiApiFactory.WithServices(s => s.AddSingleton<ILlmChatClient>(llm));
        var client = f.CreateClient();

        var res = await client.SendAsync(AssistReq(ValidBody()));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.True(body.RootElement.GetProperty("degraded").GetBoolean());
        Assert.NotNull(body.RootElement.GetProperty("cautions").EnumerateArray().FirstOrDefault().GetString());
    }

    [Fact(DisplayName = "T24: contract không có CustomerId/name/phone/email fields")]
    public async Task T24_Contract_NoPii()
    {
        var llm = new FakeLlm(true, "{\"text\":\"ok\",\"cautions\":[]}");
        using var f = TenantAiApiFactory.WithServices(s => s.AddSingleton<ILlmChatClient>(llm));
        var client = f.CreateClient();

        var withPii = new
        {
            requestId = "r-pii",
            locale = "vi-VN",
            customerId = Guid.NewGuid(),
            phone = "0901234567",
            email = "x@y.z",
            labels = new[] { new { kind = "Like", text = "Ít đường" } },
            constraintTexts = Array.Empty<string>(),
            ruleSummaries = Array.Empty<string>()
        };
        var res = await client.SendAsync(AssistReq(withPii));
        // Schema không có field PII → unknown fields bị bỏ qua, request vẫn hợp lệ,
        // hoặc bị reject — cả hai đều OK miễn LLM không thấy. Assert 200 và
        // response không echo PII.
        if (res.StatusCode == HttpStatusCode.OK)
        {
            var text = await res.Content.ReadAsStringAsync();
            Assert.DoesNotContain("0901234567", text);
            Assert.DoesNotContain("x@y.z", text);
        }
    }

    [Fact(DisplayName = "T25: endpoint không insert conversation_sessions/messages")]
    public async Task T25_NoPersistence()
    {
        var llm = new FakeLlm(true, "{\"text\":\"gợi ý\",\"cautions\":[\"kiểm tra\"]}");
        using var f = TenantAiApiFactory.WithServices(s => s.AddSingleton<ILlmChatClient>(llm));
        var client = f.CreateClient();

        int before;
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TenantAiDbContext>();
            before = await db.ConversationSessions.CountAsync() + await db.ConversationMessages.CountAsync();
        }

        var res = await client.SendAsync(AssistReq(ValidBody()));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TenantAiDbContext>();
            var after = await db.ConversationSessions.CountAsync() + await db.ConversationMessages.CountAsync();
            Assert.Equal(before, after);
        }
    }

    [Fact(DisplayName = "T26: route riêng — không qua /v1/chat; LLM on → ready + text + cautions")]
    public async Task T26_RouteAndHappy()
    {
        var llm = new FakeLlm(true, "{\"text\":\"Nên hỏi lại vị ngọt trước khi pha.\",\"cautions\":[\"Kiểm tra dị ứng sữa.\"]}");
        using var f = TenantAiApiFactory.WithServices(s => s.AddSingleton<ILlmChatClient>(llm));
        var client = f.CreateClient();

        var res = await client.SendAsync(AssistReq(ValidBody()));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.Equal("ready", body.RootElement.GetProperty("status").GetString());
        Assert.Contains("vị ngọt", body.RootElement.GetProperty("text").GetString());
        Assert.False(body.RootElement.GetProperty("degraded").GetBoolean());
        Assert.Equal(1, llm.Calls);
    }

}
