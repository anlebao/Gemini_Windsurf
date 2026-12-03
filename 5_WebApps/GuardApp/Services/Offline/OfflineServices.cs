namespace VanAn.GuardApp.Services.Offline;

/// <summary>F4: cấp vé offline — tiêu thụ 1 token reserved; hết token → vé tạm.</summary>
public sealed class IssueService(
    IOfflineSessionStore sessions,
    ITokenBatchStore tokens,
    IGuardClock clock)
{
    public async Task<IssueOutcome> IssueAsync(string? plateNumber, Guid tenantId, CancellationToken ct = default)
    {
        var token = await tokens.TakeAsync(ct);

        var session = new LocalSession
        {
            ClientSessionId = Guid.NewGuid(),
            IssuedAtLocal = DateTime.UtcNow,
            ClockOffsetMs = clock.OffsetMs,
            PlateNumber = string.IsNullOrWhiteSpace(plateNumber) ? null : plateNumber.Trim(),
            Status = LocalSessionStatus.Issued,
            SyncStatus = LocalSyncStatus.Pending
        };

        if (token is null)
        {
            session.IsTemporary = true;
            session.ShortCode = "T" + DateTime.UtcNow.ToString("HHmmss");
            session.QrPayload = string.Empty;
        }
        else
        {
            session.TokenId = token.TokenId;
            session.Token = token.Token;
            session.ShortCode = token.ShortCode;
            session.QrPayload = QrPayloadBuilder.Build(token.Token, tenantId, token.ShortCode);
        }

        await sessions.SaveAsync(session, ct);
        var remaining = await tokens.RemainingAsync(ct);

        return new IssueOutcome(session, remaining, session.IsTemporary);
    }
}

/// <summary>F4: tìm phiên local theo QR payload / short code / client id.</summary>
public sealed class VerifyService(IOfflineSessionStore sessions)
{
    public async Task<LocalSession?> FindAsync(string input, CancellationToken ct = default)
    {
        var value = input?.Trim() ?? string.Empty;
        if (value.Length == 0) return null;

        var all = await sessions.ListAsync(ct);

        if (QrPayloadBuilder.TryParse(value, out var qr))
        {
            return all.FirstOrDefault(s =>
                (!string.IsNullOrEmpty(qr.T) && s.Token == qr.T) ||
                (!string.IsNullOrEmpty(qr.Sc) && s.ShortCode == qr.Sc));
        }

        return all.FirstOrDefault(s =>
            s.ShortCode == value ||
            s.ClientSessionId.ToString().Equals(value, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>F4: checkout offline — cập nhật local, chờ sync.</summary>
public sealed class CheckoutService(IOfflineSessionStore sessions)
{
    public async Task<bool> CheckoutAsync(Guid clientSessionId, CancellationToken ct = default)
    {
        var session = await sessions.GetAsync(clientSessionId, ct);
        if (session is null || session.Status == LocalSessionStatus.CheckedOut)
            return false;

        session.Status = LocalSessionStatus.CheckedOut;
        session.CheckedOutAtLocal = DateTime.UtcNow;
        session.SyncStatus = LocalSyncStatus.Pending;

        await sessions.UpdateAsync(session, ct);
        return true;
    }
}
