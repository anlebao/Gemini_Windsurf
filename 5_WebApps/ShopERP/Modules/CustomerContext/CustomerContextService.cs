using Microsoft.EntityFrameworkCore;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;

namespace VanAn.ShopERP.Modules.CustomerContext;

/// <summary>
/// Customer Context CC-W1 (SRS_Customer_Context_Greeting_v1.0):
/// aggregate dữ liệu LOCAL của ShopERP SQLite (Customer stub + Orders + ItemNoteText + preference).
/// Không gọi Gateway, không gọi AI (D14/D15). Mọi query filter TenantId tường minh (INV-02).
/// </summary>
public class CustomerContextService(
    ShopERPDbContext db,
    CustomerPreferenceService preferences,
    IPreferenceLabelService labelService,
    IIncidentService incidentService,
    RecommendationService recommendationService,
    IMeteringClient? metering = null,
    IVisitNotifier? notifier = null)
    : ICustomerContextService
{
    public async Task<CustomerContextDto?> GetContextAsync(
        Guid tenantId, Guid? customerId, Guid? deviceId, string? plate = null, CancellationToken ct = default)
    {
        var plateNormalized = PlateNormalizer.Normalize(plate);
        if (tenantId == Guid.Empty || (customerId is null && deviceId is null && plateNormalized is null))
            return null;

        var tenant = new TenantId(tenantId);
        var deviceKey = deviceId?.ToString().ToLowerInvariant();

        Customer? customer = null;
        if (customerId is not null || deviceId is not null)
        {
            customer = await db.Customers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(c => !c.IsDeleted && c.TenantId == tenant
                    && ((customerId != null && c.Id == customerId)
                        || (customerId == null && deviceId != null && c.DeviceId == deviceId)), ct);

            // Resolve được khách → confirmed; chỉ có device → pseudonymous (SRS §4.2).
            if (customer is null && customerId is not null)
                return null;
        }
        else
        {
            // W2: chỉ có biển số → dùng khách của lần đến gần nhất đã được gán (nếu có).
            var assignedCustomerId = await db.StoreVisitEvents
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(v => !v.IsDeleted && v.TenantId == tenant
                    && v.PlateNormalized == plateNormalized && v.CustomerId != null)
                .OrderByDescending(v => v.OccurredAt)
                .Select(v => v.CustomerId)
                .FirstOrDefaultAsync(ct);

            if (assignedCustomerId is Guid assigned)
            {
                customer = await db.Customers
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => !c.IsDeleted && c.TenantId == tenant && c.Id == assigned, ct);
            }
        }

        var ordersQuery = db.Orders
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(o => !o.IsDeleted && o.TenantId == tenant
                && ((customer != null && o.CustomerId == customer.Id)
                    || (customer == null && deviceKey != null
                        && o.CustomerDeviceId != null && o.CustomerDeviceId.ToLower() == deviceKey)));

        var orderCount = await ordersQuery.CountAsync(ct);

        // Project raw fields only — string composition happens in memory so EF never has to
        // translate int→string concat (SQLite provider cannot).
        var rawOrders = await ordersQuery
            .OrderByDescending(o => o.CreatedAt)
            .Take(5)
            .Select(o => new
            {
                o.Id,
                o.CreatedAt,
                o.TotalAmount,
                o.OrderType,
                Items = o.Items
                    .Select(i => new { i.ProductName, i.Quantity, i.ItemNoteText })
                    .ToList()
            })
            .ToListAsync(ct);

        var recentOrders = rawOrders
            .Select(o => new CustomerContextOrderDto
            {
                OrderId = o.Id,
                CreatedAt = o.CreatedAt,
                TotalAmount = o.TotalAmount,
                OrderType = o.OrderType,
                ItemSummaries = o.Items
                    .Select(i => $"{i.ProductName} ×{i.Quantity}"
                        + (string.IsNullOrWhiteSpace(i.ItemNoteText) ? string.Empty : $" ({i.ItemNoteText})"))
                    .ToList()
            })
            .ToList();

        var prefs = await preferences.GetPreferencesAsync(tenantId, deviceKey, customer?.Id, ct);

        // CC-W2 (FR-VS-4): "lần thứ N" — chỉ Confirmed + Pseudonymous.
        var visitsQuery = db.StoreVisitEvents
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(v => !v.IsDeleted && v.TenantId == tenant
                && v.Confidence != VisitConfidence.Inferred
                && ((customer != null && v.CustomerId == customer.Id)
                    || (customer == null && plateNormalized != null && v.PlateNormalized == plateNormalized)));

        var visitCount = await visitsQuery.CountAsync(ct);
        var lastVisitAt = await visitsQuery
            .OrderByDescending(v => v.OccurredAt)
            .Select(v => (DateTime?)v.OccurredAt)
            .FirstOrDefaultAsync(ct);

        // FR-CX-4: không có khách, không có đơn, không có lần đến → empty state (null).
        // Tránh card "xe quen" rỗng cho biển số chưa từng đến.
        if (customer is null && visitCount == 0 && orderCount == 0)
            return null;

        // CC-W3: nhãn gu + sự cố + gợi ý (chỉ khi đã xác định khách).
        var labels = customer is not null
            ? await labelService.GetAsync(tenantId, customer.Id, ct)
            : new List<CustomerContextLabelDto>();

        var incidents = customer is not null
            ? await incidentService.GetAsync(tenantId, customer.Id, 24, ct)
            : new List<CustomerContextIncidentDto>();

        var recommendations = recommendationService.Build(recentOrders.FirstOrDefault(), labels);

        // CC-W4-V6-F7 (SRS §13): KPI metering — fire-and-forget, metadata no-PII.
        var resolveSource = customerId is not null ? "customer" : deviceId is not null ? "device" : "plate";
        var panelConfidence = customer is not null ? "confirmed" : plateNormalized is not null ? "pseudonymous" : "none";
        _ = metering?.RecordUsageAsync(new MeteringUsageEvent(
            tenantId, "context.panel.shown", 1, "count", DateTime.UtcNow,
            $"ctx:{tenantId:N}:{customerId?.ToString("N") ?? deviceId?.ToString("N") ?? plateNormalized}:{DateTime.UtcNow:yyyyMMddHH}",
            MetadataJson: $"{{\"resolveSource\":\"{resolveSource}\",\"confidence\":\"{panelConfidence}\"}}"), null, ct);

        // CC-W4-V6-3: personel profili (doğum yılı + ghi chü) — ShopERP-local.
        var profile = customer is null ? null : await db.CustomerStaffProfiles
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => !p.IsDeleted && p.TenantId == tenant && p.CustomerId == customer.Id, ct);

        return new CustomerContextDto
        {
            CustomerId = customer?.Id,
            PreferredName = customer?.PreferredName,
            FullName = customer?.FullName,
            PhoneNumber = customer?.PhoneNumber,
            BirthYear = profile?.BirthYear,
            StaffNote = profile?.StaffNote,
            Salutation = customer?.Salutation,
            NameConfirmed = customer?.CanDisplayPreferredName == true,
            DisplayName = BuildDisplayName(customer),
            Tier = customer?.CustomerTier ?? string.Empty,
            LoyaltyPoints = customer?.LoyaltyPoints ?? 0,
            TotalSpent = customer?.TotalSpent ?? 0,
            LastOrderDate = customer?.LastOrderDate,
            OrderCount = orderCount,
            VisitCount = visitCount,
            LastVisitAt = lastVisitAt,
            PlateNormalized = plateNormalized,
            Confidence = customer is not null
                ? "confirmed"
                : (plateNormalized is not null ? "pseudonymous" : "none"),
            RecentOrders = recentOrders,
            Labels = labels,
            Incidents = incidents,
            Recommendations = recommendations,
            Preferences = prefs.Select(p => new CustomerContextPreferenceDto
            {
                ProductName = p.ProductName,
                LatestNote = p.LatestNote,
                OrderCount = p.OrderCount,
                Confidence = p.Confidence
            }).ToList()
        };
    }

    public async Task<bool> SetNameAsync(
        Guid tenantId, Guid customerId, string? preferredName, string? salutation,
        Guid? staffId, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || customerId == Guid.Empty)
            return false;

        var tenant = new TenantId(tenantId);
        var customer = await db.Customers
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => !c.IsDeleted && c.TenantId == tenant && c.Id == customerId, ct);

        if (customer is null)
            return false;

        customer.SetPreferredName(preferredName, salutation, CustomerNameSource.StaffConfirmed, staffId);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>CC-W4-V6-3: personel profil formu — ad/telefon Customer'a, yaş/not StaffProfile'a.</summary>
    public async Task<bool> UpdateCustomerProfileAsync(
        Guid tenantId, Guid customerId, string? fullName, string? phoneNumber,
        int? birthYear, string? staffNote, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || customerId == Guid.Empty)
            return false;

        var tenant = new TenantId(tenantId);
        var customer = await db.Customers
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => !c.IsDeleted && c.TenantId == tenant && c.Id == customerId, ct);
        if (customer is null)
            return false;

        var name = string.IsNullOrWhiteSpace(fullName) ? customer.FullName : fullName.Trim();
        var phone = string.IsNullOrWhiteSpace(phoneNumber) ? customer.PhoneNumber : phoneNumber.Trim();
        customer.UpdateCustomerDetails(name, phone, customer.Email, customer.CustomerTier, customer.DeviceId, customer.IsActive);

        var profile = await db.CustomerStaffProfiles
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => !p.IsDeleted && p.TenantId == tenant && p.CustomerId == customerId, ct);
        if (profile is null)
        {
            profile = new CustomerStaffProfile(tenant, customerId);
            db.CustomerStaffProfiles.Add(profile);
        }
        profile.UpdateProfile(birthYear, staffNote);

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> AssignCustomerAsync(
        Guid tenantId, string plate, Guid customerId, CancellationToken ct = default)
    {
        var plateNormalized = PlateNormalizer.Normalize(plate);
        if (tenantId == Guid.Empty || customerId == Guid.Empty || plateNormalized is null)
            return false;

        var tenant = new TenantId(tenantId);

        var customerExists = await db.Customers
            .IgnoreQueryFilters()
            .AnyAsync(c => !c.IsDeleted && c.TenantId == tenant && c.Id == customerId, ct);
        if (!customerExists)
            return false;

        var visit = await db.StoreVisitEvents
            .IgnoreQueryFilters()
            .Where(v => !v.IsDeleted && v.TenantId == tenant && v.PlateNormalized == plateNormalized)
            .OrderByDescending(v => v.OccurredAt)
            .FirstOrDefaultAsync(ct);

        if (visit is null)
            return false;
        if (visit.CustomerId is not null && visit.CustomerId != customerId)
            return false;

        visit.AssignCustomer(customerId);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<List<CustomerSearchResultDto>> SearchAsync(
        Guid tenantId, string query, int take = 10, CancellationToken ct = default)
    {
        var q = query?.Trim();
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(q))
            return new List<CustomerSearchResultDto>();

        var tenant = new TenantId(tenantId);

        return await db.Customers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => !c.IsDeleted && c.TenantId == tenant && c.FullName.Contains(q))
            .OrderByDescending(c => c.LastOrderDate ?? c.UpdatedAt)
            .Take(Math.Clamp(take, 1, 20))
            .Select(c => new CustomerSearchResultDto
            {
                CustomerId = c.Id,
                FullName = c.FullName,
                Tier = c.CustomerTier,
                HasPreferredName = c.PreferredName != null && c.PreferredName != "",
                LastOrderDate = c.LastOrderDate
            })
            .ToListAsync(ct);
    }

    // === CC-W3 delegates (một cửa vào duy nhất — D14) ===

    public Task<int> ProposeLabelsAsync(Guid tenantId, Guid customerId, CancellationToken ct = default)
        => labelService.ProposeFromOrdersAsync(tenantId, customerId, ct);

    /// <summary>CC-W4-V6: lưu ArrivalNote (JSON) lên visit mới nhất của session — guard nhập nhanh sau issue.</summary>
    public async Task<StoreVisitEvent?> SetArrivalNoteAsync(
        Guid tenantId, Guid vehicleSessionId, string? arrivalNoteJson, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || vehicleSessionId == Guid.Empty)
            return null;
        if (arrivalNoteJson is { Length: > 500 })
            return null;

        var visit = await db.StoreVisitEvents
            .IgnoreQueryFilters()
            .Where(v => !v.IsDeleted && v.TenantId == new TenantId(tenantId)
                && v.VehicleSessionId == vehicleSessionId)
            .OrderByDescending(v => v.OccurredAt)
            .FirstOrDefaultAsync(ct);

        if (visit is null)
            return null;

        visit.SetArrivalNote(arrivalNoteJson);
        await db.SaveChangesAsync(ct);

        // CC-W4-V6-F4b: note đến SAU broadcast cấp QR — re-broadcast để quầy thấy note
        // realtime (panel refresh + popup re-fire + TTS đọc note ưu tiên 1).
        if (notifier is not null)
            await notifier.NotifyArrivedAsync(new CustomerArrivedDto(
                visit.Id, visit.CustomerId, visit.PlateNormalized,
                visit.Source.ToString(), visit.Confidence.ToString(), visit.OccurredAt), ct);
        return visit;
    }

    /// <summary>
    /// CC-W4: panel 'Vừa ghé' — lượt đến trong cửa sổ gần đây, mới nhất trước.
    /// DisplayName chỉ khi khách xác định và tên được phép hiển thị (INV-01).
    /// </summary>
    public async Task<List<RecentArrivalDto>> GetRecentArrivalsAsync(
        Guid tenantId, TimeSpan within, int take = 20, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || take <= 0)
            return new List<RecentArrivalDto>();

        var tenant = new TenantId(tenantId);
        var since = DateTime.UtcNow - within;

        var visits = await db.StoreVisitEvents
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(v => !v.IsDeleted && v.TenantId == tenant && v.OccurredAt >= since)
            .OrderByDescending(v => v.OccurredAt)
            .Take(take)
            .ToListAsync(ct);

        if (visits.Count == 0)
            return new List<RecentArrivalDto>();

        var customerIds = visits.Where(v => v.CustomerId != null).Select(v => v.CustomerId!.Value).Distinct().ToList();
        var customers = await db.Customers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => !c.IsDeleted && c.TenantId == tenant && customerIds.Contains(c.Id))
            .ToListAsync(ct);
        var customerMap = customers.ToDictionary(c => c.Id);

        var result = new List<RecentArrivalDto>(visits.Count);
        foreach (var v in visits)
        {
            Customer? customer = v.CustomerId is Guid cid && customerMap.TryGetValue(cid, out var c) ? c : null;

            // "Lần thứ N" tại thời điểm visit — cùng quy tắc FR-VS-4 (bỏ Inferred).
            var count = await db.StoreVisitEvents
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(x => !x.IsDeleted && x.TenantId == tenant
                    && x.Confidence != VisitConfidence.Inferred
                    && x.OccurredAt <= v.OccurredAt
                    && ((customer != null && x.CustomerId == customer.Id)
                        || (customer == null && v.PlateNormalized != null && x.PlateNormalized == v.PlateNormalized)))
                .CountAsync(ct);

            result.Add(new RecentArrivalDto
            {
                VisitId = v.Id,
                CustomerId = v.CustomerId,
                DisplayName = customer is { CanDisplayPreferredName: true } ? BuildDisplayName(customer) : null,
                PlateNormalized = v.PlateNormalized,
                VehicleSessionId = v.VehicleSessionId,
                Source = v.Source.ToString(),
                Confidence = v.Confidence.ToString(),
                OccurredAtUtc = v.OccurredAt,
                VisitCount = count,
                ArrivalNote = v.ArrivalNote
            });
        }

        return result;
    }

    public Task<bool> ConfirmLabelAsync(Guid tenantId, Guid labelId, Guid? staffId, CancellationToken ct = default)
        => labelService.ConfirmAsync(tenantId, labelId, staffId, ct);

    public Task<bool> RejectLabelAsync(Guid tenantId, Guid labelId, Guid? staffId, CancellationToken ct = default)
        => labelService.RejectAsync(tenantId, labelId, staffId, ct);

    public Task<bool> RecordIncidentAsync(
        Guid tenantId, Guid? customerId, IncidentCategory category,
        IncidentSeverity severity, string description, CancellationToken ct = default)
        => incidentService.RecordAsync(tenantId, customerId, category, severity, description, null, ct);

    /// <summary>INV-01 + FR-NM-2: tên chỉ hiện khi nguồn hợp lệ; không suy giới tính từ tên.</summary>
    internal static string BuildDisplayName(Customer? customer)
    {
        var salutation = string.IsNullOrWhiteSpace(customer?.Salutation) ? null : customer!.Salutation!;
        var salutationText = string.IsNullOrWhiteSpace(salutation)
            ? "Anh/Chị"
            : char.ToUpperInvariant(salutation[0]) + salutation[1..];

        if (customer is not null && customer.CanDisplayPreferredName)
            return string.IsNullOrWhiteSpace(salutation) ? customer.PreferredName! : $"{salutationText} {customer.PreferredName}";

        return salutationText;
    }
}
