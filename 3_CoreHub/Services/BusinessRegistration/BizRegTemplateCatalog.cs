using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.DocumentAggregate;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Services.BusinessRegistration;

/// <summary>
/// BR-3: catalog mẫu ĐKDN/HKD/HTX (NĐ 168/2025 + TT 68/2025 + Luật HTX 2023/NĐ 295/2026).
/// BodyMarkdown là DRAFT soạn tham khảo — MỌI mẫu flag pendingLegalReview và in watermark
/// "CHƯA REVIEW PHÁP CHẾ" cho tới khi Legal Reviewer duyệt (SRS §3.4, stop rule BR-3, [G2]).
/// ParamSchemaJson: key = [P.N] positional (TemplateParamFiller), label = tên param ngữ nghĩa
/// mà IRegistrationProcedureStrategy.BuildTemplateParams cung cấp — DossierPackService map
/// label→P.N, KHÔNG đổi domain filler.
/// </summary>
public static class BizRegTemplateCatalog
{
    public sealed record Spec(
        LegalFormScope Scope, string Code, string Name, DocumentKind Kind,
        string BodyMarkdown, string ParamSchemaJson, bool PendingLegalReview = true);

    private const string Draft = "> **DRAFT — CHƯA REVIEW PHÁP CHẾ** — bản tham khảo tự động sinh, kiểm tra lại trước khi nộp.\n";

    private static string Schema(params (string key, string label, bool required)[] ps)
        => System.Text.Json.JsonSerializer.Serialize(
            ps.Select(p => new { key = p.key, label = p.label, required = p.required }));

