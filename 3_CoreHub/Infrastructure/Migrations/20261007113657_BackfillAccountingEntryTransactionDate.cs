using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BackfillAccountingEntryTransactionDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // NHẬP LIỆU & SỔ SÁCH P1 (#3 — ngày nghiệp vụ): backfill data fix.
            // TransactionDate cột mới (AddAccountingEntryTransactionDate) gán default 01/01/0001
            // cho các rows tồn tại TRƯỚC khi tính năng ra mắt — ngày nghiệp vụ thật không còn lưu.
            // Gán TransactionDate = CreatedAt (thời điểm tạo là xấp xỉ duy nhất còn lại) để các
            // phiếu cũ vẫn hiển thị trong Lịch sử giao dịch / Số dư tài khoản sau khi chuyển sang
            // lọc TransactionDate (nếu không — các phiếu cũ biến mất khỏi báo cáo theo kỳ).
            // Schema-neutral (chỉ UPDATE) — không thêm/bớt cột.
            //
            // HOTFIX 2026-12-02 (so-cai-sign-aware): WHERE `< '0001-01-02'` thay `= '0001-01-01'`.
            // Root cause: Npgsql render DateTime.MinValue thành '-infinity' khi emit migration SQL —
            // default vật lý của cột là '-infinity' chứ không phải '0001-01-01', nên equality match
            // gốc là NO-OP trên production (evidence: 262 rows TransactionDate='-infinity' sót lại,
            // 65 JournalEntries kế thừa → phantom entries âm dư đầu kỳ mọi kỳ nhưng không bao giờ
            // hiện trong kỳ). `< '0001-01-02'` cover cả '-infinity' lẫn '0001-01-01'.
            // Lưu ý: production đã apply migration này → sửa chỉ có giá trị cho fresh DB/dev;
            // data prod được repair thủ công qua scripts/accounting/repair-infinity-entrydate.sql.
            _ = migrationBuilder.Sql(
                "UPDATE \"AccountingEntries\" SET \"TransactionDate\" = \"CreatedAt\" WHERE \"TransactionDate\" < '0001-01-02 00:00:00';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Không thể hoàn tác an toàn (mất dữ liệu gốc) — no-op.
        }
    }
}
