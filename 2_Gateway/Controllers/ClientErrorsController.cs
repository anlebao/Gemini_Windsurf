using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Concurrent;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain.Audit;

namespace VanAn.Gateway.Controllers
{
    /// <summary>
    /// Client error ingest (2026-12-04): public surface (KhachLink storefront) KHÔNG được
    /// phơi lỗi kỹ thuật ra khách — ErrorBoundary + JS reporter gửi lên đây, ghi vào
    /// AuditLog (SecurityEvent) → sysadmin xem ở trang Audit Trail + ops logs.
    /// Anonymous endpoint → sanitize input + throttle per-IP (10 reports/phút).
    /// </summary>
    [ApiController]
    [Route("api/client-errors")]
    [AllowAnonymous]
    public class ClientErrorsController(
        IAuditTrailService auditTrail,
        ILogger<ClientErrorsController> logger) : ControllerBase
    {
        private const int MaxPerMinutePerIp = 10;
        private static readonly ConcurrentDictionary<string, (int Count, DateTime WindowStart)> _buckets = new();

        public sealed record ClientErrorReport(
            string? Source, string? Message, string? Stack, string? Url);

        [HttpPost]
        public async Task<IActionResult> Report([FromBody] ClientErrorReport report, CancellationToken ct)
        {
            var message = Truncate(report.Message, 500);
            if (string.IsNullOrWhiteSpace(message))
                return BadRequest(new { error = "message required" });

            var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            if (!Allow(ip)) return StatusCode(429);

            var stack = Truncate(report.Stack, 1500);
            var url = Truncate(report.Url, 500);
            var source = Truncate(report.Source, 30) ?? "unknown";
            var ua = Request.Headers.UserAgent.ToString();

            // Luôn vào ops log (kể cả khi audit toggle OFF) — đây là kênh monitor chính.
            logger.LogError("CLIENT-ERROR [{Source}] {Url} — {Message}\n{Stack}",
                source, url, message, stack);

            // Audit trail (SecurityEvent group — hiện ở Admin/AuditTrail cho sysadmin).
            // Fire-and-forget qua AuditLogQueue bên trong — không chặn response.
            await auditTrail.LogSecurityEventAsync(
                AuditActionType.SecurityAlert,
                $"[ClientError:{source}] {url} — {message}{(stack is null ? "" : " | " + stack)}",
                ipAddress: ip, userAgent: ua, cancellationToken: ct);

            return Ok(new { reported = true });
        }

        private static bool Allow(string ip)
        {
            var now = DateTime.UtcNow;
            var entry = _buckets.AddOrUpdate(ip,
                (1, now),
                (_, e) => now - e.WindowStart > TimeSpan.FromMinutes(1) ? (1, now) : (e.Count + 1, e.WindowStart));
            return entry.Count <= MaxPerMinutePerIp;
        }

        private static string? Truncate(string? s, int max)
            => s is null ? null : s.Length <= max ? s : s[..max];
    }
}
