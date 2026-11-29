using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace VanAn.Gateway.Controllers
{
    /// <summary>
    /// CAFE TAKE-AWAY W4 (FR-PM1): Gateway forward controller for
    /// /api/customer-preferences/* → ShopERP CustomerPreferenceController.
    /// Forwards X-Customer-Token + X-Customer-Device-Id headers (pattern CustomerContextController).
    /// </summary>
    [ApiController]
    [Route("api/customer-preferences")]
    [AllowAnonymous]
    public class CustomerPreferenceForwardController(IHttpClientFactory httpClientFactory, ILogger<CustomerPreferenceForwardController> logger) : ControllerBase
    {
        private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
        private readonly ILogger<CustomerPreferenceForwardController> _logger = logger;

        [HttpGet("me")]
        public Task<IActionResult> GetMyPreferences([FromQuery] Guid tenantId)
            => ForwardAsync(HttpMethod.Get, $"/api/customer-preferences/me?tenantId={tenantId}");

        private async Task<IActionResult> ForwardAsync(HttpMethod method, string path)
        {
            try
            {
                var client = _httpClientFactory.CreateClient("shoperp");
                var reqMsg = new HttpRequestMessage(method, path);

                if (Request.Headers.TryGetValue("X-Customer-Token", out var token))
                    reqMsg.Headers.Add("X-Customer-Token", token.ToString());
                if (Request.Headers.TryGetValue("X-Customer-Device-Id", out var deviceId))
                    reqMsg.Headers.Add("X-Customer-Device-Id", deviceId.ToString());

                var response = await client.SendAsync(reqMsg);
                var content = await response.Content.ReadAsStringAsync();
                var contentType = response.Content.Headers.ContentType?.MediaType ?? "application/json";
                return new ContentResult
                {
                    StatusCode = (int)response.StatusCode,
                    Content = content,
                    ContentType = contentType
                };
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                _logger.LogWarning(ex, "ShopERP unreachable while forwarding {Method} {Path}", method, path);
                return StatusCode(503, new { error = "Dịch vụ đang bảo trì, vui lòng thử lại sau." });
            }
        }
    }
}