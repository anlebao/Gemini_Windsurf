using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.DocumentAggregate;

namespace VanAn.CoreHub.Services.Documents;

/// <summary>
/// B4: seed mẫu platform-default từ docs/legal/htx-pilot-kit (d3 skeleton + annex).
/// Idempotent theo (Code, Version, TenantId=Empty). Nội dung là BẢN DRAFT chờ luật sư
/// sign-off — footer "mẫu tham khảo" luôn in trên output (DoD).
/// </summary>
public static class DocumentTemplateSeed
{
    private const string Footer =
        "\n\n---\n\n*Mẫu tham khảo — Vạn An Cooperative OS. Đang chờ luật sư review; " +
        "không thay thế tư vấn pháp lý.*";

    private static string Schema(params (string key, string label, string? source)[] ps) =>
        System.Text.Json.JsonSerializer.Serialize(
            ps.Select(p => p.source is null
                ? (object)new { key = p.key, label = p.label, required = true }
                : new { key = p.key, label = p.label, required = true, source = p.source }).ToArray());

    public static IReadOnlyList<DocumentTemplate> Build() => new List<DocumentTemplate>
    {
        // ── Điều lệ skeleton (d3, rút gọn giữ nguyên P.1–17) ──
        new(TenantId.Empty, "dieu-le-htx", "Điều lệ HTX (khung chung)", DocumentKind.DieuLe,
            1, new DateTime(2026, 1, 1), HtxSector.Common, null,
            """
            # ĐIỀU LỆ HỢP TÁC XÃ [P.1]

            ## Chương I — Tên, mục tiêu, phạm vi
            - Tên HTX: **[P.1]**
            - Ngành nghề đăng ký: [P.2]
            - Địa chỉ trụ sở: [P.3]
            - Thời gian hoạt động: [P.4]

            ## Chương II — Thành viên
            - Thành viên **chính thức**: đủ điều kiện + góp vốn điều lệ; **liên kết**: không góp vốn hoặc không đủ điều kiện (không có quyền lợi pool patronage Đ86.3a).
            - Điều kiện kết nạp: [P.5]
            - Hình thức góp vốn: [P.6]
            - Mức vốn góp tối thiểu thành viên chính thức: [P.7]
            - Quyền/nghĩa vụ theo Điều 26–30 Luật HTX 2023; thành viên chính thức 1 người—1 phiếu.

            ## Chương III — Vốn điều lệ và góp vốn
            - Vốn điều lệ: **[P.8]**
            - Sổ vốn ghi nhận từng lần góp; giấy chứng nhận vốn góp in ra ký tay theo luật.

            ## Chương IV — Tổ chức quản trị
            - Đại hội thành viên thường niên + bất thường; quorum ≥50% thành viên chính thức (Đ59.7); thông qua >50% phiếu (Đ61.3).
            - Nhiệm kỳ: [P.9]. Chức danh: chủ tịch, kế toán trưởng, kiểm soát viên.

            ## Chương V — Tài chính, quỹ, phân phối
            - Quỹ phát triển SXKD (không chia): trích **[P.10]%** lãi ròng.
            - Trích từ giao dịch với người ngoài: tối thiểu 5% (sàn luật); điều lệ chọn [P.11]%.
            - Quỹ khác (dự phòng, phúc lợi): [P.12]
            - Pool patronage (mức độ sử dụng DV + sức lao động): **[P.13]%** phần còn lại (sàn luật 51%).
            - Tỷ trọng trong pool patronage: UsageWeight = [P.14] · LaborWeight = [P.15] (tổng = 1).
            - Pool vốn: phần còn lại, chia theo vốn góp; thành viên chính thức + liên kết góp vốn.
            - Chi trả: duyệt 4-eyes, phiếu chi, khấu trừ TNCN 10% khi chi cá nhân ≥2tr/lần (TT 111/2013).
            - Xử lý lỗ: quỹ dự phòng → quỹ ĐTPT (nếu cho phép) → hạ vốn/đóng thêm theo NQ ĐHĐT.

            ## Chương VI — Sổ sách, minh bạch
            - Kỳ kế toán năm; chứng từ gốc lưu ≥10 năm.
            - Công khai quỹ + phân phối cho thành viên: [P.16]

            ## Chương VII — Giải thể, sáp nhập, chia tách
            - Tài sản xử lý khi giải thể: [P.17]
            """ + Footer,
            Schema(
                ("P.1", "Tên HTX", "tenant.name"), ("P.2", "Ngành nghề đăng ký", null),
                ("P.3", "Địa chỉ", "tenant.address"), ("P.4", "Thời gian hoạt động", null),
                ("P.5", "Điều kiện kết nạp", null), ("P.6", "Hình thức góp vốn", null),
                ("P.7", "Vốn góp tối thiểu", null), ("P.8", "Vốn điều lệ", "htx.charterCapital"),
                ("P.9", "Nhiệm kỳ", "coop.activeTerm"), ("P.10", "Quỹ PT SXKD %", "resolution.fundAllocationPct"),
                ("P.11", "Trích ngoại %", "distConfig.fundMinPctExternal"), ("P.12", "Quỹ khác", "resolution.otherFundPct"),
                ("P.13", "Pool patronage %", "distConfig.patronagePoolMinPct"),
                ("P.14", "UsageWeight", "distConfig.usageWeight"), ("P.15", "LaborWeight", "distConfig.laborWeight"),
                ("P.16", "Công khai quỹ", "htx.publishFinancials"),
                ("P.17", "Xử lý tài sản giải thể", null)),

            LegalFormScope.Cooperative, true),

        // ── Annex TM–DV–CN ──
        new(TenantId.Empty, "dieu-le-htx-tmdv", "Phụ lục Điều lệ — TM·DV·CN", DocumentKind.DieuLe,
            1, new DateTime(2026, 1, 1), HtxSector.TradeService, "dieu-le-htx",
            """
            ### TM–DV–CN trên nền tảng
            - Góp vốn: tiền + sức lao động theo quy đổi.
            - Patronage base: mức độ sử dụng dịch vụ nền tảng (doanh số bán qua HTX, phí dịch vụ đóng).
            - Vai trò nền tảng: nền tảng = sản phẩm/dịch vụ chính của HTX.
            """ + Footer,
            "[]", LegalFormScope.Cooperative, true),

        // ── Annex Nông nghiệp + CN ──
        new(TenantId.Empty, "dieu-le-htx-nn", "Phụ lục Điều lệ — Nông nghiệp", DocumentKind.DieuLe,
            1, new DateTime(2026, 1, 1), HtxSector.Agriculture, "dieu-le-htx",
            """
            ### Nông nghiệp / chế biến nông sản
            - Góp vốn thêm hình thức: quyền sử dụng đất theo quy định.
            - Patronage base: nông sản giao + đầu vào sử dụng qua HTX.
            - Ưu đãi ngành: đất, tín dụng, VAT nông sản theo chính sách hiện hành.
            """ + Footer,
            "[]", LegalFormScope.Cooperative, true),

        // ── Annex TTCN sản xuất ──
        new(TenantId.Empty, "dieu-le-htx-ttcn", "Phụ lục Điều lệ — TTCN sản xuất", DocumentKind.DieuLe,
            1, new DateTime(2026, 1, 1), HtxSector.SmallIndustry, "dieu-le-htx",
            """
            ### Tiểu thủ công nghiệp / làng nghề
            - Góp vốn thêm hình thức: xưởng, thiết bị, tay nghề.
            - Patronage base: sản phẩm giao + gia công qua HTX.
            - Ưu đãi làng nghề theo chính sách hiện hành.
            """ + Footer,
            "[]", LegalFormScope.Cooperative, true),

        // ── Nghị quyết phân phối (nối CE-3.2) ──
        new(TenantId.Empty, "nghi-quyet-phan-phoi", "Nghị quyết ĐHĐT phê duyệt phân phối", DocumentKind.NghiQuyet,
            1, new DateTime(2026, 1, 1), HtxSector.Common, null,
            """
            # NGHỊ QUYẾT ĐẠI HỘI THÀNH VIÊN

            **Hợp tác xã [P.1]** — Kỳ phân phối: **[P.2]**

            Đại hội thành viên họp ngày [P.3] tại [P.4], quorum [P.5]% thành viên chính thức.

            **QUYẾT NGHỊ:**
            1. Lãi ròng kỳ: **[P.6] đồng**.
            2. Trích quỹ phát triển SXKD [P.10]% · trích ngoại [P.11]% · quỹ khác [P.12]%.
            3. Phần còn lại phân phối: pool patronage [P.13]% (UsageWeight [P.14] / LaborWeight [P.15]); pool vốn phần còn lại.
            4. Chi trả sau quyết toán, duyệt 4-eyes, khấu trừ TNCN theo TT 111/2013.
            """ + Footer,
            Schema(
                ("P.1", "Tên HTX", "tenant.name"), ("P.2", "Kỳ phân phối", "resolution.period"),
                ("P.3", "Ngày họp", null), ("P.4", "Địa điểm", "tenant.address"),
                ("P.5", "Quorum %", "resolution.quorumPct"), ("P.6", "Lãi ròng", "resolution.totalDistributable"),
                ("P.10", "Quỹ PT SXKD %", "resolution.fundAllocationPct"), ("P.11", "Trích ngoại %", "distConfig.fundMinPctExternal"),
                ("P.12", "Quỹ khác %", "resolution.otherFundPct"),
                ("P.13", "Pool patronage %", "distConfig.patronagePoolMinPct"),
                ("P.14", "UsageWeight", "distConfig.usageWeight"), ("P.15", "LaborWeight", "distConfig.laborWeight")),
            LegalFormScope.Cooperative, true),
    };

