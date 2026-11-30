using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.KhachLinkAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Helpers;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Gateway.Services
{
    /// <summary>
    /// W3-2d (anti-drift): single source cho mọi public tenant-read — store-info,
    /// by-slug, nearby, search + batch flag/domain lookups. Trước đây logic này
    /// nằm rải rác trong TenantStoreController/CatalogController/CooperativesController
    /// (3 bản copy BuildFeatureFlagMapAsync) → fix 1 chỗ quên 2 chỗ.
    /// Mọi tenant/member search PHẢI đi qua service này (xem mobile-search-ux-pattern.md).
    /// </summary>
    public interface ITenantSearchService
    {
        Task<TenantStoreDto?> GetStoreInfoAsync(Guid tenantId, CancellationToken ct = default);
        /// <summary>Null khi slug trống / không tồn tại / tenant Suspended|Inactive|Converted.</summary>
        Task<TenantStoreDto?> GetBySlugAsync(string slug, CancellationToken ct = default);
        Task<TenantSearchResultDto> GetNearbyAsync(double lat, double lng, double radiusKm, CancellationToken ct = default);
        Task<TenantSearchResultDto> SearchAsync(string? name, double? lat, double? lng, CancellationToken ct = default);
        /// <summary>Batch ShopFeatureSettings lookup (AIChat + VoiceCall) — 1 query, không N+1.</summary>
        Task<Dictionary<Guid, TenantFeatureFlags>> GetFeatureFlagMapAsync(IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default);
        /// <summary>TenantId → KhachLink CustomDomain (active non-Directory, prefer FullCommerce).</summary>
        Task<Dictionary<Guid, string>> GetKhachLinkDomainMapAsync(IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default);
        /// <summary>
        /// "Cửa hàng của tôi" (2026-11-28): batch store-info cho list tenant của khách —
        /// TenantId → TenantStoreDto (name/slug/logo). Bỏ Suspended/Inactive/Converted
        /// (consistent GetBySlug); Pending giữ nguyên rules ẩn PII của MapToStoreDto.
        /// </summary>
        Task<Dictionary<Guid, TenantStoreDto>> GetStoreInfoMapAsync(IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default);
        /// <summary>I4.5: batch booking capability — TenantId → (HasBooking, HasOfferings).
        /// HasBooking = BookingTenantConfig.IsEnabled; HasOfferings = offering IsActive
        /// && !NeedsReview. 2 queries cho N tenant — không N+1.</summary>
        Task<Dictionary<Guid, TenantBookingCapability>> GetBookingCapabilityMapAsync(IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default);
        /// <summary>I4.5: cross-tenant offering search (PG — AppointmentOffering sống ở
        /// Gateway như FeaturedProducts). Chỉ tenant có BookingTenantConfig.IsEnabled
        /// + tenant không bị ẩn khỏi public listing.</summary>
        Task<List<PublicOfferingHitDto>> SearchOfferingsAsync(string? q, int limit = 10, CancellationToken ct = default);
    }

    public class TenantSearchService(IVanAnDbContext dbContext, IR2StorageService? r2Storage = null) : ITenantSearchService
    {
        private readonly IVanAnDbContext _dbContext = dbContext;
        private readonly IR2StorageService? _r2Storage = r2Storage;

        // Storefront 2-ảnh (2026-11-24): presigned GET TTL — mỗi store-info call mint URL mới
        // nên TTL chỉ cần cover phiên xem trang; 7 ngày khớp upload endpoint.
        private const int StorefrontImagePresignedTtlMinutes = 7 * 24 * 60;

        /// <summary>
        /// Resolve giá trị lưu trong TenantSettings (R2 key HOẶC absolute http(s) URL ngoài)
        /// → URL dùng được ngay. R2 key → presigned GET mới (presigned URL KHÔNG được lưu DB —
        /// TTL 7 ngày sẽ hết hạn). Lỗi/không config → null (UI fallback gradient CSS).
        /// </summary>
        private string? ResolveStorefrontImageUrl(string? stored)
        {
            if (string.IsNullOrWhiteSpace(stored)) return null;
            if (stored.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || stored.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return stored;
            if (_r2Storage is null) return null;
            try
            {
                return _r2Storage.GetPresignedDownloadUrl(stored.Trim(), StorefrontImagePresignedTtlMinutes);
            }
            catch (Exception)
            {
                // Presign là local crypto — throw hiếm; nuốt lỗi để storefront vẫn render (fallback CSS)
                return null;
            }
        }

        public async Task<TenantStoreDto?> GetStoreInfoAsync(Guid tenantId, CancellationToken ct = default)
        {
            // Tenant.Id là TenantId value object — so sánh qua new TenantId(guid)
            // (Known Error Pattern #1: KHÔNG dùng EF.Property<Guid>).
            var tenant = await _dbContext.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == new TenantId(tenantId), ct);

            if (tenant == null) return null;

            var flags = await GetFeatureFlagMapAsync(new List<Guid> { tenantId }, ct);
            return MapToStoreDto(tenant, featureFlags: flags,
                storefrontBannerUrl: ResolveStorefrontImageUrl(tenant.Settings?.StorefrontBannerUrl),
                storefrontBackdropUrl: ResolveStorefrontImageUrl(tenant.Settings?.StorefrontBackdropUrl),
                bookingCaps: await GetBookingCapabilityMapAsync(new List<Guid> { tenantId }, ct));
        }

        public async Task<TenantStoreDto?> GetBySlugAsync(string slug, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(slug)) return null;

            var normalizedSlug = slug.Trim().ToLowerInvariant();
            var tenant = await _dbContext.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Settings != null && t.Settings.Slug == normalizedSlug, ct);

            if (tenant == null) return null;

            // Crawl-to-Onboard (M3): không expose Suspended/Inactive/Converted
            if (tenant.Status == TenantStatus.Suspended
                || tenant.Status == TenantStatus.Inactive
                || tenant.Status == TenantStatus.Converted)
            {
                return null;
            }

            var dto = MapToStoreDto(tenant, featureFlags:
                await GetFeatureFlagMapAsync(new List<Guid> { tenant.Id.Value }, ct),
                storefrontBannerUrl: ResolveStorefrontImageUrl(tenant.Settings?.StorefrontBannerUrl),
                storefrontBackdropUrl: ResolveStorefrontImageUrl(tenant.Settings?.StorefrontBackdropUrl),
                bookingCaps: await GetBookingCapabilityMapAsync(new List<Guid> { tenant.Id.Value }, ct));

            if (tenant.Status == TenantStatus.Pending)
            {
                // M3: HIDE SĐT — Phone=null, Email=null (Luật 91/2025 Điều 16)
                return dto with
                {
                    Phone = null,
                    Email = null,
                    IsPending = true,
                    ClaimUrl = $"/store/{normalizedSlug}/claim"
                };
            }

            return dto;
        }

        public async Task<TenantSearchResultDto> GetNearbyAsync(double lat, double lng, double radiusKm, CancellationToken ct = default)
        {
            var tenants = await _dbContext.Tenants
                .AsNoTracking()
                .IgnoreQueryFilters() // public endpoint — show all tenants regardless of caller's tenant context
                .Where(t => t.Status == TenantStatus.Active || t.Status == TenantStatus.Pending)
                .ToListAsync(ct);

            var nearby = tenants
                .Where(t => t.Settings?.Latitude.HasValue == true && t.Settings?.Longitude.HasValue == true)
                .Select(t => new { Tenant = t, Distance = HaversineKm(lat, lng, t.Settings!.Latitude!.Value, t.Settings!.Longitude!.Value) })
                .Where(x => x.Distance <= radiusKm)
                .OrderBy(x => x.Distance)
                .ToList();

            var nearbyTenantIds = nearby.Select(x => x.Tenant.Id.Value).ToList();
            var khachLinkDomainMap = await GetKhachLinkDomainMapAsync(nearbyTenantIds, ct);
            var featureFlags = await GetFeatureFlagMapAsync(nearbyTenantIds, ct);
            var bookingCaps = await GetBookingCapabilityMapAsync(nearbyTenantIds, ct);

            return new TenantSearchResultDto
            {
                Results = nearby.Select(x => MapToStoreDto(x.Tenant, x.Distance, khachLinkDomainMap, featureFlags, bookingCaps: bookingCaps)).ToList(),
                SuggestedKeywords = [],
                MatchStrategy = "nearby"
            };
        }

        /// <summary>
        /// Search tenants by name OR FeaturedProduct.DisplayName (PG-only).
        /// Issue #166 ordering + W3-2c Pattern B (normalized in-memory contains/token/fuzzy + DidYouMean).
        /// </summary>
        public async Task<TenantSearchResultDto> SearchAsync(string? name, double? lat, double? lng, CancellationToken ct = default)
        {
            var baseQuery = _dbContext.Tenants
                .AsNoTracking()
                .IgnoreQueryFilters() // public endpoint — show all tenants regardless of caller's tenant context
                .Where(t => t.Status == TenantStatus.Active || t.Status == TenantStatus.Pending);

            string matchStrategy = "all"; // all | contains | token | prefix | fuzzy | suggested
            List<Tenant> tenants;
            // W3-2c (Pattern B): fuzzy score map + DidYouMean — chỉ set khi strategy="fuzzy".
            Dictionary<Guid, double>? fuzzyScores = null;
            string? didYouMean = null;

            if (string.IsNullOrWhiteSpace(name))
            {
                // No keyword — return all active tenants (legacy behavior, Take 50)
                tenants = await baseQuery.Take(50).ToListAsync(ct);
                matchStrategy = "all";
            }
            else
            {
                var q = name.Trim();

                // ── Level 1: ILIKE contains on Name OR FeaturedProduct.DisplayName ──
                var matched = await baseQuery
                    .Where(t => EF.Functions.ILike(t.Name, $"%{q}%")
                                || _dbContext.FeaturedProducts.Any(fp => fp.TenantId == t.Id && fp.IsActive && EF.Functions.ILike(fp.DisplayName, $"%{q}%")))
                    .Take(50)
                    .ToListAsync(ct);

                if (matched.Count > 0)
                {
                    matchStrategy = "contains";
                    tenants = matched;
                }
                else
                {
                    // ── Level 2+: normalized in-memory matching (Pattern B — mobile-search-ux-pattern.md) ──
                    // Normalize bỏ dấu cho MỌI level → "tra sua" khớp "Trà Sữa 79";
                    // fuzzy (levenshtein + Dice) chịu sai chính tả. Bounded 500 candidates,
                    // không cần pg_trgm/unaccent. Level nhỏ nhất có kết quả thắng.
                    var candidates = await baseQuery
                        .OrderBy(t => t.Name)
                        .Take(FuzzyCandidateLimit)
                        .ToListAsync(ct);

                    var qNorm = NormalizeSearchText(q);
                    var qTokens = qNorm.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Where(tok => tok.Length >= 2).ToList();

                    // level: 2=contains-norm · 3=token · 4=fuzzy (prefix ⊂ contains → dead, bỏ)
                    var levelHits = new List<(int Level, Tenant T, double Score)>();
                    foreach (var t in candidates)
                    {
                        var n = NormalizeSearchText(t.Name);
                        if (n.Length == 0) continue;
                        if (qNorm.Length > 0 && n.Contains(qNorm))
                            levelHits.Add((2, t, 1));
                        else if (qTokens.Count > 0 && qTokens.Any(tok => n.Contains(tok)))
                            levelHits.Add((3, t, qTokens.Count(tok => n.Contains(tok))));
                        else if (qNorm.Length >= 3)
                        {
                            var sim = SearchSimilarity(qNorm, n);
                            if (sim >= FuzzyThreshold)
                                levelHits.Add((4, t, sim));
                        }
                    }

                    var bestLevel = levelHits.Count > 0 ? levelHits.Min(h => h.Level) : 0;
                    var levelResult = levelHits
                        .Where(h => h.Level == bestLevel)
                        .OrderByDescending(h => h.Score)
                        .ThenBy(h => h.T.Name)
                        .Take(50)
                        .ToList();

                    if (bestLevel == 2)
                    {
                        matchStrategy = "contains";
                        tenants = levelResult.Select(h => h.T).ToList();
                    }
                    else if (bestLevel == 3)
                    {
                        matchStrategy = "token";
                        tenants = levelResult.Select(h => h.T).ToList();
                    }
                    else if (bestLevel == 4)
                    {
                        matchStrategy = "fuzzy";
                        tenants = levelResult.Select(h => h.T).ToList();
                        fuzzyScores = levelResult.ToDictionary(h => h.T.Id.Value, h => h.Score);
                        // DidYouMean khi match chưa chắc (score < 0.9) — 0.8-0.9 vẫn nên cho
                        // user confirm (vd "antam"→"An Tâm" 0.83); ≥0.9 là gần như chắc → ẩn chip.
                        if (levelResult[0].Score < 0.9)
                            didYouMean = levelResult[0].T.Name;
                    }
                    else
                    {
                        // ── Level 5: Suggested — return top 10 Active tenants (avoid empty) ──
                        tenants = await baseQuery
                            .Where(t => t.Status == TenantStatus.Active)
                            .OrderBy(t => t.Name)
                            .Take(10)
                            .ToListAsync(ct);
                        matchStrategy = "suggested";
                    }
                }
            }

            // Batch lookups (1 query mỗi loại — không N+1)
            var tenantIds = tenants.Select(t => t.Id.Value).ToList();
            var khachLinkDomainMap = await GetKhachLinkDomainMapAsync(tenantIds, ct);
            var featureFlags = await GetFeatureFlagMapAsync(tenantIds, ct);
            var bookingCaps = await GetBookingCapabilityMapAsync(tenantIds, ct);

            // Compute distance + sort theo Issue #166 ordering rules
            var userLat = lat;
            var userLng = lng;
            var qForSort = name?.Trim() ?? "";

            var dtos = tenants.Select(t =>
            {
                double? dist = null;
                if (userLat.HasValue && userLng.HasValue
                    && t.Settings?.Latitude.HasValue == true && t.Settings?.Longitude.HasValue == true)
                {
                    dist = HaversineKm(userLat.Value, userLng.Value, t.Settings!.Latitude!.Value, t.Settings!.Longitude!.Value);
                }
                return MapToStoreDto(t, dist, khachLinkDomainMap, featureFlags, bookingCaps: bookingCaps);
            }).ToList();

            // Issue #166 ordering: Active first, then Pending; within each: relevance, then distance
            dtos = dtos
                .OrderByDescending(d => !d.IsPending) // Active (false→1) before Pending (true→0)
                .ThenByDescending(d =>
                    string.Equals(d.Name, qForSort, StringComparison.OrdinalIgnoreCase) ? 5
                    : d.Name.StartsWith(qForSort, StringComparison.OrdinalIgnoreCase) ? 4
                    : d.Name.Contains(qForSort, StringComparison.OrdinalIgnoreCase) ? 3
                    : matchStrategy == "token" ? 2
                    : matchStrategy == "prefix" ? 1
                    : 0)
                // W3-2c: fuzzy — order theo similarity score (non-fuzzy → all 0, no-op)
                .ThenByDescending(d => fuzzyScores?.GetValueOrDefault(d.Id) ?? 0)
                .ThenBy(d => d.DistanceKm ?? double.MaxValue) // closer first (if location provided)
                .ThenBy(d => d.Name)
                .ToList();

            // Suggested keywords (chỉ khi không có direct match)
            List<string> suggestedKeywords = new();
            if (matchStrategy is "token" or "prefix" or "suggested")
            {
                var inputTokens = qForSort.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => t.ToLowerInvariant())
                    .ToHashSet();

                suggestedKeywords = tenants
                    .SelectMany(t => t.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    .Where(w => w.Length >= 3)
                    .Select(w => w.ToLowerInvariant())
                    .Where(w => !inputTokens.Contains(w))
                    .Distinct()
                    .Take(5)
                    .ToList();
            }

            return new TenantSearchResultDto
            {
                Results = dtos,
                SuggestedKeywords = suggestedKeywords,
                MatchStrategy = matchStrategy,
                DidYouMean = didYouMean
            };
        }

        public async Task<Dictionary<Guid, TenantFeatureFlags>> GetFeatureFlagMapAsync(IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default)
        {
            if (tenantIds.Count == 0)
                return new Dictionary<Guid, TenantFeatureFlags>();

            var idList = tenantIds.Distinct().ToList();
            var idVos = idList.Select(id => new TenantId(id)).ToList();
            var rows = await _dbContext.ShopFeatureSettings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(s => idVos.Contains(s.TenantId))
                .Select(s => new { s.TenantId.Value, s.AIChat_Enabled, s.Voice_Call_Enabled, s.Takeaway_Mode_Enabled, s.Livestream_Enabled })
                .ToListAsync(ct);

            return rows.ToDictionary(
                r => r.Value,
                r => new TenantFeatureFlags(r.AIChat_Enabled, r.Voice_Call_Enabled, r.Takeaway_Mode_Enabled, r.Livestream_Enabled));
        }

        public async Task<Dictionary<Guid, string>> GetKhachLinkDomainMapAsync(IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default)
        {
            if (tenantIds.Count == 0)
                return new Dictionary<Guid, string>();

            var idList = tenantIds.Distinct().ToList();
            return (await _dbContext.KhachLinkInstances
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(i => i.OwnerTenantId != null
                    && idList.Contains(i.OwnerTenantId.Value)
                    && i.IsActive
                    && i.Profile != KhachLinkProfile.Directory)
                .OrderBy(i => i.Profile) // FullCommerce=0, Reseller=4 — prefer FullCommerce
                .ToListAsync(ct))
                .GroupBy(i => i.OwnerTenantId!.Value)
                .ToDictionary(g => g.Key, g => g.First().CustomDomain);
        }

        public async Task<Dictionary<Guid, TenantStoreDto>> GetStoreInfoMapAsync(
            IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default)
        {
            if (tenantIds.Count == 0)
                return new Dictionary<Guid, TenantStoreDto>();

            var idVos = tenantIds.Distinct().Select(id => new TenantId(id)).ToList();
            var tenants = await _dbContext.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(t => idVos.Contains(t.Id)
                    && t.Status != TenantStatus.Suspended
                    && t.Status != TenantStatus.Inactive
                    && t.Status != TenantStatus.Converted)
                .ToListAsync(ct);

            var bookingCaps = await GetBookingCapabilityMapAsync(tenantIds, ct);
            return tenants.ToDictionary(
                t => t.Id.Value,
                t => MapToStoreDto(t,
                    bookingCaps: bookingCaps,
                    storefrontBannerUrl: ResolveStorefrontImageUrl(t.Settings?.StorefrontBannerUrl),
                    storefrontBackdropUrl: ResolveStorefrontImageUrl(t.Settings?.StorefrontBackdropUrl)));
        }

        public async Task<Dictionary<Guid, TenantBookingCapability>> GetBookingCapabilityMapAsync(
            IReadOnlyCollection<Guid> tenantIds, CancellationToken ct = default)
        {
            var map = new Dictionary<Guid, TenantBookingCapability>();
            if (tenantIds.Count == 0)
                return map;

            var idVos = tenantIds.Distinct().Select(id => new TenantId(id)).ToList();
            var bookingEnabled = (await _dbContext.BookingTenantConfigs
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(c => c.IsEnabled && idVos.Contains(c.TenantId))
                    .Select(c => c.TenantId.Value)
                    .ToListAsync(ct))
                .ToHashSet();
            var hasOfferings = (await _dbContext.AppointmentOfferings
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(o => o.IsActive && !o.NeedsReview && idVos.Contains(o.TenantId))
                    .Select(o => o.TenantId.Value)
                    .Distinct()
                    .ToListAsync(ct))
                .ToHashSet();

            foreach (var id in tenantIds.Distinct())
                map[id] = new TenantBookingCapability(bookingEnabled.Contains(id), hasOfferings.Contains(id));
            return map;
        }

        // I4.5 RV fix: offering search match theo TỪNG TOKEN (any-token), không phải
        // cả câu nguyên vẹn — "tôi muốn đặt lịch massage" chỉ có "massage" khớp tên
        // offering. Stopwords tiếng Việt + token <3 chars loại bỏ trước khi match.
        private static readonly HashSet<string> OfferingStopwords = new(StringComparer.Ordinal)
        {
            "toi", "muon", "can", "tim", "kiem", "cho", "gan", "day", "dau", "khong",
            "nao", "the", "nay", "kia", "xin", "giup", "minh", "lam", "sao", "duoc",
            "voi", "nhe", "nhi", "ngay", "tai", "quan", "khu", "vuc", "co", "bi", "la"
        };

        /// <summary>Tokenize query cho offering search — normalize (bỏ dấu) → split →
        /// drop stopwords + token ngắn → distinct. Trả [] khi không còn keyword dùng được.</summary>
        public static List<string> ExtractOfferingTokens(string? q)
        {
            var normalized = NormalizeSearchText(q);
            if (normalized.Length == 0)
                return [];
            return normalized
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length >= 3 && !OfferingStopwords.Contains(t))
                .Distinct()
                .ToList();
        }

        public async Task<List<PublicOfferingHitDto>> SearchOfferingsAsync(
            string? q, int limit = 10, CancellationToken ct = default)
        {
            var tokens = ExtractOfferingTokens(q);
            if (tokens.Count == 0)
                return [];

            // Over-fetch trước khi lọc tenant booking-enabled (offering của tenant
            // chưa bật booking không điều hướng được — loại khỏi kết quả).
            var baseQuery = _dbContext.AppointmentOfferings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(o => o.IsActive && !o.NeedsReview);

            List<AppointmentOffering> offerings;
            if (_dbContext.ProviderName.StartsWith("Npgsql", StringComparison.Ordinal))
            {
                // 1 query nhỏ per token (≤6) — deterministic, tránh primitive-collection
                // Any() translation edge-case trên Npgsql.
                var seen = new Dictionary<Guid, (AppointmentOffering O, int Score)>();
                foreach (var tk in tokens.Take(6))
                {
                    var hits = await baseQuery
                        .Where(o => EF.Functions.ILike(o.DisplayName, $"%{tk}%"))
                        .Take(limit * 2)
                        .ToListAsync(ct);
                    foreach (var h in hits)
                        seen[h.Id] = (h, (seen.TryGetValue(h.Id, out var prev) ? prev.Score : 0) + 1);
                }
                offerings = seen.Values
                    .OrderByDescending(x => x.Score)
                    .ThenBy(x => x.O.DisplayName)
                    .Take(limit * 4)
                    .Select(x => x.O)
                    .ToList();
            }
            else
            {
                // SQLite/test provider không translate ILIKE — normalized any-token
                // contains in-memory (Pattern B, cùng normalize pipeline).
                var candidates = await baseQuery
                    .OrderBy(o => o.DisplayName)
                    .Take(FuzzyCandidateLimit)
                    .ToListAsync(ct);
                offerings = candidates
                    .Select(o => (O: o, Score: tokens.Count(t => NormalizeSearchText(o.DisplayName).Contains(t))))
                    .Where(x => x.Score > 0)
                    .OrderByDescending(x => x.Score)
                    .ThenBy(x => x.O.DisplayName)
                    .Take(limit * 4)
                    .Select(x => x.O)
                    .ToList();
            }
            if (offerings.Count == 0)
                return [];

            var tenantIds = offerings.Select(o => o.TenantId.Value).Distinct().ToList();
            var caps = await GetBookingCapabilityMapAsync(tenantIds, ct);
            var eligibleIds = tenantIds.Where(id => caps.GetValueOrDefault(id).HasBooking).ToList();
            if (eligibleIds.Count == 0)
                return [];

            var storeMap = await GetStoreInfoMapAsync(eligibleIds, ct);
            return offerings
                .Where(o => storeMap.ContainsKey(o.TenantId.Value))
                .Take(limit)
                .Select(o =>
                {
                    var st = storeMap[o.TenantId.Value];
                    return new PublicOfferingHitDto(o.Id, st.Id, st.Slug, st.Name,
                        o.DisplayName, o.Price, o.DurationMinutes);
                })
                .ToList();
        }

        private static TenantStoreDto MapToStoreDto(Tenant t, double? distanceKm = null,
            Dictionary<Guid, string>? khachLinkDomainMap = null,
            IReadOnlyDictionary<Guid, TenantFeatureFlags>? featureFlags = null,
            string? storefrontBannerUrl = null,
            string? storefrontBackdropUrl = null,
            IReadOnlyDictionary<Guid, TenantBookingCapability>? bookingCaps = null)
        {
            var isPending = t.Status == TenantStatus.Pending;
            // W3-1 (FR-V8): expose flagship toggles cho contextual entries — Pending ẩn hết.
            var flags = featureFlags != null && featureFlags.TryGetValue(t.Id.Value, out var f) ? f : default;
            // I4.5: booking capability — Pending ẩn như flagship toggles.
            var caps = bookingCaps != null && bookingCaps.TryGetValue(t.Id.Value, out var c) ? c : default;
            return new()
            {
                Id = t.Id.Value,
                Name = t.Name,
                // Pending: hide address/phone/email per Luật 91/2025 Điều 16 — only show name
                Address = isPending ? string.Empty : (t.Settings?.Address ?? string.Empty),
                Phone = isPending ? string.Empty : (t.Settings?.ContactPhone ?? string.Empty),
                Email = isPending ? string.Empty : (t.Settings?.ContactEmail ?? string.Empty),
                Latitude = isPending ? null : t.Settings?.Latitude,
                Longitude = isPending ? null : t.Settings?.Longitude,
                DistanceKm = distanceKm,
                Slug = t.Settings?.Slug,
                SocialLinksFb = isPending ? null : t.Settings?.SocialLinksFb,
                SocialLinksTiktok = isPending ? null : t.Settings?.SocialLinksTiktok,
                BrandStory = isPending ? null : t.Settings?.BrandStory,
                LogoUrl = isPending ? null : t.Settings?.LogoUrl,
                Theme = t.Settings?.Theme ?? ThemeType.Classic,
                NavColor = t.Settings?.NavColor,
                HeaderColor = t.Settings?.HeaderColor,
                FooterColor = t.Settings?.FooterColor,
                // Storefront 2-ảnh (2026-11-24): resolved URL (presigned/external); Pending → ẩn như fields khác
                StorefrontBannerUrl = isPending ? null : storefrontBannerUrl,
                StorefrontBackdropUrl = isPending ? null : storefrontBackdropUrl,
                // Storefront vertical (Phương án A): không nhạy cảm — Pending vẫn cần labels cơ bản
                StorefrontVertical = t.Settings?.StorefrontVertical ?? StorefrontVertical.General,
                // Pending: no KhachLink domain link (don't redirect to profile)
                KhachLinkDomain = isPending ? null : khachLinkDomainMap?.GetValueOrDefault(t.Id.Value),
                IsPending = isPending,
                ClaimUrl = isPending && !string.IsNullOrEmpty(t.Settings?.Slug)
                    ? $"/store/{t.Settings.Slug}/claim"
                    : null,
                // W3-1 (FR-V8): chỉ 2 bool public-safe — không lộ config khác.
                AiChatEnabled = !isPending && flags.AiChatEnabled,
                VoiceCallEnabled = !isPending && flags.VoiceCallEnabled,
                // I4.5: booking capability flags cho dual-flow chips.
                HasBooking = !isPending && caps.HasBooking,
                HasOfferings = !isPending && caps.HasOfferings
            };
        }

        private static double HaversineKm(double lat1, double lng1, double lat2, double lng2)
        {
            const double R = 6371.0; // Earth radius km
            double dLat = (lat2 - lat1) * Math.PI / 180.0;
            double dLng = (lng2 - lng1) * Math.PI / 180.0;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                       Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                       Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
            double c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
            return R * c;
        }

        // ── W3-2c: fuzzy search helpers (Pattern B — mobile-search-ux-pattern.md) ──
        // Logic đã move sang VanAn.Shared.Helpers.SearchTextNormalizer (2026-11-28)
        // để client WASM/Directory reuse (Personalized DidYouMean). Static methods
        // dưới đây là thin-wrapper delegate — signature giữ nguyên cho callers/tests.

        private const int FuzzyCandidateLimit = 500;
        private const double FuzzyThreshold = 0.55;

        /// <summary>Public: normalize helper dùng chung cho mọi search surface (anti-drift).</summary>
        public static string NormalizeSearchText(string? s)
            => SearchTextNormalizer.Normalize(s);

        /// <summary>Similarity 0..1 = max(levenshtein ratio full-string, token Dice coefficient).</summary>
        public static double SearchSimilarity(string qNorm, string nameNorm)
            => SearchTextNormalizer.Similarity(qNorm, nameNorm);

        /// <summary>Levenshtein distance (DP, 2 rows) — strings ngắn nên đủ nhanh.</summary>
        public static int LevenshteinDistance(string a, string b)
            => SearchTextNormalizer.Levenshtein(a, b);
    }

    public record TenantStoreDto
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public string Address { get; init; } = string.Empty;
        public string Phone { get; init; } = string.Empty;
        public string Email { get; init; } = string.Empty;
        public double? Latitude { get; init; }
        public double? Longitude { get; init; }
        /// <summary>Distance from user location (km). Null if user location not shared or store has no coordinates.</summary>
        public double? DistanceKm { get; init; }
        /// <summary>Tenant Profile Page (2026-07-21): URL slug for /store/{slug}. Null if not set.</summary>
        public string? Slug { get; init; }
        public string? SocialLinksFb { get; init; }
        public string? SocialLinksTiktok { get; init; }
        public string? BrandStory { get; init; }
        public string? LogoUrl { get; init; }
        public ThemeType Theme { get; init; } = ThemeType.Classic;
        /// <summary>#93 — KhachLink style customization colors.</summary>
        public string? NavColor { get; init; }
        public string? HeaderColor { get; init; }
        public string? FooterColor { get; init; }

        /// <summary>Directory redirect: KhachLink instance CustomDomain for this tenant (if any).
        /// Null = tenant has no KhachLink instance → "Tìm hiểu" button hidden.
        /// Non-null = button redirects to https://{KhachLinkDomain}/store/{slug}</summary>
        public string? KhachLinkDomain { get; init; }

        /// <summary>Crawl-to-Onboard (2026-08-25, M3): True if tenant is Pending (crawled, not yet verified).
        /// KhachLink hides commerce UI + shows Pending banner + Claim button when true.
        /// SĐT section HIDDEN (Phone=null) per Luật 91/2025 Điều 16.</summary>
        public bool IsPending { get; init; }

        /// <summary>Crawl-to-Onboard (2026-08-25): URL to Claim form for Pending tenants.
        /// Null for Active tenants. Format: /store/{slug}/claim</summary>
        public string? ClaimUrl { get; init; }

        /// <summary>Storefront 2-ảnh (2026-11-24): hero banner image URL (đã resolve presigned/external). Null → fallback gradient.</summary>
        public string? StorefrontBannerUrl { get; init; }
        /// <summary>Storefront 2-ảnh: body backdrop image URL (đã resolve). Null → không render backdrop.</summary>
        public string? StorefrontBackdropUrl { get; init; }

        /// <summary>Storefront vertical (Phương án A, 2026-11-24): ngành nghề → preset labels trên /store/{slug}.
        /// General = default trung lập. KháchLink resolve labels phía client.</summary>
        public StorefrontVertical StorefrontVertical { get; init; } = StorefrontVertical.General;

        /// <summary>W3-1 (FR-V8): tenant bật AI Chat — Directory/portal hiện entry "Hỏi AI".
        /// Chỉ 2 bool public-safe; config khác không expose. Pending tenant → luôn false.</summary>
        public bool AiChatEnabled { get; init; }
        /// <summary>W3-1 (FR-V8): tenant bật voice call trong chat — entry "Gọi cửa hàng".</summary>
        public bool VoiceCallEnabled { get; init; }

        /// <summary>I4.5: tenant bật booking (BookingTenantConfig.IsEnabled) — chip "Đặt lịch".
        /// Pending tenant → luôn false.</summary>
        public bool HasBooking { get; init; }
        /// <summary>I4.5: tenant có offering active public — "dịch vụ đặt lịch" có catalog.</summary>
        public bool HasOfferings { get; init; }
    }

    /// <summary>I4.5: booking capability per tenant — batch lookup (BookingTenantConfig
    /// + AppointmentOffering trong Gateway PG, cross-tenant query được).</summary>
    public readonly record struct TenantBookingCapability(bool HasBooking, bool HasOfferings);

    /// <summary>I4.5: offering hit cross-tenant — chỉ tenant booking-enabled + public-visible.
    /// BookingLink resolve lazy phía concierge (per-hit decrypt token).</summary>
    public sealed record PublicOfferingHitDto(
        Guid OfferingId,
        Guid TenantId,
        string? TenantSlug,
        string TenantName,
        string DisplayName,
        decimal Price,
        int DurationMinutes);

    /// <summary>W3-1 (FR-V8): flagship feature flags per tenant — shared giữa TenantStore + Cooperatives + Catalog.
    /// 2026-12-01: += TakeawayEnabled (cờ "Đặt nhanh" trong My Stores — ẩn nút khi tenant chưa bật).</summary>
    public readonly record struct TenantFeatureFlags(bool AiChatEnabled, bool VoiceCallEnabled, bool TakeawayEnabled, bool LivestreamEnabled);

    /// <summary>
    /// Issue #166 comment (2026-08-27): Search response wrapper with results + suggested keywords.
    /// When MatchStrategy is "suggested"/"token"/"prefix", SuggestedKeywords contains distinct
    /// words from matched tenant names that are similar to the input keyword (for "Did you mean...?" UI).
    /// </summary>
    public record TenantSearchResultDto
    {
        public List<TenantStoreDto> Results { get; init; } = new();
        /// <summary>Suggested keywords extracted from tenant names when no direct match found.
        /// Empty list when matchStrategy is "all" or "contains" (direct match — no suggestions needed).</summary>
        public List<string> SuggestedKeywords { get; init; } = new();
        /// <summary>How results were matched: "all" (no keyword) | "contains" | "token" | "prefix" | "fuzzy" | "suggested".
        /// UI uses this to show "Không tìm thấy kết quả chính xác, gợi ý cho bạn:" message.</summary>
        public string MatchStrategy { get; init; } = "all";
        /// <summary>W3-2c (Pattern B): tên match tốt nhất khi strategy="fuzzy" và score chưa chắc —
        /// UI hiển thị chip "Ý bạn là: X?". Null khi match exact/contains hoặc không có gợi ý.</summary>
        public string? DidYouMean { get; init; }
    }
}
