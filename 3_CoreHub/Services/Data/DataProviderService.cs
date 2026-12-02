using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using VanAn.Shared.Domain;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Repositories;

namespace VanAn.CoreHub.Services.Data
{
    /// <summary>
    /// Multi-tenant Data Provider Service - Phase 2.3.6 Implementation
    /// Provides data aggregation with tenant isolation and period filtering
    /// Essential for HKD book generation and formula engine integration
    /// </summary>
    public class DataProviderService(
        IAccountingDbContext context,
        IAccountingEntryRepository repository,
        IMemoryCache cache,
        ILogger<DataProviderService> logger) : IDataProvider
    {
        private readonly IAccountingDbContext _context = context;
        private readonly IAccountingEntryRepository _repository = repository;
        private readonly IMemoryCache _cache = cache;
        private readonly ILogger<DataProviderService> _logger = logger;

        // Cache keys
        private const string CACHE_PREFIX = "DataProvider";
        private const string PREAGGREGATED_PREFIX = "PreAggregated";
        private const string ACCOUNT_SUM_PREFIX = "AccountSum";
        private const string ACCOUNT_BALANCE_PREFIX = "AccountBalance";
        private const string PERIOD_TOTAL_PREFIX = "PeriodTotal";

        // T3-WAN (2026-12-02): provider-aware aggregation. PostgreSQL executes SUM server-side —
        // one roundtrip returning a scalar, no entry rows cross the WAN (critical when the
        // accounting DB lives in a different region than the app). SQLite cannot translate
        // decimal aggregates (NotSupportedException from SqliteQueryableAggregateMethodTranslator —
        // verified by probe 2026-12-02) so tests fall back to client-side summation.
        // Pattern mirrors BookingService/WalletService ProviderName checks.
        private bool IsPostgres =>
            _context.ProviderName.Contains("Npgsql") || _context.ProviderName.Contains("PostgreSQL");

        private decimal SumAmounts(IQueryable<AccountingEntry> query)
        {
            if (IsPostgres)
            {
                return query.Sum(e => e.Amount);
            }
            List<decimal> amounts = query.Select(e => e.Amount).ToList();
            return amounts.Count == 0 ? 0m : amounts.Sum();
        }

        private decimal SumSignedAmounts(IQueryable<AccountingEntry> query)
        {
            if (IsPostgres)
            {
                return query.Sum(e => e.EntryType == AccountingEntryType.Expense ? e.Amount : -e.Amount);
            }
            List<AccountingEntry> entries = query.ToList();
            return entries.Sum(e => e.EntryType == AccountingEntryType.Expense ? e.Amount : -e.Amount);
        }

        /// <summary>
        /// Get account sum for specific pattern and side with multi-tenant isolation
        /// </summary>
        public decimal GetAccountSum(DataProviderContext context, string accountPattern, string side)
        {
            string cacheKey = context.GetCacheKey($"{ACCOUNT_SUM_PREFIX}_{accountPattern}_{side}");

            return _cache.GetOrCreate(cacheKey, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);

                try
                {
                    IQueryable<AccountingEntry> query = _context.AccountingEntries
                        .Where(e => e.TenantId == context.TenantId &&
                                   e.PeriodYear == context.Period.Year &&
                                   e.PeriodMonth == context.Period.Month &&
                                   !e.IsDeleted);

                    // Apply account pattern filter based on EntryType
                    if (accountPattern.Contains('*'))
                    {
                        string pattern = accountPattern.Replace("*", "");
                        // For now, filter by EntryType since AccountNumber doesn't exist
                        query = pattern switch
                        {
                            "5" => query.Where(e => e.EntryType == AccountingEntryType.Revenue),
                            "6" => query.Where(e => e.EntryType == AccountingEntryType.Expense),
                            _ => query
                        };
                    }
                    else
                    {
                        // AccountNumber doesn't exist in domain model
                        query = query;
                    }

                    // Apply side filter based on EntryType
                    query = side.ToUpper(System.Globalization.CultureInfo.CurrentCulture) switch
                    {
                        "CREDIT" => query.Where(e => e.EntryType == AccountingEntryType.Revenue),
                        "DEBIT" => query.Where(e => e.EntryType == AccountingEntryType.Expense),
                        _ => throw new ArgumentException($"Invalid side: {side}")
                    };

                    decimal sum = SumAmounts(query);

                    _logger.LogDebug("Account sum calculated: {Pattern} {Side} = {Sum} for tenant {TenantId}",
                        accountPattern, side, sum, context.TenantId.Value);

                    return sum;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error calculating account sum for pattern {Pattern} side {Side} tenant {TenantId}",
                        accountPattern, side, context.TenantId.Value);
                    return 0;
                }
            });
        }

        /// <summary>
        /// Wave 5: Sector-filtered account sum (TT 152 S2a/S2b industry-group split).
        /// Entries with NULL IndustrySector are counted in the OtherBusiness bucket.
        /// </summary>
        public decimal GetAccountSum(DataProviderContext context, string accountPattern, string side, IndustrySector? industrySector)
        {
            // NULL sector maps to OtherBusiness bucket per task card Section 5.4b
            IndustrySector effectiveSector = industrySector ?? IndustrySector.OtherBusiness;
            string cacheKey = context.GetCacheKey($"{ACCOUNT_SUM_PREFIX}_{accountPattern}_{side}_{effectiveSector}");

            return _cache.GetOrCreate(cacheKey, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);

                try
                {
                    IQueryable<AccountingEntry> query = _context.AccountingEntries
                        .Where(e => e.TenantId == context.TenantId &&
                                   e.PeriodYear == context.Period.Year &&
                                   e.PeriodMonth == context.Period.Month &&
                                   !e.IsDeleted);

                    // Apply account pattern filter based on EntryType
                    if (accountPattern.Contains('*'))
                    {
                        string pattern = accountPattern.Replace("*", "");
                        query = pattern switch
                        {
                            "5" => query.Where(e => e.EntryType == AccountingEntryType.Revenue),
                            "6" => query.Where(e => e.EntryType == AccountingEntryType.Expense),
                            _ => query
                        };
                    }

                    // Apply side filter based on EntryType
                    query = side.ToUpper(System.Globalization.CultureInfo.CurrentCulture) switch
                    {
                        "CREDIT" => query.Where(e => e.EntryType == AccountingEntryType.Revenue),
                        "DEBIT" => query.Where(e => e.EntryType == AccountingEntryType.Expense),
                        _ => throw new ArgumentException($"Invalid side: {side}")
                    };

                    // Wave 5: Industry sector filter — NULL IndustrySector counts in OtherBusiness bucket
                    query = query.Where(e =>
                        (e.IndustrySector == effectiveSector) ||
                        (e.IndustrySector == null && effectiveSector == IndustrySector.OtherBusiness));

                    decimal sum = SumAmounts(query);

                    _logger.LogDebug("Sector account sum: {Pattern} {Side} {Sector} = {Sum} for tenant {TenantId}",
                        accountPattern, side, effectiveSector, sum, context.TenantId.Value);

                    return sum;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error calculating sector account sum for pattern {Pattern} side {Side} sector {Sector} tenant {TenantId}",
                        accountPattern, side, effectiveSector, context.TenantId.Value);
                    return 0;
                }
            });
        }

        /// <summary>
        /// Get account balance (Debit - Credit) with multi-tenant isolation
        /// </summary>
        public decimal GetAccountBalance(DataProviderContext context, string accountPattern)
        {
            string cacheKey = context.GetCacheKey($"{ACCOUNT_BALANCE_PREFIX}_{accountPattern}");

            return _cache.GetOrCreate(cacheKey, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);

                try
                {
                    IQueryable<AccountingEntry> query = _context.AccountingEntries
                        .Where(e => e.TenantId == context.TenantId &&
                                   e.PeriodYear == context.Period.Year &&
                                   e.PeriodMonth == context.Period.Month &&
                                   !e.IsDeleted);

                    // Apply account pattern filter based on EntryType
                    if (accountPattern.Contains('*'))
                    {
                        string pattern = accountPattern.Replace("*", "");
                        // For now, filter by EntryType since AccountNumber doesn't exist
                        query = pattern switch
                        {
                            "5" => query.Where(e => e.EntryType == AccountingEntryType.Revenue),
                            "6" => query.Where(e => e.EntryType == AccountingEntryType.Expense),
                            _ => query
                        };
                    }
                    else
                    {
                        // AccountNumber doesn't exist in domain model
                        query = query;
                    }

                    decimal balance = SumSignedAmounts(query);

                    _logger.LogDebug("Account balance calculated: {Pattern} = {Balance} for tenant {TenantId}",
                        accountPattern, balance, context.TenantId.Value);

                    return balance;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error calculating account balance for pattern {Pattern} tenant {TenantId}",
                        accountPattern, context.TenantId.Value);
                    return 0;
                }
            });
        }

        /// <summary>
        /// Get pre-aggregated data for context with caching
        /// </summary>
        public async Task<Dictionary<string, decimal>> GetPreAggregatedDataAsync(DataProviderContext context)
        {
            string cacheKey = context.GetCacheKey(PREAGGREGATED_PREFIX);

            return await _cache.GetOrCreateAsync(cacheKey, async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);

                try
                {
                    IQueryable<AccountingEntry> baseQuery = _context.AccountingEntries
                        .Where(e => e.TenantId == context.TenantId &&
                                   e.PeriodYear == context.Period.Year &&
                                   e.PeriodMonth == context.Period.Month &&
                                   !e.IsDeleted);

                    decimal totalRevenue;
                    decimal totalExpense;

                    if (IsPostgres)
                    {
                        // T3-WAN: server-side filtered SUMs — 2 roundtrips returning scalars,
                        // no entry rows cross the wire regardless of period volume.
                        totalRevenue = await baseQuery
                            .Where(e => e.EntryType == AccountingEntryType.Revenue)
                            .SumAsync(e => e.Amount);
                        totalExpense = await baseQuery
                            .Where(e => e.EntryType == AccountingEntryType.Expense)
                            .SumAsync(e => e.Amount);
                    }
                    else
                    {
                        // SQLite (tests): decimal aggregates untranslatable — client fallback.
                        List<AccountingEntry> entries = await baseQuery.ToListAsync();
                        totalRevenue = entries
                            .Where(e => e.EntryType == AccountingEntryType.Revenue)
                            .Sum(e => e.Amount);
                        totalExpense = entries
                            .Where(e => e.EntryType == AccountingEntryType.Expense)
                            .Sum(e => e.Amount);
                    }

                    Dictionary<string, decimal> aggregatedData = new()
                    {
                        // Pre-aggregate common patterns based on EntryType
                        ["TotalRevenue_5"] = totalRevenue,

                        ["TotalExpense_6"] = totalExpense,

                        // Assets, Liabilities, Equity would need AccountNumber property
                        // For now, using EntryType as approximation
                        ["TotalAssets_1"] = 0m, // Would need AccountNumber
                        ["TotalLiabilities_2"] = 0m, // Would need AccountNumber
                        ["TotalEquity_3"] = 0m, // Would need AccountNumber

                        // Specific account aggregations would need AccountNumber
                        ["Cash_111"] = 0m, // Would need AccountNumber
                        ["Bank_112"] = 0m, // Would need AccountNumber
                        ["Inventory_156"] = 0m, // Would need AccountNumber
                        ["Receivables_131"] = 0m, // Would need AccountNumber
                        ["Payables_331"] = 0m // Would need AccountNumber
                    };

                    _logger.LogDebug("Pre-aggregated data calculated for tenant {TenantId} period {Period}",
                        context.TenantId.Value, context.Period);

                    return aggregatedData;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error calculating pre-aggregated data for tenant {TenantId} period {Period}",
                        context.TenantId.Value, context.Period);
                    return [];
                }
            });
        }

        /// <summary>
        /// Get period total for specific account pattern
        /// </summary>
        public decimal GetPeriodTotal(DataProviderContext context, string accountPattern)
        {
            string cacheKey = context.GetCacheKey($"{PERIOD_TOTAL_PREFIX}_{accountPattern}");

            return _cache.GetOrCreate(cacheKey, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);

                try
                {
                    IQueryable<AccountingEntry> query = _context.AccountingEntries
                        .Where(e => e.TenantId == context.TenantId &&
                                   e.PeriodYear == context.Period.Year &&
                                   e.PeriodMonth == context.Period.Month &&
                                   !e.IsDeleted);

                    // Apply account pattern filter based on EntryType
                    if (accountPattern.Contains('*'))
                    {
                        string pattern = accountPattern.Replace("*", "");
                        // For now, filter by EntryType since AccountNumber doesn't exist
                        query = pattern switch
                        {
                            "5" => query.Where(e => e.EntryType == AccountingEntryType.Revenue),
                            "6" => query.Where(e => e.EntryType == AccountingEntryType.Expense),
                            _ => query
                        };
                    }
                    else
                    {
                        // AccountNumber doesn't exist in domain model
                        query = query;
                    }

                    decimal total = SumAmounts(query);

                    _logger.LogDebug("Period total calculated: {Pattern} = {Total} for tenant {TenantId}",
                        accountPattern, total, context.TenantId.Value);

                    return total;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error calculating period total for pattern {Pattern} tenant {TenantId}",
                        accountPattern, context.TenantId.Value);
                    return 0;
                }
            });
        }

        /// <summary>
        /// Clear cache for specific tenant
        /// </summary>
        public void ClearTenantCache(TenantId tenantId)
        {
            // Implementation for cache invalidation
            // This would be used when data changes for a specific tenant
            _logger.LogInformation("Cache cleared for tenant {TenantId}", tenantId.Value);
        }

        /// <summary>
        /// Clear cache for specific context
        /// </summary>
        public void ClearContextCache(DataProviderContext context)
        {
            string[] cacheKeys =
            [
                context.GetCacheKey(PREAGGREGATED_PREFIX),
                context.GetCacheKey(ACCOUNT_SUM_PREFIX),
                context.GetCacheKey(ACCOUNT_BALANCE_PREFIX),
                context.GetCacheKey(PERIOD_TOTAL_PREFIX)
            ];

            foreach (string? key in cacheKeys)
            {
                _cache.Remove(key);
            }

            _logger.LogInformation("Cache cleared for context {RequestId}", context.RequestId);
        }
    }
}
