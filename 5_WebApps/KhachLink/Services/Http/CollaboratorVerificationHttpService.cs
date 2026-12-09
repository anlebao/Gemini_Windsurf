using System.Net.Http;
using System.Net.Http.Json;
using VanAn.UI.Platform.Components.Atomic;
using VanAn.Shared.Services;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// CC-S6-T5: HTTP client for Collaborator SMS OTP verification endpoints.
/// KhachLink calls Gateway → CollaboratorVerificationController.
/// All collaborator methods require X-Customer-Token header.
/// </summary>
public class CollaboratorVerificationHttpService(IHttpClientFactory httpClientFactory, ILogger<CollaboratorVerificationHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<CollaboratorVerificationHttpService> _logger = logger;

    /// <summary>GET /api/collaborator-verification/status — check if SMS verification is required.</summary>
    public async Task<VerificationStatusResult> GetStatusAsync(string customerToken)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/collaborator-verification/status");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                var data = System.Text.Json.JsonSerializer.Deserialize<StatusResponse>(body,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return new VerificationStatusResult
                {
                    Success = true,
                    VerificationRequired = data?.VerificationRequired ?? false,
                    SmsVerificationEnabled = data?.SmsVerificationEnabled ?? false,
                    FeePerVerification = data?.FeePerVerification ?? 0m,
                    MinDeposit = data?.MinDeposit ?? 0m
                };
            }

            return new VerificationStatusResult { Success = false, ErrorMessage = body };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting verification status");
            return new VerificationStatusResult { Success = false, ErrorMessage = "Lỗi kết nối." };
        }
    }

    /// <summary>GET /api/collaborator/join-requests/my — customer's pending join requests.</summary>
    public async Task<PagedResult<CollaboratorJoinRequestDto>> GetMyJoinRequestsAsync(string customerToken)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/collaborator/join-requests/my");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                var data = System.Text.Json.JsonSerializer.Deserialize<PagedResultResponse<CollaboratorJoinRequestDto>>(body,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return data ?? new PagedResult<CollaboratorJoinRequestDto> { Total = 0, Items = new List<CollaboratorJoinRequestDto>() };
            }

            return new PagedResult<CollaboratorJoinRequestDto> { Total = 0, Items = new List<CollaboratorJoinRequestDto>(), ErrorMessage = body };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting my join requests");
            return new PagedResult<CollaboratorJoinRequestDto> { Total = 0, Items = new List<CollaboratorJoinRequestDto>(), ErrorMessage = "Lỗi kết nối." };
        }
    }

    /// <summary>GET /api/collaborator/join-requests/pending/{tenantId} — owner's pending requests.</summary>
    public async Task<PagedResult<OwnerCollaboratorRequestDto>> GetPendingRequestsAsync(string customerToken, Guid tenantId)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, $"/api/collaborator/join-requests/pending/{tenantId}");
            request.Headers.Add("X-Customer-Token", customerToken);

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                var data = System.Text.Json.JsonSerializer.Deserialize<PagedResultResponse<OwnerCollaboratorRequestDto>>(body,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return data ?? new PagedResult<OwnerCollaboratorRequestDto> { Total = 0, Items = new List<OwnerCollaboratorRequestDto>() };
            }

            return new PagedResult<OwnerCollaboratorRequestDto> { Total = 0, Items = new List<OwnerCollaboratorRequestDto>(), ErrorMessage = body };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting pending requests for tenant {TenantId}", tenantId);
            return new PagedResult<OwnerCollaboratorRequestDto> { Total = 0, Items = new List<OwnerCollaboratorRequestDto>(), ErrorMessage = "Lỗi kết nối." };
        }
    }

    /// <summary>POST /api/collaborator-verification/init — initiate SMS OTP.</summary>
    public async Task<InitOtpResult> InitVerificationAsync(string customerToken, string phoneNumber)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/collaborator-verification/init");
            request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new { PhoneNumber = phoneNumber });

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                var data = System.Text.Json.JsonSerializer.Deserialize<InitResponse>(body,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                return new InitOtpResult
                {
                    Success = true,
                    Message = data?.Message ?? "Đã gửi mã OTP.",
                    FeeDeducted = data?.FeeDeducted ?? 0m,
                    BalanceAfter = data?.BalanceAfter ?? 0m
                };
            }

            return new InitOtpResult { Success = false, ErrorMessage = body };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error initiating verification");
            return new InitOtpResult { Success = false, ErrorMessage = "Lỗi kết nối." };
        }
    }

    /// <summary>POST /api/collaborator-verification/verify — verify OTP code.</summary>
    public async Task<VerifyOtpResult> VerifyOtpAsync(string customerToken, string otpCode)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/collaborator-verification/verify");
            request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new { OtpCode = otpCode });

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                return new VerifyOtpResult { Success = true };
            }

            return new VerifyOtpResult { Success = false, ErrorMessage = body };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error verifying OTP");
            return new VerifyOtpResult { Success = false, ErrorMessage = "Lỗi kết nối." };
        }
    }

    /// <summary>POST /api/collaborator-verification/deposit — deposit money for SMS fees.</summary>
    public async Task<DepositResult> DepositAsync(string customerToken, decimal amount)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/collaborator-verification/deposit");
            request.Headers.Add("X-Customer-Token", customerToken);
            request.Content = JsonContent.Create(new { Amount = amount });

            var resp = await _httpClient.SendAsync(request);
            var body = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                return new DepositResult { Success = true };
            }

            return new DepositResult { Success = false, ErrorMessage = body };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error depositing");
            return new DepositResult { Success = false, ErrorMessage = "Lỗi kết nối." };
        }
    }

    // Response DTOs
    private class StatusResponse
    {
        public bool VerificationRequired { get; set; }
        public bool SmsVerificationEnabled { get; set; }
        public decimal FeePerVerification { get; set; }
        public decimal MinDeposit { get; set; }
    }

    private class InitResponse
    {
        public string Message { get; set; } = string.Empty;
        public decimal FeeDeducted { get; set; }
        public decimal BalanceAfter { get; set; }
    }

    // Result DTOs
    public class VerificationStatusResult
    {
        public bool Success { get; set; }
        public bool VerificationRequired { get; set; }
        public bool SmsVerificationEnabled { get; set; }
        public decimal FeePerVerification { get; set; }
        public decimal MinDeposit { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
    }

    public class InitOtpResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public decimal FeeDeducted { get; set; }
        public decimal BalanceAfter { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
    }

    public class VerifyOtpResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
    }

    public class DepositResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
    }
}

// Shared DTOs for collaborator join-request endpoints
public sealed record CollaboratorJoinRequestDto
{
    public Guid Id { get; init; }
    public Guid CustomerId { get; init; }
    public string CustomerFullName { get; init; } = string.Empty;
    public Guid TenantId { get; init; }
    public string TenantFullName { get; init; } = string.Empty;
    public string DesiredRole { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string? Note { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public DateTime? ReviewedAt { get; init; }
    public string? RejectionReason { get; init; }
}

public sealed record OwnerCollaboratorRequestDto
{
    public Guid RequestId { get; init; }
    public Guid CustomerId { get; init; }
    public string CustomerFullName { get; init; } = string.Empty;
    public string DesiredRole { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string? Note { get; init; }
    public DateTime SubmittedAt { get; init; }
    public Guid TenantId { get; init; }
}

/// <summary>Pager result wrapper — reused by HTTP service DTOs.</summary>
public class PagedResult<T>
{
    public int Total { get; set; }
    public List<T> Items { get; set; } = new();
}

/// <summary>Wrapper matching Gateway PagedResult<CollaboratorJoinRequestDto> payload.</summary>
private class PagedResultResponse<T>
{
    public int Total { get; set; }
    public List<T> Items { get; set; } = new();
}
