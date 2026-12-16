using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>PR2C §3.5: claims bên trong protected pass payload.</summary>
public sealed record PriorityPassClaims(
    Guid TenantId,
    Guid CustomerId,
    DateTime ExpiresAtUtc,
    Guid Nonce);

/// <summary>Validate result — fail chung cho attacker (không leak lý do chi tiết ra ngoài).</summary>
public enum PriorityPassValidation
{
    Valid = 0,
    Invalid = 1,
    Expired = 2
}

public sealed record PriorityPassValidationResult(
    PriorityPassValidation Result,
    PriorityPassClaims? Claims);

/// <summary>Pass đã mint — qrPayload = prefix + opaque token; qrImage PNG base64 (ECC-Q).</summary>
public sealed record PriorityPresentationPass
{
    public string PassToken { get; init; } = string.Empty;
    public string QrPayload { get; init; } = string.Empty;
    public string QrImageDataUri { get; init; } = string.Empty;
    public DateTime ExpiresAtUtc { get; init; }
    public int TtlSeconds { get; init; }
}

/// <summary>
/// PR2C §3.5: presentation pass — operational credential ngắn hạn cho staff scanner.
/// - IDataProtection purpose riêng "PriorityPresentationPass.v1" (C7) — wrong purpose
///   → Unprotect throw → Invalid (fail chung).
/// - TTL 120s cố định MVP — không config per-tenant (attack surface/config drift).
/// - Payload opaque: protected JSON {customerId,tenantId,expiresAtUtc,nonce} — không PII
///   plaintext; response KHÔNG bao giờ là CustomerToken.
/// - Validate: invalid/expired/tampered → enum result; chi tiết lý do chỉ log ở
///   Warning/Debug phía server, không trả ra caller.
/// </summary>
public interface IPriorityPresentationPassService
{
    Task<PriorityPresentationPass> IssueAsync(Guid tenantId, Guid customerId, CancellationToken ct);
    PriorityPassValidationResult Validate(string? input);
}

public sealed class PriorityPresentationPassService : IPriorityPresentationPassService
{
    /// <summary>Public payload contract — staff scanner nhận dạng bằng prefix này.</summary>
    public const string QrPayloadPrefix = "vanan-priority-pass:v1:";
    /// <summary>TTL cố định MVP (card §3.5 — không config).</summary>
    public const int TtlSeconds = 120;
    private const string Purpose = "PriorityPresentationPass.v1";

    private static readonly JsonSerializerOptions ClaimsJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IDataProtector _protector;
    private readonly IQrCodeService _qr;
    private readonly TimeProvider _clock;
    private readonly ILogger<PriorityPresentationPassService> _logger;

    public PriorityPresentationPassService(
        IDataProtectionProvider dataProtection,
        IQrCodeService qr,
        TimeProvider clock,
        ILogger<PriorityPresentationPassService> logger)
    {
        _protector = dataProtection.CreateProtector(Purpose);
        _qr = qr;
        _clock = clock;
        _logger = logger;
    }

    public Task<PriorityPresentationPass> IssueAsync(
        Guid tenantId, Guid customerId, CancellationToken ct)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var claims = new PriorityPassClaims(tenantId, customerId,
            now.AddSeconds(TtlSeconds), Guid.NewGuid());
        var token = _protector.Protect(JsonSerializer.Serialize(claims, ClaimsJson));
        var payload = QrPayloadPrefix + token;
        var png = _qr.GenerateQRCode(payload);
        return Task.FromResult(new PriorityPresentationPass
        {
            PassToken = token,
            QrPayload = payload,
            QrImageDataUri = "data:image/png;base64," + Convert.ToBase64String(png),
            ExpiresAtUtc = claims.ExpiresAtUtc,
            TtlSeconds = TtlSeconds
        });
    }

    /// <summary>Chấp nhận raw token HOẶC payload có prefix; mọi lỗi → Invalid/Expired chung.</summary>
    public PriorityPassValidationResult Validate(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return new PriorityPassValidationResult(PriorityPassValidation.Invalid, null);

        var token = input.Trim();
        if (token.StartsWith(QrPayloadPrefix, StringComparison.Ordinal))
            token = token[QrPayloadPrefix.Length..];
        // Payload prefix lạ (guard/product QR, v.v.) sẽ fail Unprotect → Invalid chung.
        if (token.Length is < 8 or > 4096)
            return new PriorityPassValidationResult(PriorityPassValidation.Invalid, null);

        PriorityPassClaims? claims;
        try
        {
            claims = JsonSerializer.Deserialize<PriorityPassClaims>(
                _protector.Unprotect(token), ClaimsJson);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // tampered/wrong-purpose/undecryptable → Invalid chung (không leak detail).
            _logger.LogDebug("Presentation pass validate failed (invalid): {Type}", ex.GetType().Name);
            return new PriorityPassValidationResult(PriorityPassValidation.Invalid, null);
        }

        if (claims is null || claims.TenantId == Guid.Empty || claims.CustomerId == Guid.Empty)
            return new PriorityPassValidationResult(PriorityPassValidation.Invalid, null);

        return claims.ExpiresAtUtc <= _clock.GetUtcNow().UtcDateTime
            ? new PriorityPassValidationResult(PriorityPassValidation.Expired, claims)
            : new PriorityPassValidationResult(PriorityPassValidation.Valid, claims);
    }
}
