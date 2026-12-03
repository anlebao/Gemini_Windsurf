using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Repositories;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Guard;

public interface IGuardTokenService
{
    Task<GuardTokenReservation> ReserveAsync(Guid tenantId, Guid deviceId, int count, DateTime forDate, CancellationToken ct = default);
    Task<int> GetRemainingAsync(Guid tenantId, Guid deviceId, DateTime forDate, CancellationToken ct = default);
    Task ConsumeAsync(Guid tenantId, Guid tokenId, string token, Guid sessionId, DateTime at, CancellationToken ct = default);
}

/// <summary>
/// F2: reserve token batch trước khi offline. Server lưu hash + short code;
/// plaintext trả 1 lần cho thiết bị.
/// </summary>
public class GuardTokenService(
    IGuardTokenRepository tokens,
    IGuardDeviceRepository devices,
    ILogger<GuardTokenService> logger) : IGuardTokenService
{
    public const int MaxPerDayPerDevice = 500;
    private const int ShortCodeStart = 100000;
    private const int ShortCodeMax = 999999;

    public async Task<GuardTokenReservation> ReserveAsync(
        Guid tenantId, Guid deviceId, int count, DateTime forDate, CancellationToken ct = default)
    {
        if (count is < 1 or > MaxPerDayPerDevice)
            throw new ArgumentException($"Count must be between 1 and {MaxPerDayPerDevice}.", nameof(count));

        var device = await devices.GetByIdAsync(deviceId, tenantId, ct)
            ?? throw new KeyNotFoundException("Device not found.");
        if (!device.IsEnabled)
            throw new InvalidOperationException("Device is disabled.");

        var date = forDate.Date;
        var reserved = await tokens.CountReservedAsync(tenantId, deviceId, date, ct);
        if (reserved + count > MaxPerDayPerDevice)
            throw new InvalidOperationException($"Daily token cap exceeded for device {deviceId}.");

        var existingCodes = await tokens.GetShortCodesAsync(tenantId, date, ct);
        var start = existingCodes.Count == 0
            ? ShortCodeStart
            : existingCodes.Select(ParseCode).DefaultIfEmpty(ShortCodeStart - 1).Max() + 1;

        if (start + count - 1 > ShortCodeMax)
            throw new InvalidOperationException("Short code range exhausted for this tenant/date.");

        var batchId = Guid.NewGuid();
        var entities = new List<GuardToken>(count);
        var plaintexts = new List<string>(count);

        for (var i = 0; i < count; i++)
        {
            var shortCode = (start + i).ToString("D6");
            var plaintext = GuardCrypto.NewKey();
            plaintexts.Add(plaintext);
            entities.Add(new GuardToken(
                new TenantId(tenantId), batchId, deviceId,
                GuardCrypto.Hash(plaintext), shortCode, date, date.AddDays(2)));
        }

        await tokens.AddRangeAsync(entities, ct);
        await tokens.SaveChangesAsync(ct);

        logger.LogInformation("Reserved {Count} tokens for device {DeviceId} on {Date} (tenant {TenantId})",
            count, deviceId, date, tenantId);

        var reservedTokens = entities
            .Select((t, i) => new ReservedGuardToken(t.Id, plaintexts[i], t.ShortCode))
            .ToList();

        return new GuardTokenReservation(batchId, date, reservedTokens);
    }

    public Task<int> GetRemainingAsync(Guid tenantId, Guid deviceId, DateTime forDate, CancellationToken ct = default)
        => tokens.CountReservedAsync(tenantId, deviceId, forDate.Date, ct);

    public async Task ConsumeAsync(
        Guid tenantId, Guid tokenId, string token, Guid sessionId, DateTime at, CancellationToken ct = default)
    {
        var entity = await tokens.GetByIdAsync(tokenId, tenantId, ct)
            ?? throw new KeyNotFoundException("Token not found.");

        if (!GuardCrypto.FixedTimeEquals(GuardCrypto.Hash(token), entity.TokenHash))
            throw new UnauthorizedAccessException("Invalid token.");

        entity.Consume(sessionId, at);
        await tokens.SaveChangesAsync(ct);
    }

    private static int ParseCode(string code) =>
        int.TryParse(code, out var value) ? value : 0;
}
