using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;

namespace VanAn.CoreHub.Services;

/// <summary>
/// Stateless JWT token service — issues and validates JWT tokens for VanAn ecosystem.
/// Algorithm: HS256 (symmetric key). Token expiry: 8 hours.
/// Claims: sub, email, role, tenant_id (snake_case for HttpContextTenantProvider compatibility), exp.
/// </summary>
public class JwtTokenService : IJwtTokenService
{
    private readonly string _secret;
    private readonly string _issuer;
    private readonly string _audience;
    private readonly TimeSpan _tokenExpiry = TimeSpan.FromHours(8);

    public JwtTokenService(IConfiguration configuration)
    {
        _secret = configuration["Jwt:Secret"]
            ?? throw new InvalidOperationException("Jwt:Secret configuration is required.");
        _issuer = configuration["Jwt:Issuer"]
            ?? throw new InvalidOperationException("Jwt:Issuer configuration is required.");
        _audience = configuration["Jwt:Audience"]
            ?? throw new InvalidOperationException("Jwt:Audience configuration is required.");

        if (_secret.Length < 32)
            throw new InvalidOperationException("Jwt:Secret must be at least 32 characters (256-bit) for HS256.");
    }

    public string GenerateToken(
        Guid userId,
        string email,
        UserRole role,
        Guid tenantId,
        IEnumerable<Claim>? additionalClaims = null,
        int? tokenVersion = null,
        TimeSpan? lifetime = null)
    {
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_secret));
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.Email, email),
            // dual claim: snake_case for HttpContextTenantProvider + PascalCase for backward compat
            new("tenant_id", tenantId.ToString()),
            new("TenantId", tenantId.ToString()),
            // standard role claim compatible with RequireRole() policies
            new(ClaimTypes.Role, role.ToString()),
        };

        // ATRS-3 (2026-11-15, D3): token version claim — validator so sánh với version
        // hiện tại của user; missing tv = version 0 (system tokens / legacy).
        if (tokenVersion.HasValue)
            claims.Add(new Claim("tv", tokenVersion.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        if (additionalClaims != null)
            claims.AddRange(additionalClaims);

        var token = new JwtSecurityToken(
            issuer: _issuer,
            audience: _audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.Add(lifetime ?? _tokenExpiry),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>
    /// Generates JWT with string role (for platform-level roles like SystemAdmin).
    /// Wave 5: Added for SystemAdmin cross-tenant access.
    /// </summary>
    public string GenerateToken(
        Guid userId,
        string email,
        string role,
        Guid tenantId,
        IEnumerable<Claim>? additionalClaims = null,
        int? tokenVersion = null,
        TimeSpan? lifetime = null)
    {
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_secret));
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.Email, email),
            // For SystemAdmin, tenant_id may be empty or special value
            new("tenant_id", tenantId == Guid.Empty ? "system" : tenantId.ToString()),
            new("TenantId", tenantId == Guid.Empty ? "system" : tenantId.ToString()),
            // standard role claim compatible with RequireRole() policies
            new(ClaimTypes.Role, role),
        };

        // ATRS-3 (D3): token version claim (additive — system tokens không có claim này).
        if (tokenVersion.HasValue)
            claims.Add(new Claim("tv", tokenVersion.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        if (additionalClaims != null)
            claims.AddRange(additionalClaims);

        var token = new JwtSecurityToken(
            issuer: _issuer,
            audience: _audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.Add(lifetime ?? _tokenExpiry),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public ClaimsPrincipal ValidateToken(string token)
    {
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_secret));

        var validationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ValidateIssuer = true,
            ValidIssuer = _issuer,
            ValidateAudience = true,
            ValidAudience = _audience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };

        return new JwtSecurityTokenHandler().ValidateToken(token, validationParameters, out _);
    }
}
