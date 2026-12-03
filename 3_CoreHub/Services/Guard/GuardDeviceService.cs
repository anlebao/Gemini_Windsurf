using System.Security.Claims;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Repositories;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Guard;

public interface IGuardDeviceService
{
    Task<GuardDeviceCreated> CreateAsync(Guid tenantId, string name, CancellationToken ct = default);
    Task<IReadOnlyList<GuardDeviceSummary>> ListAsync(Guid tenantId, CancellationToken ct = default);
    Task<GuardDeviceToken> PairAsync(Guid deviceId, string pairingKey, CancellationToken ct = default);
    Task RevokeAsync(Guid tenantId, Guid deviceId, CancellationToken ct = default);
    Task HeartbeatAsync(Guid tenantId, Guid deviceId, CancellationToken ct = default);
}

/// <summary>
/// F2: device pairing. Pairing key plaintext chỉ trả 1 lần khi tạo;
/// server lưu SHA256 hash. Device token = JWT role GuardDevice, 30 ngày.
/// </summary>
public class GuardDeviceService(
    IGuardDeviceRepository repo,
    IJwtTokenService jwt,
    ILogger<GuardDeviceService> logger) : IGuardDeviceService
{
    public static readonly TimeSpan DeviceTokenLifetime = TimeSpan.FromDays(30);

    public async Task<GuardDeviceCreated> CreateAsync(Guid tenantId, string name, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Device name is required.", nameof(name));

        var existing = await repo.GetByNameAsync(name.Trim(), tenantId, ct);
        if (existing is not null)
            throw new InvalidOperationException($"Device '{name}' already exists for this tenant.");

        var pairingKey = GuardCrypto.NewKey();
        var device = new GuardDevice(new TenantId(tenantId), name, GuardCrypto.Hash(pairingKey));

        await repo.AddAsync(device, ct);
        await repo.SaveChangesAsync(ct);

        logger.LogInformation("GuardDevice {DeviceId} created for tenant {TenantId}", device.Id, tenantId);
        return new GuardDeviceCreated(device.Id, device.Name, pairingKey);
    }

    public async Task<IReadOnlyList<GuardDeviceSummary>> ListAsync(Guid tenantId, CancellationToken ct = default)
    {
        var devices = await repo.ListAsync(tenantId, ct);
        return devices.Select(d => new GuardDeviceSummary(
            d.Id, d.Name, d.IsEnabled, d.PairedAt, d.LastSeenAt, d.LastSyncAt)).ToList();
    }

    public async Task<GuardDeviceToken> PairAsync(Guid deviceId, string pairingKey, CancellationToken ct = default)
    {
        var device = await repo.GetByIdAsync(deviceId, ct)
            ?? throw new KeyNotFoundException("Device not found.");

        if (!device.IsEnabled)
            throw new InvalidOperationException("Device is disabled.");

        if (string.IsNullOrWhiteSpace(pairingKey) ||
            !GuardCrypto.FixedTimeEquals(GuardCrypto.Hash(pairingKey), device.KeyHash))
            throw new UnauthorizedAccessException("Invalid pairing key.");

        var token = jwt.GenerateToken(
            device.Id,
            email: string.Empty,
            role: "GuardDevice",
            tenantId: device.TenantId.Value,
            additionalClaims: new[] { new Claim("device_id", device.Id.ToString()) },
            lifetime: DeviceTokenLifetime);

        device.Touch(DateTime.UtcNow);
        await repo.SaveChangesAsync(ct);

        logger.LogInformation("GuardDevice {DeviceId} paired (tenant {TenantId})", device.Id, device.TenantId.Value);
        return new GuardDeviceToken(token, DateTime.UtcNow.Add(DeviceTokenLifetime));
    }

    public async Task RevokeAsync(Guid tenantId, Guid deviceId, CancellationToken ct = default)
    {
        var device = await repo.GetByIdAsync(deviceId, tenantId, ct)
            ?? throw new KeyNotFoundException("Device not found.");

        device.Disable();
        await repo.SaveChangesAsync(ct);
        logger.LogInformation("GuardDevice {DeviceId} revoked (tenant {TenantId})", deviceId, tenantId);
    }

    public async Task HeartbeatAsync(Guid tenantId, Guid deviceId, CancellationToken ct = default)
    {
        var device = await repo.GetByIdAsync(deviceId, tenantId, ct)
            ?? throw new KeyNotFoundException("Device not found.");

        device.Touch(DateTime.UtcNow);
        await repo.SaveChangesAsync(ct);
    }
}