    public static readonly IReadOnlyList<Spec> All = new[]
    {
        // ── ĐKDN chung ─────────────────────────────────────────────────────
        new Spec(LegalFormScope.TnhhOneMember | LegalFormScope.TnhhMultiMember | LegalFormScope.JointStock | LegalFormScope.PrivateEnterprise, "DKDN_GIAYDENNGHI", "GIẤY ĐỀ NGHỊ ĐĂNG KÝ DOANH NGHIỆP (Phụ lục I-1 NĐ 168/2025)",
            DocumentKind.GiayDeNghiDangKy,
            Draft + """
            # GIẤY ĐỀ NGHỊ ĐĂNG KÝ DOANH NGHIỆP

            **Kính gửi:** Phòng Đăng ký kinh doanh — Sở Tài chính

            ## 1. Tên doanh nghiệp
            - Tên doanh nghiệp viết bằng tiếng Việt: [P.1]
            - Phương án dự phòng: [P.2] / [P.3]

            ## 2. Địa chỉ trụ sở chính
            [P.4]

            ## 3. Ngành, nghề kinh doanh
            [P.5]

            ## 4. Vốn điều lệ
            [P.6] đồng

            ## 5. Người đại diện theo pháp luật
            Họ và tên: [P.7]

            ## 6. Thông tin liên hệ
            - Điện thoại: [P.8]
            - Email: [P.9]

            ---
            [P.10], người đại diện theo pháp luật ký tên, đóng dấu (nếu có).
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "ten_phuong_an_2", false),
                ("P.3", "ten_phuong_an_3", false), ("P.4", "tru_so", true),
                ("P.5", "nganh_nghe_ds", true), ("P.6", "von_dieu_le", true),
                ("P.7", "dai_dien_phap_luat", true), ("P.8", "sdt_lien_he", false),
                ("P.9", "email_lien_he", false), ("P.10", "ngay_thang", true))),

        new Spec(LegalFormScope.TnhhOneMember, "DKDN_DIEULE_TNHH1", "ĐIỀU LỆ CÔNG TY TNHH MỘT THÀNH VIÊN",
            DocumentKind.DieuLe,
            Draft + """
            # ĐIỀU LỆ — CÔNG TY TNHH MỘT THÀNH VIÊN [P.1]

            ## Điều 1. Tên, trụ sở, vốn
            - Tên công ty: [P.1] · Trụ sở: [P.2] · Vốn điều lệ: [P.3] đồng

            ## Điều 2. Ngành nghề kinh doanh
            [P.4]

            ## Điều 3. Chủ sở hữu công ty
            [P.5]

            ## Điều 4. Người đại diện theo pháp luật
            [P.6] là người đại diện theo pháp luật, là chủ sở hữu hoặc người được chủ sở hữu ủy quyền.

            ## Điều 5. Điều khoản thi hành
            Điều lệ gồm các điều khoản theo Luật Doanh nghiệp 2020 và NĐ 168/2025. Có hiệu lực kể từ ngày ký.
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "tru_so", true),
                ("P.3", "von_dieu_le", true), ("P.4", "nganh_nghe_ds", true),
                ("P.5", "ds_cshl_table", false), ("P.6", "dai_dien_phap_luat", true))),

        new Spec(LegalFormScope.TnhhMultiMember, "DKDN_DIEULE_TNHH2", "ĐIỀU LỆ CÔNG TY TNHH HAI THÀNH VIÊN TRỞ LÊN",
            DocumentKind.DieuLe,
            Draft + """
            # ĐIỀU LỆ — CÔNG TY TNHH [P.1]

            ## Điều 1. Tên, trụ sở, vốn điều lệ
            - Tên công ty: [P.1] · Trụ sở: [P.2] · Vốn điều lệ: [P.3] đồng

            ## Điều 2. Ngành nghề kinh doanh
            [P.4]

            ## Điều 3. Danh sách thành viên góp vốn
            [P.5]

            ## Điều 4. Tổ chức quản lý
            Hội đồng thành viên; [P.6] là đại diện pháp luật.

            ## Điều 5. Chuyển nhượng vốn góp, giải thể
            Theo Luật Doanh nghiệp 2020 (Đ.52–53) và NĐ 168/2025.
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "tru_so", true),
                ("P.3", "von_dieu_le", true), ("P.4", "nganh_nghe_ds", true),
                ("P.5", "ds_thanh_vien_table", true), ("P.6", "dai_dien_phap_luat", true))),

        new Spec(LegalFormScope.JointStock, "DKDN_DIEULE_CP", "ĐIỀU LỆ CÔNG TY CỔ PHẦN",
            DocumentKind.DieuLe,
            Draft + """
            # ĐIỀU LỆ — CÔNG TY CỔ PHẦN [P.1]

            ## Điều 1. Tên, trụ sở, vốn điều lệ
            - Tên công ty: [P.1] · Trụ sở: [P.2] · Vốn điều lệ: [P.3] đồng (chia thành cổ phần mệnh giá ngang nhau)

            ## Điều 2. Ngành nghề kinh doanh
            [P.4]

            ## Điều 3. Cổ đông sáng lập
            [P.5]

            ## Điều 4. Cơ cấu tổ chức
            ĐHĐCĐ — HĐQT — Ban kiểm soát (nếu có); [P.6] là đại diện pháp luật.
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "tru_so", true),
                ("P.3", "von_dieu_le", true), ("P.4", "nganh_nghe_ds", true),
                ("P.5", "ds_codong_table", true), ("P.6", "dai_dien_phap_luat", true))),

        new Spec(LegalFormScope.PrivateEnterprise, "DKDN_DIEULE_DNTN", "QUY ĐỊNH TỔ CHỨC DOANH NGHIỆP TƯ NHÂN",
            DocumentKind.DieuLe,
            Draft + """
            # QUY ĐỊNH TỔ CHỨC — DOANH NGHIỆP TƯ NHÂN [P.1]

            - Tên doanh nghiệp: [P.1] · Địa chỉ: [P.2] · Vốn đầu tư của chủ DN: [P.3] đồng

            ## Ngành nghề
            [P.4]

            ## Chủ doanh nghiệp
            [P.5] chịu trách nhiệm bằng toàn bộ tài sản về hoạt động của doanh nghiệp (Luật DN 2020, Đ.188).
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "tru_so", true),
                ("P.3", "von_dieu_le", true), ("P.4", "nganh_nghe_ds", true),
                ("P.5", "dai_dien_phap_luat", true))),

        new Spec(LegalFormScope.TnhhMultiMember, "DKDN_DS_THANHVIEN", "DANH SÁCH THÀNH VIÊN CÔNG TY (Phụ lục I-2)",
            DocumentKind.DanhSachChuThe,
            Draft + """
            # DANH SÁCH THÀNH VIÊN — [P.1]

            [P.2]

            ---
            [P.3], đại diện pháp luật ký xác nhận.
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "ds_thanh_vien_table", true),
                ("P.3", "ngay_thang", true))),

        new Spec(LegalFormScope.JointStock, "DKDN_DS_CODONG", "DANH SÁCH CỔ ĐÔNG SÁNG LẬP (Phụ lục I-7)",
            DocumentKind.DanhSachChuThe,
            Draft + """
            # DANH SÁCH CỔ ĐÔNG SÁNG LẬP — [P.1]

            [P.2]

            ---
            [P.3], đại diện pháp luật ký xác nhận.
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "ds_codong_table", true),
                ("P.3", "ngay_thang", true))),

        new Spec(LegalFormScope.TnhhOneMember | LegalFormScope.TnhhMultiMember | LegalFormScope.JointStock | LegalFormScope.PrivateEnterprise, "DKDN_DS_CSHL", "DANH SÁCH CHỦ SỞ HỮU CÓ LỢI (Phụ lục I-11 — NĐ 168/2025 Đ.17)",
            DocumentKind.DanhSachChuThe,
            Draft + """
            # DANH SÁCH CHỦ SỞ HỮU CÓ LỢI — [P.1]

            Khai báo: [P.2]

            [P.3]

            ---
            [P.4], đại diện pháp luật ký xác nhận.
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "khai_bao_cshl", true),
                ("P.3", "ds_cshl_table", false), ("P.4", "ngay_thang", true))),

        new Spec(LegalFormScope.TnhhOneMember | LegalFormScope.TnhhMultiMember | LegalFormScope.JointStock | LegalFormScope.PrivateEnterprise, "DKDN_UYQUYEN", "GIẤY ỦY QUYỀN NỘP HỒ SƠ ĐKDN (Phụ lục I-3)",
            DocumentKind.GiayUyQuyen,
            Draft + """
            # GIẤY ỦY QUYỀN

            Tôi là: [P.1] — đại diện pháp luật / chủ sở hữu của [P.2].

            **Ủy quyền cho:** [P.3 — họ tên, CCCD, địa chỉ người được ủy quyền]

            **Nội dung:** [P.4]

            Người được ủy quyền chịu trách nhiệm trước pháp luật về hồ sơ nộp. Giấy ủy quyền có hiệu lực kể từ ngày ký.

            ---
            [P.5]
            """,
            Schema(("P.1", "dai_dien_phap_luat", true), ("P.2", "ten_doanh_nghiep", true),
                ("P.3", "nguoi_uy_quyen", false), ("P.4", "noi_dung_uy_quyen", true),
                ("P.5", "ngay_thang", true))),

        // ── Thay đổi ĐKDN (BR-6 dùng — seed sẵn) ────────────────────────────
        new Spec(LegalFormScope.All, "TBDK_THAYDOI", "THÔNG BÁO THAY ĐỔI NỘI DUNG ĐĂNG KÝ DOANH NGHIỆP",
            DocumentKind.ThongBaoThayDoi,
            Draft + """
            # THÔNG BÁO THAY ĐỔI NỘI DUNG ĐĂNG KÝ DOANH NGHIỆP

            **Kính gửi:** Phòng Đăng ký kinh doanh — Sở Tài chính

            - Tên doanh nghiệp: [P.1]
            - Mã số doanh nghiệp: [P.2]

            ## Nội dung thay đổi
            [P.3]

            ---
            [P.4], đại diện pháp luật ký tên.
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "ma_so_doanh_nghiep", false),
                ("P.3", "noi_dung_thay_doi", false), ("P.4", "ngay_thang", true))),

        new Spec(LegalFormScope.TnhhMultiMember, "TBDK_BIENBAN_HDT", "BIÊN BẢN HỌP HỘI ĐỒNG THÀNH VIÊN (TNHH2)",
            DocumentKind.BienBan,
            Draft + """
            # BIÊN BẢN HỌP HỘI ĐỒNG THÀNH VIÊN — [P.1]

            [P.2]

            ## Quyết định
            [P.3 — nội dung thay đổi được biểu quyết]

            ---
            [P.4]
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "ds_thanh_vien_table", true),
                ("P.3", "noi_dung_thay_doi", false), ("P.4", "ngay_thang", true))),

        new Spec(LegalFormScope.JointStock, "TBDK_BIENBAN_DHDCD", "BIÊN BẢN HỌP ĐẠI HỘI ĐỒNG CỔ ĐÔNG (CTCP)",
            DocumentKind.BienBan,
            Draft + """
            # BIÊN BẢN HỌP ĐẠI HỘI ĐỒNG CỔ ĐÔNG — [P.1]

            [P.2]

            ## Quyết định
            [P.3 — nội dung thay đổi được biểu quyết]

            ---
            [P.4]
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "ds_codong_table", true),
                ("P.3", "noi_dung_thay_doi", false), ("P.4", "ngay_thang", true))),

        new Spec(LegalFormScope.TnhhOneMember | LegalFormScope.PrivateEnterprise, "TBDK_QUYETDINH_CSH", "QUYẾT ĐỊNH CỦA CHỦ SỞ HỮU (TNHH1/DNTN)",
            DocumentKind.BienBan,
            Draft + """
            # QUYẾT ĐỊNH — [P.1]
            **(V/v thay đổi nội dung đăng ký doanh nghiệp)**

            CHỦ SỞ HỮU CÔNG TY: [P.2]

            ## Quyết định
            [P.3 — nội dung thay đổi được quyết định]

            ---
            [P.4]
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "dai_dien_phap_luat", true),
                ("P.3", "noi_dung_thay_doi", false), ("P.4", "ngay_thang", true))),

        new Spec(LegalFormScope.Cooperative, "TBDK_BIENBAN_HTX", "BIÊN BẢN HỌP THÀNH VIÊN HỢP TÁC XÃ",
            DocumentKind.BienBan,
            Draft + """
            # BIÊN BẢN HỌP THÀNH VIÊN — [P.1]

            [P.2]

            ## Quyết định
            [P.3 — nội dung thay đổi được biểu quyết]

            ---
            [P.4]
            """,
            Schema(("P.1", "ten_hop_tac_xa", true), ("P.2", "ds_thanh_vien_htx_table", true),
                ("P.3", "noi_dung_thay_doi", false), ("P.4", "ngay_thang", true))),

        // ── Hộ kinh doanh (TT 68/2025) ─────────────────────────────────────
        new Spec(LegalFormScope.HouseholdBusiness, "HKD_GIAYDENNGHI", "GIẤY ĐỀ NGHỊ ĐĂNG KÝ HỘ KINH DOANH (Mẫu 01 TT 68/2025)",
            DocumentKind.GiayDeNghiDangKy,
            Draft + """
            # GIẤY ĐỀ NGHỊ ĐĂNG KÝ HỘ KINH DOANH

            **Kính gửi:** Ủy ban nhân dân cấp xã nơi đặt địa điểm kinh doanh

            - Tên hộ kinh doanh: [P.1]
            - Địa điểm kinh doanh: [P.2]

            ## Ngành, nghề kinh doanh
            [P.3]

            ## Chủ hộ kinh doanh
            [P.4] — điện thoại: [P.5]

            Kèm theo: văn bản về quyền sử dụng địa điểm kinh doanh; biên bản họp thành viên hộ gia đình (nếu HKD do thành viên hộ GĐ đăng ký).

            ---
            [P.6], chủ hộ ký tên.
            """,
            Schema(("P.1", "ten_ho_kinh_doanh", true), ("P.2", "dia_diem_kinh_doanh", true),
                ("P.3", "nganh_nghe_ds", true), ("P.4", "chu_ho", true),
                ("P.5", "sdt_lien_he", false), ("P.6", "ngay_thang", true))),

        new Spec(LegalFormScope.HouseholdBusiness, "HKD_BIENBAN_HOGIADINH", "BIÊN BẢN HỌP THÀNH VIÊN HỘ GIA ĐÌNH",
            DocumentKind.BienBan,
            Draft + """
            # BIÊN BẢN HỌP THÀNH VIÊN HỘ GIA ĐÌNH

            **Nội dung:** Thống nhất thành lập hộ kinh doanh "[P.1]" và cử chủ hộ.

            ## Thành viên hộ gia đình tham dự
            [P.2]

            ## Quyết định
            Các thành viên nhất trí đăng ký hộ kinh doanh và cử chủ hộ đại diện.

            ---
            [P.3], các thành viên cùng ký.
            """,
            Schema(("P.1", "ten_ho_kinh_doanh", true), ("P.2", "thanh_vien_ho_table", true),
                ("P.3", "ngay_thang", true))),

        new Spec(LegalFormScope.HouseholdBusiness, "HKD_UYQUYEN_CHUHO", "VĂN BẢN CỬ/ỦY QUYỀN CHỦ HỘ",
            DocumentKind.GiayUyQuyen,
            Draft + """
            # VĂN BẢN CỬ CHỦ HỘ / ỦY QUYỀN

            Các thành viên hộ gia đình nhất trí cử **[P.1]** làm chủ hộ kinh doanh "[P.2]".

            Trường hợp ủy quyền nộp hồ sơ cho người khác: [P.3 — họ tên, CCCD người được ủy quyền]

            ---
            [P.4]
            """,
            Schema(("P.1", "chu_ho", true), ("P.2", "ten_ho_kinh_doanh", true),
                ("P.3", "nguoi_uy_quyen", false), ("P.4", "ngay_thang", true))),

        // ── Hợp tác xã (Luật HTX 2023 + NĐ 295/2026) — [G10] pending legal ──
        new Spec(LegalFormScope.Cooperative, "HTX_GIAYDENNGHI", "GIẤY ĐỀ NGHỊ ĐĂNG KÝ HỢP TÁC XÃ (NĐ 295/2026)",
            DocumentKind.GiayDeNghiDangKy,
            Draft + """
            # GIẤY ĐỀ NGHỊ ĐĂNG KÝ THÀNH LẬP HỢP TÁC XÃ

            **Kính gửi:** Phòng Đăng ký kinh doanh — Sở Tài chính

            - Tên hợp tác xã: [P.1] · Trụ sở: [P.2]
            - Số thành viên thành lập: [P.3]

            ## Lĩnh vực hoạt động
            [P.4]

            ## Người đại diện theo pháp luật
            [P.5]

            Kèm theo: điều lệ HTX · danh sách thành viên · biên bản họp thành lập · chương trình dự kiến hoạt động.

            ---
            [P.6], người đại diện ký tên.
            """,
            Schema(("P.1", "ten_hop_tac_xa", true), ("P.2", "tru_so", true),
                ("P.3", "so_thanh_vien", true), ("P.4", "nganh_nghe_ds", true),
                ("P.5", "dai_dien_phap_luat", true), ("P.6", "ngay_thang", true))),

        new Spec(LegalFormScope.Cooperative, "HTX_DIEULE", "ĐIỀU LỆ HỢP TÁC XÃ",
            DocumentKind.DieuLe,
            Draft + """
            # ĐIỀU LỆ — HỢP TÁC XÃ [P.1]

            ## Điều 1. Tên, trụ sở
            [P.1] — [P.2]

            ## Điều 2. Mục tiêu, lĩnh vực hoạt động
            [P.3]

            ## Điều 3. Thành viên
            Thành viên tối thiểu 05 người (khoản 7 Điều 4 Luật HTX 17/2023/QH15). Danh sách thành viên thành lập kèm theo:
            [P.4]

            ## Điều 4. Tổ chức quản trị
            Đại hội thành viên — Hội đồng quản trị — Ban kiểm soát/Giám đốc.
            """,
            Schema(("P.1", "ten_hop_tac_xa", true), ("P.2", "tru_so", true),
                ("P.3", "nganh_nghe_ds", true), ("P.4", "ds_thanh_vien_htx_table", true))),

        new Spec(LegalFormScope.Cooperative, "HTX_DS_THANHVIEN", "DANH SÁCH THÀNH VIÊN THÀNH LẬP HTX",
            DocumentKind.DanhSachChuThe,
            Draft + """
            # DANH SÁCH THÀNH VIÊN THÀNH LẬP — HTX [P.1]

            [P.2]

            ---
            [P.3]
            """,
            Schema(("P.1", "ten_hop_tac_xa", true), ("P.2", "ds_thanh_vien_htx_table", true),
                ("P.3", "ngay_thang", true))),

        new Spec(LegalFormScope.Cooperative, "HTX_BIENBAN_THANHLAP", "BIÊN BẢN HỌP THÀNH LẬP HỢP TÁC XÃ",
            DocumentKind.BienBan,
            Draft + """
            # BIÊN BẢN HỌP THÀNH LẬP — HTX [P.1]

            ## Thành phần tham dự
            [P.2]

            ## Nội dung biểu quyết
            - Thống nhất thành lập HTX "[P.1]"
            - Thông qua điều lệ HTX · Bầu HĐQT, Ban kiểm soát · Cử [P.3] làm đại diện pháp luật

            ---
            [P.4]
            """,
            Schema(("P.1", "ten_hop_tac_xa", true), ("P.2", "ds_thanh_vien_htx_table", true),
                ("P.3", "dai_dien_phap_luat", true), ("P.4", "ngay_thang", true))),

        new Spec(LegalFormScope.Cooperative, "HTX_CHUONGTRINH_HD", "CHƯƠNG TRÌNH DỰ KIẾN HOẠT ĐỘNG HTX",
            DocumentKind.ChuongTrinhHoatDong,
            Draft + """
            # CHƯƠNG TRÌNH DỰ KIẾN HOẠT ĐỘNG — HTX [P.1]

            - Số thành viên: [P.2]
            - Lĩnh vực chính: [P.3]

            ## Kế hoạch 3 năm đầu
            [P.4 — sản phẩm/dịch vụ, thị trường, doanh thu dự kiến, phân phối lợi ích thành viên]
            """,
            Schema(("P.1", "ten_hop_tac_xa", true), ("P.2", "so_thanh_vien", true),
                ("P.3", "nganh_nghe_ds", true), ("P.4", "chuong_trinh_hd", false))),

        // ── Nội bộ ─────────────────────────────────────────────────────────
        new Spec(LegalFormScope.All, "HD_NOP", "HƯỚNG DẪN NỘP HỒ SƠ (tài liệu nội bộ đội dịch vụ)",
            DocumentKind.HuongDanNop,
            Draft + """
            # CHECKLIST NỘP HỒ SƠ — TÀI LIỆU NỘI BỘ

            > Hướng dẫn chi tiết sinh động theo case qua `BuildSubmissionGuide` — file này là khung in chung.

            ## Trước khi nộp
            - [ ] Kiểm tra đủ giấy tờ định danh (CCCD/CMND bản sao công chứng)
            - [ ] Đối chiếu tên/địa chỉ/ngành nghề trên bộ mẫu với hồ sơ gốc
            - [ ] Người nộp có VNeID mức 2 (nộp online) hoặc giấy ủy quyền (nộp hộ)

            ## Sau khi nộp
            - [ ] Lưu mã hồ sơ vào `PortalDossierRef`
            - [ ] Theo dõi mail phản hồi về alias của case
            """,
            Schema()),
    };

    private static readonly HashSet<string> PendingReview =
        All.Where(t => t.PendingLegalReview).Select(t => t.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mẫu chưa qua review pháp chế → print view phải in watermark.</summary>
    public static bool IsPendingLegalReview(string code) => PendingReview.Contains(code);

    public static Spec? Find(string code)
        => All.FirstOrDefault(t => string.Equals(t.Code, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Idempotent theo (Code, Version) — convention DocumentTemplateSeed. KHÔNG overwrite
    /// mẫu đã có: cập nhật biểu mẫu = Spec sửa + bump version + seed lại có chủ đích.
    /// </summary>
    public static async Task<int> EnsureSeededAsync(IVanAnDbContext db, CancellationToken ct = default)
    {
        var existing = await db.DocumentTemplates.IgnoreQueryFilters()
            .Where(t => t.IsPlatformDefault)
            .ToListAsync(ct);
        var missing = All
            .Where(s => !existing.Any(e => e.Code == s.Code && e.Version == 1))
            .Select(s => new DocumentTemplate(
                TenantId.Empty, s.Code, s.Name, s.Kind,
                version: 1, new DateTime(2026, 1, 1), HtxSector.Common, parentCode: null,
                s.BodyMarkdown, s.ParamSchemaJson, s.Scope, isPlatformDefault: true))
            .ToList();
        db.DocumentTemplates.AddRange(missing);

        var touched = missing.Count;
        foreach (var tpl in existing)
        {
            var spec = All.FirstOrDefault(s => s.Code == tpl.Code && tpl.Version == 1);
            if (spec is not null && tpl.Scope != spec.Scope) { tpl.SetScope(spec.Scope); touched++; }
        }

        if (touched == 0) return 0;
        await db.SaveChangesAsync(ct);
        return touched;
    }
}
