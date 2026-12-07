using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.ShopERP.Infrastructure;

namespace VanAn.ShopERP.Services;

/// <summary>
/// PA-10 (FR-9): cấp số biên lai local "RC-&lt;cellcode&gt;-&lt;seq&gt;" trên cell.
/// Chỉ hoạt động khi config Cell:Code được set (cell deploy qua docker-compose.cell.yml);
/// standalone/central ShopERP → no-op, giữ nguyên hành vi cũ.
///
/// Gap-free: CellReceiptSequence row được stage trên CÙNG scoped ShopERPDbContext với
/// OrderRepository (IVanAnDbContext → ShopERPDbContext) → SaveChanges của caller commit
/// order-paid + seq-consumed trong 1 transaction. Order rollback → seq không tăng.
/// </summary>
public sealed class LocalReceiptNumberService : ILocalReceiptNumberService
{
    private readonly ShopERPDbContext _db;
    private readonly ILogger<LocalReceiptNumberService> _logger;

    public LocalReceiptNumberService(ShopERPDbContext db, IConfiguration configuration, ILogger<LocalReceiptNumberService> logger)
    {
        _db = db;
        _logger = logger;
        CellCode = configuration["Cell:Code"];
        if (string.IsNullOrWhiteSpace(CellCode)) CellCode = null;
    }

    /// <inheritdoc />
    public string? CellCode { get; }

    /// <inheritdoc />
    public async Task<string?> StageReceiptNumberAsync(Order order, CancellationToken cancellationToken = default)
    {
        if (order.LocalReceiptNumber != null)
        {
            return order.LocalReceiptNumber;
        }

        if (CellCode == null)
        {
            return null;
        }

        CellReceiptSequence? seq = await _db.CellReceiptSequences
            .FirstOrDefaultAsync(s => s.CellCode == CellCode, cancellationToken);
        if (seq == null)
        {
            seq = new CellReceiptSequence { CellCode = CellCode, NextValue = 1 };
            _ = _db.CellReceiptSequences.Add(seq);
        }

        string number = $"RC-{CellCode}-{seq.NextValue:D6}";
        seq.NextValue++;
        order.AssignLocalReceiptNumber(number);

        _logger.LogInformation("LocalReceiptNumberService: staged {ReceiptNumber} for order {OrderId}", number, order.Id);
        return number;
    }
}
