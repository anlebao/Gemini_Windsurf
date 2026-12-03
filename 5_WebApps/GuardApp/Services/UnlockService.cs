namespace VanAn.GuardApp.Services;

/// <summary>F4: mở khoá thiết bị bằng PIN → giải mã device token vào DeviceSession.</summary>
public sealed class UnlockService(IGuardAuthService auth, DeviceSession session)
{
    public async Task<bool> UnlockAsync(string pin)
    {
        var token = await auth.GetTokenAsync(pin);
        if (string.IsNullOrWhiteSpace(token)) return false;

        if (!JwtPayloadReader.TryRead(token, out var deviceId, out var tenantId))
            return false;

        session.Set(token, deviceId, tenantId);
        return true;
    }

    public Task<bool> HasStoredTokenAsync() => auth.HasTokenAsync();
}
