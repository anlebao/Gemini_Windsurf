using System.Text.Json;
using Microsoft.JSInterop;

namespace VanAn.GuardApp.Services.Offline;

/// <summary>F4: IndexedDB-backed stores (JSON string, JS interop).</summary>
public sealed class IndexedDbSessionStore(IJSRuntime js) : IOfflineSessionStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task SaveAsync(LocalSession session, CancellationToken ct = default) =>
        js.InvokeVoidAsync("vananGuardDb.putSession",
            session.ClientSessionId.ToString(), JsonSerializer.Serialize(session, Json)).AsTask();

    public async Task<LocalSession?> GetAsync(Guid clientSessionId, CancellationToken ct = default)
    {
        var json = await js.InvokeAsync<string?>("vananGuardDb.getSession", clientSessionId.ToString());
        return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<LocalSession>(json, Json);
    }

    public async Task<List<LocalSession>> ListAsync(CancellationToken ct = default)
    {
        var items = await js.InvokeAsync<string[]>("vananGuardDb.allSessions");
        return items.Select(j => JsonSerializer.Deserialize<LocalSession>(j, Json)!)
            .Where(s => s is not null)
            .ToList();
    }

    public async Task<List<LocalSession>> GetPendingAsync(int max, CancellationToken ct = default)
    {
        var items = await js.InvokeAsync<string[]>("vananGuardDb.pendingSessions", max);
        return items.Select(j => JsonSerializer.Deserialize<LocalSession>(j, Json)!)
            .Where(s => s is not null)
            .ToList();
    }

    public Task UpdateAsync(LocalSession session, CancellationToken ct = default) =>
        SaveAsync(session, ct);

    public async Task<int> CountPendingAsync(CancellationToken ct = default)
    {
        var items = await js.InvokeAsync<string[]>("vananGuardDb.pendingSessions", 100000);
        return items.Length;
    }
}

public sealed class IndexedDbTokenBatchStore(IJSRuntime js) : ITokenBatchStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task SaveBatchAsync(IReadOnlyList<LocalToken> tokens, CancellationToken ct = default)
    {
        var payload = tokens
            .Select(t => new { id = t.TokenId.ToString(), json = JsonSerializer.Serialize(t, Json) })
            .ToArray();

        return js.InvokeVoidAsync("vananGuardDb.putTokens", payload).AsTask();
    }

    public async Task<LocalToken?> TakeAsync(CancellationToken ct = default)
    {
        var json = await js.InvokeAsync<string?>("vananGuardDb.takeToken");
        return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<LocalToken>(json, Json);
    }

    public Task<int> RemainingAsync(CancellationToken ct = default) =>
        js.InvokeAsync<int>("vananGuardDb.remaining").AsTask();
}
