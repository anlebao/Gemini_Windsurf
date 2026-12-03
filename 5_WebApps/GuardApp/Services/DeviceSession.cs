namespace VanAn.GuardApp.Services;

/// <summary>F4: device token đã giải mã trong bộ nhớ (scoped).</summary>
public sealed class DeviceSession
{
    public string? Token { get; private set; }
    public Guid DeviceId { get; private set; }
    public Guid TenantId { get; private set; }
    public bool IsUnlocked => !string.IsNullOrWhiteSpace(Token);

    public void Set(string token, Guid deviceId, Guid tenantId)
    {
        Token = token;
        DeviceId = deviceId;
        TenantId = tenantId;
    }

    public void Clear()
    {
        Token = null;
        DeviceId = Guid.Empty;
        TenantId = Guid.Empty;
    }
}
