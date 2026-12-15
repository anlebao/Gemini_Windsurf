using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SeedPriorityConsentPurposes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var tenantId = new Guid("00000000-0000-0000-0000-00000000c1e1"); // PlatformIds.PlatformTenant
            var effectiveFrom = new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc);
            var auditStamp = effectiveFrom;

            migrationBuilder.InsertData(
                table: "ConsentPurposes",
                columns: new[]
                {
                    "Id", "Purpose", "Version", "TitleVi", "DescriptionVi", "LegalBasis",
                    "IsSensitive", "IsRequiredForPriority", "IsActive",
                    "EffectiveFrom", "EffectiveTo", "TenantId",
                    "CreatedAt", "UpdatedAt", "CreatedBy", "UpdatedBy", "IsDeleted"
                },
                values: new object[,]
                {
                    {
                        new Guid("00000000-0000-0000-0000-00000000c101"), 1, 1,
                        "Xử lý danh tính để vận hành Priority",
                        "Vạn An xử lý thông tin danh tính cơ bản (họ tên, mã khách hàng) để vận hành chương trình Priority, xác thực quyền lợi và đối soát giao dịch.",
                        "Thực hiện hợp đồng/chương trình thành viên Priority",
                        false, true, true,
                        effectiveFrom, null, tenantId,
                        auditStamp, auditStamp, "system-seed", null, false
                    },
                    {
                        new Guid("00000000-0000-0000-0000-00000000c102"), 2, 1,
                        "Ghi nhận hiện diện/check-in tại cửa hàng",
                        "Ghi nhận thời điểm và địa điểm check-in của bạn tại cửa hàng để áp dụng quyền lợi Priority và tích lũy lượt ghé thăm.",
                        "Sự đồng ý của chủ thể dữ liệu",
                        true, true, true,
                        effectiveFrom, null, tenantId,
                        auditStamp, auditStamp, "system-seed", null, false
                    },
                    {
                        new Guid("00000000-0000-0000-0000-00000000c103"), 3, 1,
                        "Chia sẻ hồ sơ cơ bản với cửa hàng được cho phép",
                        "Chia sẻ hồ sơ cơ bản (họ tên, hạng thành viên) với các cửa hàng trong mạng lưới Priority mà bạn cho phép.",
                        "Sự đồng ý của chủ thể dữ liệu",
                        false, true, true,
                        effectiveFrom, null, tenantId,
                        auditStamp, auditStamp, "system-seed", null, false
                    },
                    {
                        new Guid("00000000-0000-0000-0000-00000000c104"), 4, 1,
                        "Chia sẻ sở thích/ghi chú cá nhân để phục vụ tốt hơn",
                        "Chia sẻ sở thích, dị ứng và ghi chú cá nhân với cửa hàng để phục vụ bạn phù hợp hơn. Bạn có thể từ chối mà vẫn dùng Priority.",
                        "Sự đồng ý của chủ thể dữ liệu",
                        true, false, true,
                        effectiveFrom, null, tenantId,
                        auditStamp, auditStamp, "system-seed", null, false
                    },
                    {
                        new Guid("00000000-0000-0000-0000-00000000c105"), 5, 1,
                        "Chia sẻ chứng nhận/hồ sơ năng lực khi bạn cho phép",
                        "Chia sẻ chứng nhận, hồ sơ năng lực hoặc giấy tờ chuyên môn với bên thứ ba chỉ khi bạn chủ động cho phép từng lần.",
                        "Sự đồng ý của chủ thể dữ liệu",
                        true, false, true,
                        effectiveFrom, null, tenantId,
                        auditStamp, auditStamp, "system-seed", null, false
                    },
                    {
                        new Guid("00000000-0000-0000-0000-00000000c106"), 6, 1,
                        "Cá nhân hóa trải nghiệm Priority",
                        "Dùng lịch sử tương tác để gợi ý sản phẩm, ưu đãi và nội dung phù hợp với bạn trong ứng dụng.",
                        "Lợi ích hợp pháp của bên kiểm soát dữ liệu",
                        false, false, true,
                        effectiveFrom, null, tenantId,
                        auditStamp, auditStamp, "system-seed", null, false
                    },
                    {
                        new Guid("00000000-0000-0000-0000-00000000c107"), 7, 1,
                        "Chủ động liên hệ khi có yêu cầu/ưu đãi phù hợp",
                        "Cho phép Vạn An chủ động liên hệ (tin nhắn, thông báo) khi có yêu cầu dịch vụ hoặc ưu đãi phù hợp với bạn.",
                        "Sự đồng ý của chủ thể dữ liệu",
                        false, false, true,
                        effectiveFrom, null, tenantId,
                        auditStamp, auditStamp, "system-seed", null, false
                    },
                    {
                        new Guid("00000000-0000-0000-0000-00000000c108"), 8, 1,
                        "Nhận nội dung marketing/ưu đãi",
                        "Nhận nội dung quảng bá, ưu đãi và chương trình khuyến mãi từ Vạn An và đối tác Priority. Tùy chọn hoàn toàn.",
                        "Sự đồng ý của chủ thể dữ liệu",
                        false, false, true,
                        effectiveFrom, null, tenantId,
                        auditStamp, auditStamp, "system-seed", null, false
                    },
                    {
                        new Guid("00000000-0000-0000-0000-00000000c109"), 9, 1,
                        "Ghi âm/ghi hình trong một số tương tác dịch vụ",
                        "Một số tương tác dịch vụ có thể được ghi âm/ghi hình để đảm bảo chất lượng và giải quyết tranh chấp, chỉ khi được thông báo trước.",
                        "Sự đồng ý của chủ thể dữ liệu",
                        true, false, true,
                        effectiveFrom, null, tenantId,
                        auditStamp, auditStamp, "system-seed", null, false
                    }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            for (var i = 101; i <= 109; i++)
            {
                migrationBuilder.DeleteData(
                    table: "ConsentPurposes",
                    keyColumn: "Id",
                    keyValue: new Guid($"00000000-0000-0000-0000-00000000c{i}"));
            }
        }
    }
}