    /// <summary>Idempotent: thiếu (Code,Version,TenantId.Empty) nào seed nấy.
    /// DOCLIB-D1: backfill Scope + ParamSchemaJson (source keys) cho row đã tồn tại.</summary>
    public static async Task<int> EnsureSeededAsync(IVanAnDbContext db, CancellationToken ct = default)
    {
        var built = Build();
        var existing = await db.DocumentTemplates.IgnoreQueryFilters()
            .Where(t => t.IsPlatformDefault)
            .ToListAsync(ct);
        var missing = built
            .Where(t => !existing.Any(e => e.Code == t.Code && e.Version == t.Version))
            .ToList();
        db.DocumentTemplates.AddRange(missing);

        var touched = missing.Count;
        foreach (var tpl in existing)
        {
            var spec = built.FirstOrDefault(b => b.Code == tpl.Code && b.Version == tpl.Version);
            if (spec is null) continue;
            if (tpl.Scope != spec.Scope) { tpl.SetScope(spec.Scope); touched++; }
            if (tpl.ParamSchemaJson != spec.ParamSchemaJson) { tpl.SetParamSchema(spec.ParamSchemaJson); touched++; }
        }

        if (touched == 0) return 0;
        await db.SaveChangesAsync(ct);
        return touched;
    }
}
