using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.ShopERP.Filters;
using VanAn.ShopERP.Modules.Priority;
using VanAn.ShopERP.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace VanAn.ShopERP.Controllers;

/// <summary>
/// PR-B (magic QR onboarding): internal endpoint cho Gateway tạo bootstrap khi khách
/// lần đầu chưa có tài khoản. Auth = [InternalApiKey] (X-Internal-Api-Key) — mirror
/// InternalCustomerTokenController/InternalPrioritySessionController.
///
/// Find-or-create customer theo phone (in-memory compare vì cột PII encrypted — same
/// pattern OTP verify). Customer mới KHÔNG mark Verified (chưa qua OTP) — khi khách
/// OTP login sau này cùng SĐT sẽ upgrade đúng flow, không duplicate.
/// CustomerCreated outbox event enqueue để sync SQLite→PG (TD-CUSTSYNC-001 pattern).
/// </summary>
[ApiController]
[Route("api/internal/priority")]
[AllowAnonymous]
[InternalApiKey]
public class InternalPriorityBootstrapController(
    ICustomerRepository customerRepository,
    IPriorityBootstrapService bootstrapService,
    IOutboxRepository outboxRepository,
    VanAn.ShopERP.Infrastructure.ShopERPDbContext db,
    ILogger<InternalPriorityBootstrapController> logger) : ControllerBase
{
    public sealed record BootstrapRequest(
        Guid TenantId, Guid StaffUserId, string CustomerPhone, string? DisplayName, string PlanCode);

    /// <summary>POST /api/internal/priority/bootstrap — find-or-create + mint bootstrap token.</summary>
    [HttpPost("bootstrap")]
    public async Task<IActionResult> Create([FromBody] BootstrapRequest request, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (request.TenantId == Guid.Empty)
            return BadRequest(new { error = "tenant_required" });
        if (string.IsNullOrWhiteSpace(request.CustomerPhone))
            return BadRequest(new { error = "phone_required" });
        if (string.IsNullOrWhiteSpace(request.PlanCode))
            return BadRequest(new { error = "plan_required" });

        var phone = request.CustomerPhone.Trim();
        // Internal call không có ambient tenant — IgnoreQueryFilters + filter tenant explicit.
        // PhoneNumber encrypted-value-converter: equality ciphertext không match, phải
        // materialize rồi compare in-memory (same pattern OTP verify nhưng tenant-explicit).
        var tenantCustomers = await db.Customers
            .IgnoreQueryFilters()
            .Where(c => !c.IsDeleted && c.TenantId == new TenantId(request.TenantId))
            .ToListAsync(ct);
        var customer = tenantCustomers.FirstOrDefault(c =>
            string.Equals(c.PhoneNumber, phone, StringComparison.Ordinal));
        var isNew = false;

        if (customer is null)
        {
            customer = new Customer(
                new TenantId(request.TenantId),
                string.IsNullOrWhiteSpace(request.DisplayName) ? "Khách VIP" : request.DisplayName.Trim(),
                phone);
            customer = await customerRepository.AddAsync(customer);
            isNew = true;
            logger.LogInformation("Bootstrap: created customer {CustomerId} cho tenant {TenantId}",
                customer.Id, request.TenantId);

            // TD-CUSTSYNC-001 pattern: enqueue CustomerCreated outbox → NATS → PG upsert.
            // Non-blocking — failure không rollback customer creation.
            try
            {
                var payload = new
                {
                    CustomerId = customer.Id,
                    TenantId = customer.TenantId.Value,
                    FullName = customer.FullName,
                    PhoneNumber = customer.PhoneNumber,
                    Email = customer.Email,
                    DeviceId = customer.DeviceId,
                    IdentityLevel = (int)customer.IdentityLevel
                };
                var outboxEvent = new OutboxEvent(
                    customer.TenantId,
                    new ElectronicInvoiceId(Guid.Empty),
                    "CustomerCreated",
                    JsonSerializer.Serialize(payload));
                await outboxRepository.EnqueueAsync(outboxEvent);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Bootstrap: enqueue CustomerCreated failed cho {CustomerId} — sync PG trễ", customer.Id);
            }
        }

        var (rawToken, tokenId) = await bootstrapService.MintAsync(
            request.TenantId, customer.Id, request.PlanCode, request.StaffUserId, ct);

        return Ok(new
        {
            bootstrapToken = rawToken,
            tokenId,
            customerId = customer.Id,
            isNewCustomer = isNew,
            expiresInSeconds = (int)PriorityBootstrapService.TokenTtl.TotalSeconds
        });
    }
}
