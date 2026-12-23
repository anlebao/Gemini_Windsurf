using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.DocumentAggregate;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Services.BusinessRegistration;

/// <summary>
/// BR-3/BR-12: catalog mẫu ĐKDN/HKD/HTX soạn theo biểu mẫu chính thức mới nhất:
/// - TT 68/2025/TT-BTC (Phụ lục I — DN, Phụ lục II — HKD), sửa đổi bởi TT 121/2026/TT-BTC
///   (hiệu lực 21/08/2026 — thay thế mẫu 1-4 giấy đề nghị ĐKDN, bãi bỏ mẫu 11 CSHL riêng);
/// - NĐ 168/2025/NĐ-CP sửa bởi NĐ 296/2026/NĐ-CP (thủ tục ĐKDN);
/// - Luật HTX 17/2023/QH15 + TT 09/2024/TT-BKHĐT (biểu mẫu HTX) + NĐ 295/2026/NĐ-CP (thủ tục HTX);
/// - Điều lệ DN soạn theo nội dung bắt buộc Điều 24 Luật DN 2020; điều lệ HTX theo Điều 40 Luật HTX 2023.
/// Trường hệ thống có data → [P.N]; trường chưa có data → dòng "…………" điền tay sau khi in
/// (đúng thực tế làm hồ sơ). MỌI mẫu vẫn flag pendingLegalReview + watermark [G2].
/// ParamSchemaJson: key = [P.N] positional (TemplateParamFiller), label = tên param ngữ nghĩa
/// mà IRegistrationProcedureStrategy.BuildTemplateParams cung cấp — DossierPackService map
/// label→P.N, KHÔNG đổi domain filler.
/// </summary>
public static class BizRegTemplateCatalog
{
    /// <summary>Version seed hiện hành — v2 = biểu mẫu chính thức full-fidelity (BR-12).</summary>
    public const int SeedVersion = 2;

    public sealed record Spec(
        LegalFormScope Scope, string Code, string Name, DocumentKind Kind,
        string BodyMarkdown, string ParamSchemaJson, bool PendingLegalReview = true);

    private const string Draft = "> **DRAFT — CHƯA REVIEW PHÁP CHẾ** — bản tham khảo tự động sinh, kiểm tra lại trước khi nộp.\n";

    private const string QuocHieu = """
        **CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM**
        **Độc lập — Tự do — Hạnh phúc**
        ---------------------------------

        """;

    /// <summary>Khối kê khai người đăng ký (chung mọi mẫu giấy đề nghị TT 68/2025 + TT 121/2026).</summary>
    private static string NguoiDangKy(string hoTenParam) => $"""
        Tôi là (ghi họ tên bằng chữ in hoa): **[{hoTenParam}]**

        Ngày, tháng, năm sinh: ……/……/………    Giới tính: …………………

        Số định danh cá nhân: ………………………………………

        Địa chỉ liên lạc: ……………………………………………………………………………

        Điện thoại: [P.SDT]    Thư điện tử: [P.EMAIL]

        *(Trường hợp không có số định danh cá nhân hoặc việc kết nối với Cơ sở dữ liệu quốc gia về dân cư bị gián đoạn: kê khai thêm dân tộc, quốc tịch, số hộ chiếu, nơi thường trú theo giấy tờ pháp lý của cá nhân.)*

        """;

    /// <summary>Khối cam kết + chữ ký cuối giấy đề nghị (TT 68/2025).</summary>
    private const string CamKetDn = """
        Tôi cam đoan và chịu trách nhiệm trước pháp luật về tính hợp pháp, trung thực và chính xác của các thông tin kê khai trong hồ sơ đăng ký doanh nghiệp này; cam kết thực hiện đầy đủ quy định về tài sản góp vốn tại khoản 2 Điều 34 Luật Doanh nghiệp, không đứng tên thay người khác để góp vốn vào doanh nghiệp.

        | NGƯỜI NỘP HỒ SƠ (nếu có) | NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT/CHỦ SỞ HỮU |
        |---|---|
        | *(Ký, ghi rõ họ tên)* | *(Ký, ghi rõ họ tên, đóng dấu nếu có)* |
        | | |

        """;

    /// <summary>Mục ngành nghề + người đại diện pháp luật (cuối mọi giấy đề nghị DN).</summary>
    private const string MucNganhNgheVaDaiDien = """
        **NGÀNH, NGHỀ KINH DOANH** *(ghi mã ngành cấp 4 trong Hệ thống ngành kinh doanh Việt Nam)*:

        [P.NGANHNGHE]

        **THÔNG TIN ĐĂNG KÝ THUẾ**

        - Địa chỉ nhận thông báo thuế *(chỉ kê khai nếu khác trụ sở chính)*: …………………………………
        - Ngày bắt đầu hoạt động *(nếu không phải ngày cấp GCN)*: ……/……/………
        - Tổng số lao động (dự kiến): ……………
        - Ngày giờ làm việc: từ …… giờ đến …… giờ
        - Năm tài chính đầu tiên: Từ ngày thành lập đến ngày 31/12/[P.NAM]

        **NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT**

        | TT | Nội dung | Kê khai |
        |---|---|---|
        | 1 | Họ và tên (chữ in hoa) | **[P.DDPL]** |
        | 2 | Chức danh | Giám đốc |
        | 3 | Ngày, tháng, năm sinh | ……/……/……… |
        | 4 | Giới tính | ……………… |
        | 5 | Số định danh cá nhân | …………………………… |
        | 6 | Nơi thường trú | …………………………………………… |
        | 7 | Địa chỉ liên lạc | …………………………………………… |
        | 8 | Tình trạng cư trú *(chỉ với người nước ngoài)* | Không áp dụng |

        """;

    private static string Schema(params (string key, string label, bool required)[] ps)
        => System.Text.Json.JsonSerializer.Serialize(
            ps.Select(p => new { key = p.key, label = p.label, required = p.required }));

    // Schema keys gốc giữ nguyên P.1..P.n — các khối dùng chung tham chiếu alias cố định
    // [P.SDT], [P.EMAIL], [P.NGANHNGHE], [P.DDPL], [P.NAM] được map trong DossierPackService
    // tới cùng nguồn data (xem MapParams — alias, không phải positional).

    public static readonly IReadOnlyList<Spec> All = new[]
    {
        // ══════════════════════════════════════════════════════════════════
        // GIẤY ĐỀ NGHỊ ĐKDN — TT 68/2025 mẫu 1-4 Phụ lục I, thay thế bởi TT 121/2026
        // (tách theo loại hình — BR-12: khớp tên văn bản từng loại hình)
        // ══════════════════════════════════════════════════════════════════
        new Spec(LegalFormScope.TnhhOneMember, "DKDN_GIAYDENNGHI_TNHH1",
            "GIẤY ĐỀ NGHỊ ĐKDN — CÔNG TY TNHH MỘT THÀNH VIÊN (Mẫu 2 Phụ lục I TT 68/2025, sửa bởi TT 121/2026)",
            DocumentKind.GiayDeNghiDangKy,
            Draft + QuocHieu + """
            [P.NGAYTHANG]

            # GIẤY ĐỀ NGHỊ ĐĂNG KÝ DOANH NGHIỆP
            ## CÔNG TY TRÁCH NHIỆM HỮU HẠN MỘT THÀNH VIÊN

            **Kính gửi:** Cơ quan đăng ký kinh doanh cấp tỉnh — Phòng Đăng ký kinh doanh, Sở Tài chính

            """ + NguoiDangKy("P.1") + """
            **Đăng ký công ty trách nhiệm hữu hạn một thành viên do tôi là người đại diện theo pháp luật/Chủ tịch công ty với các nội dung sau:**

            **1. Tình trạng thành lập** *(đánh dấu X vào ô thích hợp)*:

            | Thành lập mới | ☒ |
            |---|---|
            | Thành lập trên cơ sở tách/chia/hợp nhất doanh nghiệp | ☐ |
            | Thành lập trên cơ sở chuyển đổi loại hình doanh nghiệp / từ hộ kinh doanh | ☐ |

            **2. Tên công ty:**

            - Tên công ty viết bằng tiếng Việt (ghi bằng chữ in hoa): **[P.2]**
            - Tên công ty viết bằng tiếng nước ngoài (nếu có): …………………………………
            - Tên công ty viết tắt (nếu có): …………………………………

            **3. Địa chỉ trụ sở chính:**

            [P.3]

            Điện thoại: [P.4]    Thư điện tử: [P.5]    Website (nếu có): ………………………

            """ + MucNganhNgheVaDaiDien + """
            **VỐN ĐIỀU LỆ:** [P.6] đồng

            *(Bằng chữ: ……………………………………………………………………)*

            **CHỦ SỞ HỮU CÔNG TY**

            | TT | Nội dung | Kê khai |
            |---|---|---|
            | 1 | Họ và tên chủ sở hữu (chữ in hoa) | [P.7] |
            | 2 | Ngày, tháng, năm sinh | ……/……/……… |
            | 3 | Số định danh cá nhân | …………………………… |
            | 4 | Nơi thường trú | …………………………………………… |
            | 5 | Giá trị phần vốn góp (đồng) | [P.6] |
            | 6 | Tỷ lệ sở hữu vốn điều lệ | 100% |
            | 7 | Thời hạn góp đủ vốn | Trong 90 ngày kể từ ngày được cấp GCN ĐKDN |

            """ + CamKetDn,
            Schema(("P.1", "dai_dien_phap_luat", true), ("P.2", "ten_doanh_nghiep", true),
                ("P.3", "tru_so", true), ("P.4", "sdt_lien_he", false), ("P.5", "email_lien_he", false),
                ("P.6", "von_dieu_le", true), ("P.7", "dai_dien_phap_luat", true))),

        new Spec(LegalFormScope.TnhhMultiMember, "DKDN_GIAYDENNGHI_TNHH2",
            "GIẤY ĐỀ NGHỊ ĐKDN — CÔNG TY TNHH HAI THÀNH VIÊN TRỞ LÊN (Mẫu 3 Phụ lục I TT 68/2025, sửa bởi TT 121/2026)",
            DocumentKind.GiayDeNghiDangKy,
            Draft + QuocHieu + """
            [P.NGAYTHANG]

            # GIẤY ĐỀ NGHỊ ĐĂNG KÝ DOANH NGHIỆP
            ## CÔNG TY TRÁCH NHIỆM HỮU HẠN HAI THÀNH VIÊN TRỞ LÊN

            **Kính gửi:** Cơ quan đăng ký kinh doanh cấp tỉnh — Phòng Đăng ký kinh doanh, Sở Tài chính

            """ + NguoiDangKy("P.1") + """
            **Đăng ký công ty trách nhiệm hữu hạn hai thành viên trở lên do tôi là người đại diện theo pháp luật/Chủ tịch Hội đồng thành viên với các nội dung sau:**

            **1. Tình trạng thành lập** *(đánh dấu X vào ô thích hợp)*:

            | Thành lập mới | ☒ |
            |---|---|
            | Thành lập trên cơ sở tách/chia/hợp nhất doanh nghiệp | ☐ |
            | Thành lập trên cơ sở chuyển đổi loại hình doanh nghiệp / từ hộ kinh doanh | ☐ |

            **2. Tên công ty:**

            - Tên công ty viết bằng tiếng Việt (ghi bằng chữ in hoa): **[P.2]**
            - Tên công ty viết bằng tiếng nước ngoài (nếu có): …………………………………
            - Tên công ty viết tắt (nếu có): …………………………………

            **3. Địa chỉ trụ sở chính:**

            [P.3]

            Điện thoại: [P.4]    Thư điện tử: [P.5]    Website (nếu có): ………………………

            """ + MucNganhNgheVaDaiDien + """
            **VỐN ĐIỀU LỆ:** [P.6] đồng

            *(Bằng chữ: ……………………………………………………………………)*

            **DANH SÁCH THÀNH VIÊN GÓP VỐN** *(chi tiết theo Danh sách thành viên kèm theo)*:

            [P.7]

            """ + CamKetDn,
            Schema(("P.1", "dai_dien_phap_luat", true), ("P.2", "ten_doanh_nghiep", true),
                ("P.3", "tru_so", true), ("P.4", "sdt_lien_he", false), ("P.5", "email_lien_he", false),
                ("P.6", "von_dieu_le", true), ("P.7", "ds_thanh_vien_table", true))),

        new Spec(LegalFormScope.JointStock, "DKDN_GIAYDENNGHI_CP",
            "GIẤY ĐỀ NGHỊ ĐKDN — CÔNG TY CỔ PHẦN (Mẫu 4 Phụ lục I TT 68/2025, sửa bởi TT 121/2026)",
            DocumentKind.GiayDeNghiDangKy,
            Draft + QuocHieu + """
            [P.NGAYTHANG]

            # GIẤY ĐỀ NGHỊ ĐĂNG KÝ DOANH NGHIỆP
            ## CÔNG TY CỔ PHẦN

            **Kính gửi:** Cơ quan đăng ký kinh doanh cấp tỉnh — Phòng Đăng ký kinh doanh, Sở Tài chính

            """ + NguoiDangKy("P.1") + """
            **Đăng ký công ty cổ phần do tôi là người đại diện theo pháp luật/Chủ tịch Hội đồng quản trị với các nội dung sau:**

            **1. Tình trạng thành lập** *(đánh dấu X vào ô thích hợp)*:

            | Thành lập mới | ☒ |
            |---|---|
            | Thành lập trên cơ sở tách/chia/hợp nhất doanh nghiệp | ☐ |
            | Thành lập trên cơ sở chuyển đổi loại hình doanh nghiệp / từ hộ kinh doanh | ☐ |

            **2. Tên công ty:**

            - Tên công ty viết bằng tiếng Việt (ghi bằng chữ in hoa): **[P.2]**
            - Tên công ty viết bằng tiếng nước ngoài (nếu có): …………………………………
            - Tên công ty viết tắt (nếu có): …………………………………

            **3. Địa chỉ trụ sở chính:**

            [P.3]

            Điện thoại: [P.4]    Thư điện tử: [P.5]    Website (nếu có): ………………………

            """ + MucNganhNgheVaDaiDien + """
            **VỐN ĐIỀU LỆ:** [P.6] đồng — chia thành ……………… cổ phần, mệnh giá mỗi cổ phần: ……………… đồng

            *(Bằng chữ: ……………………………………………………………………)*

            **CỔ ĐÔNG SÁNG LẬP** *(chi tiết theo Danh sách cổ đông sáng lập kèm theo)*:

            [P.7]

            Tổng số cổ phần cổ đông sáng lập đăng ký mua: ……………… — tỷ lệ ……% vốn điều lệ.

            """ + CamKetDn,
            Schema(("P.1", "dai_dien_phap_luat", true), ("P.2", "ten_doanh_nghiep", true),
                ("P.3", "tru_so", true), ("P.4", "sdt_lien_he", false), ("P.5", "email_lien_he", false),
                ("P.6", "von_dieu_le", true), ("P.7", "ds_codong_table", true))),

        new Spec(LegalFormScope.PrivateEnterprise, "DKDN_GIAYDENNGHI_DNTN",
            "GIẤY ĐỀ NGHỊ ĐKDN — DOANH NGHIỆP TƯ NHÂN (Mẫu 1 Phụ lục I TT 68/2025, sửa bởi TT 121/2026)",
            DocumentKind.GiayDeNghiDangKy,
            Draft + QuocHieu + """
            [P.NGAYTHANG]

            # GIẤY ĐỀ NGHỊ ĐĂNG KÝ DOANH NGHIỆP
            ## DOANH NGHIỆP TƯ NHÂN

            **Kính gửi:** Cơ quan đăng ký kinh doanh cấp tỉnh — Phòng Đăng ký kinh doanh, Sở Tài chính

            """ + NguoiDangKy("P.1") + """
            **Đăng ký doanh nghiệp tư nhân do tôi làm chủ với các nội dung sau:**

            **1. Tên doanh nghiệp:**

            - Tên doanh nghiệp viết bằng tiếng Việt (ghi bằng chữ in hoa): **[P.2]**
            - Tên doanh nghiệp viết bằng tiếng nước ngoài (nếu có): …………………………………
            - Tên doanh nghiệp viết tắt (nếu có): …………………………………

            **2. Địa chỉ trụ sở chính:**

            [P.3]

            Điện thoại: [P.4]    Thư điện tử: [P.5]    Website (nếu có): ………………………

            """ + MucNganhNgheVaDaiDien + """
            **VỐN ĐẦU TƯ CỦA CHỦ DOANH NGHIỆP:** [P.6] đồng

            *(Bằng chữ: ……………………………………………………………………)*

            **Thông tin chủ doanh nghiệp:** chính người đăng ký kê khai trên — chủ doanh nghiệp tư nhân chịu trách nhiệm bằng toàn bộ tài sản của mình về hoạt động của doanh nghiệp (Điều 188 Luật Doanh nghiệp 2020).

            """ + CamKetDn,
            Schema(("P.1", "dai_dien_phap_luat", true), ("P.2", "ten_doanh_nghiep", true),
                ("P.3", "tru_so", true), ("P.4", "sdt_lien_he", false), ("P.5", "email_lien_he", false),
                ("P.6", "von_dieu_le", true))),

        // ══════════════════════════════════════════════════════════════════
        // ĐIỀU LỆ — theo nội dung bắt buộc Điều 24 Luật DN 2020 (+ Đ.75/86/115)
        // ══════════════════════════════════════════════════════════════════
        new Spec(LegalFormScope.TnhhOneMember, "DKDN_DIEULE_TNHH1", "ĐIỀU LỆ CÔNG TY TNHH MỘT THÀNH VIÊN",
            DocumentKind.DieuLe,
            Draft + QuocHieu + """
            # ĐIỀU LỆ
            # CÔNG TY TRÁCH NHIỆM HỮU HẠN MỘT THÀNH VIÊN [P.1]

            *(Ban hành kèm theo Quyết định số ……/QĐ-…… ngày ……/……/…… của Chủ sở hữu công ty)*

            ## Chương I. NHỮNG QUY ĐỊNH CHUNG

            ### Điều 1. Tên, loại hình, trụ sở và thời hạn hoạt động

            1. Tên công ty viết bằng tiếng Việt: **[P.1]**
            2. Tên viết tắt: ………………………
            3. Loại hình doanh nghiệp: Công ty trách nhiệm hữu hạn một thành viên — tư cách pháp nhân kể từ ngày được cấp Giấy chứng nhận đăng ký doanh nghiệp.
            4. Trụ sở chính: [P.2]
            5. Thời hạn hoạt động: không thời hạn, trừ trường hợp giải thể theo Điều lệ và pháp luật.

            ### Điều 2. Mục tiêu, phạm vi kinh doanh và hoạt động

            1. Mục tiêu: kinh doanh hợp pháp, hiệu quả, chia sẻ lợi ích với khách hàng và người lao động.
            2. Ngành, nghề kinh doanh theo Hệ thống ngành kinh doanh Việt Nam:

            [P.3]

            3. Công ty tự do kinh doanh những ngành nghề mà pháp luật không cấm; với ngành nghề có điều kiện, chỉ kinh doanh khi đáp ứng đủ điều kiện theo quy định.

            ### Điều 3. Vốn điều lệ

            1. Vốn điều lệ: **[P.4] đồng** *(bằng chữ: …………………………………………)*
            2. Chủ sở hữu cam kết góp đủ và đúng loại tài sản trong 90 ngày kể từ ngày được cấp Giấy chứng nhận đăng ký doanh nghiệp (Điều 75 Luật Doanh nghiệp 2020).
            3. Tăng, giảm vốn điều lệ do Chủ sở hữu công ty quyết định; công ty không được giảm vốn điều lệ xuống thấp hơn mức vốn pháp định của ngành nghề có điều kiện (nếu có).

            ## Chương II. QUYỀN VÀ NGHĨA VỤ CỦA CHỦ SỞ HỮU

            ### Điều 4. Chủ sở hữu công ty

            [P.5]

            ### Điều 5. Quyền của chủ sở hữu

            Chủ sở hữu có các quyền theo Điều 76 Luật Doanh nghiệp 2020, gồm: quyết định nội dung Điều lệ, chiến lược phát triển; quyết định cơ cấu tổ chức; quyết định tăng/giảm vốn, phương thức huy động vốn; quyết định phân chia và sử dụng lợi nhuận; quyết định giải thể; chuyển nhượng toàn bộ vốn góp theo quy định.

            ### Điều 6. Nghĩa vụ của chủ sở hữu

            Góp đủ, đúng hạn vốn điều lệ; tuân thủ Điều lệ; xác định và tách biệt tài sản cá nhân với tài sản công ty; không rút vốn trái quy định; chịu trách nhiệm theo Điều 77 Luật Doanh nghiệp 2020.

            ## Chương III. TỔ CHỨC QUẢN LÝ VÀ KIỂM SOÁT

            ### Điều 7. Cơ cấu tổ chức

            Công ty tổ chức quản lý theo mô hình: Chủ sở hữu công ty — Chủ tịch công ty — Giám đốc. **[P.6]** là Chủ tịch công ty kiêm/người đại diện theo pháp luật; Giám đốc do Chủ sở hữu/Chủ tịch công ty bổ nhiệm điều hành hoạt động hằng ngày, chịu trách nhiệm trước Chủ sở hữu và trước pháp luật.

            ### Điều 8. Người đại diện theo pháp luật

            [P.6] là người đại diện theo pháp luật của công ty theo quy định tại Điều 12 Luật Doanh nghiệp 2020; chịu trách nhiệm thực hiện quyền và nghĩa vụ phát sinh từ quyền đại diện; trung thực, thận trọng vì lợi ích hợp pháp của công ty.

            ## Chương IV. TÀI CHÍNH, KẾ TOÁN VÀ PHÂN PHỐI LỢI NHUẬN

            ### Điều 9. Năm tài chính và chế độ kế toán

            Năm tài chính từ 01/01 đến 31/12 (năm đầu tiên tính từ ngày thành lập đến 31/12 cùng năm). Công ty áp dụng chế độ kế toán doanh nghiệp theo quy định; báo cáo tài chính năm lập đủ, đúng hạn và nộp cho cơ quan có thẩm quyền.

            ### Điều 10. Phân chia lợi nhuận và quỹ

            Lợi nhuận sau thuế sau khi trích lập các quỹ theo quy định (nếu có) thuộc về chủ sở hữu công ty; việc chia lợi nhuận do chủ sở hữu quyết định sau khi hoàn thành nghĩa vụ tài chính theo quy định pháp luật.

            ## Chương V. TỔ CHỨC LẠI, GIẢI THỂ — ĐIỀU KHOẢN THI HÀNH

            ### Điều 11. Chia, tách, hợp nhất, chuyển đổi và giải thể

            Việc chia, tách, hợp nhất, chuyển đổi loại hình, tạm ngừng, giải thể công ty thực hiện theo quyết định của chủ sở hữu và quy định tại các Điều 192–202 Luật Doanh nghiệp 2020 cùng pháp luật liên quan.

            ### Điều 12. Điều khoản thi hành

            Điều lệ này có hiệu lực kể từ ngày ký; những vấn đề chưa quy định thực hiện theo Luật Doanh nghiệp 2020, Nghị định 168/2025/NĐ-CP (sửa đổi, bổ sung bởi Nghị định 296/2026/NĐ-CP) và pháp luật liên quan.

            | | CHỦ SỞ HỮU CÔNG TY |
            |---|---|
            | | *(Ký, ghi rõ họ tên)* |
            | | [P.6] |

            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "tru_so", true),
                ("P.3", "nganh_nghe_ds", true), ("P.4", "von_dieu_le", true),
                ("P.5", "ds_cshl_table", false), ("P.6", "dai_dien_phap_luat", true))),

        new Spec(LegalFormScope.TnhhMultiMember, "DKDN_DIEULE_TNHH2", "ĐIỀU LỆ CÔNG TY TNHH HAI THÀNH VIÊN TRỞ LÊN",
            DocumentKind.DieuLe,
            Draft + QuocHieu + """
            # ĐIỀU LỆ
            # CÔNG TY TRÁCH NHIỆM HỮU HẠN [P.1]

            *(Thống nhất ban hành tại Hội nghị Hội đồng thành viên lần thứ nhất ngày ……/……/……)*

            ## Chương I. NHỮNG QUY ĐỊNH CHUNG

            ### Điều 1. Tên, loại hình, trụ sở và thời hạn hoạt động

            1. Tên công ty viết bằng tiếng Việt: **[P.1]**
            2. Tên viết tắt: ………………………
            3. Loại hình: Công ty trách nhiệm hữu hạn hai thành viên trở lên — tư cách pháp nhân kể từ ngày được cấp Giấy chứng nhận đăng ký doanh nghiệp.
            4. Trụ sở chính: [P.2]
            5. Thời hạn hoạt động: không thời hạn, trừ trường hợp giải thể theo Điều lệ và pháp luật.

            ### Điều 2. Mục tiêu, phạm vi kinh doanh

            1. Mục tiêu: kinh doanh hợp pháp, hiệu quả, bảo đảm lợi ích các thành viên.
            2. Ngành, nghề kinh doanh theo Hệ thống ngành kinh doanh Việt Nam:

            [P.3]

            3. Công ty tự do kinh doanh những ngành nghề pháp luật không cấm; ngành nghề có điều kiện chỉ kinh doanh khi đáp ứng đủ điều kiện.

            ### Điều 3. Vốn điều lệ và phần vốn góp của thành viên

            1. Vốn điều lệ: **[P.4] đồng** *(bằng chữ: …………………………………………)*
            2. Thành viên cam kết góp đủ và đúng loại tài sản trong 90 ngày kể từ ngày được cấp GCN ĐKDN (Điều 47 Luật Doanh nghiệp 2020); thành viên chậm góp chịu trách nhiệm tương ứng, phần chưa góp được xử lý theo Điều 48 Luật Doanh nghiệp.
            3. Tăng, giảm vốn điều lệ do Hội đồng thành viên quyết định theo Điều 68 Luật Doanh nghiệp 2020.

            ## Chương II. THÀNH VIÊN CÔNG TY

            ### Điều 4. Danh sách thành viên và phần vốn góp

            [P.5]

            ### Điều 5. Quyền và nghĩa vụ của thành viên

            Thành viên có quyền biểu quyết tương ứng phần vốn góp (trừ trường hợp Điều 47 khoản 4); quyền chia lợi nhuận; quyền chuyển nhượng vốn góp theo Điều 52; quyền mua lại phần vốn góp theo Điều 51; ưu tiên góp vốn thêm khi tăng vốn điều lệ. Nghĩa vụ: góp vốn đủ, đúng hạn; chịu trách nhiệm trong phạm vi vốn góp; tuân thủ Điều lệ và nghị quyết Hội đồng thành viên (Điều 49–50 Luật Doanh nghiệp 2020).

            ### Điều 6. Chuyển nhượng và thừa kế phần vốn góp

            Thành viên chuyển nhượng phải chào bán cho các thành viên còn lại trước với cùng điều kiện theo tỷ lệ vốn góp trong 30 ngày; hết hạn không mua mới được chuyển cho người ngoài (Điều 52). Thành viên là cá nhân chết, người thừa kế trở thành thành viên (Điều 53).

            ## Chương III. TỔ CHỨC QUẢN LÝ VÀ KIỂM SOÁT

            ### Điều 7. Cơ cấu và Hội đồng thành viên

            Cơ cấu: Hội đồng thành viên — Chủ tịch Hội đồng thành viên — Giám đốc — Ban kiểm soát (nếu có). Hội đồng thành viên gồm tất cả thành viên, là cơ quan quyết định cao nhất; họp thường niên ít nhất 01 lần/năm và bất thường theo Điều 55–56; quyết định thông qua khi được số phiếu biểu quyết ít nhất 65% tổng vốn góp tham dự (75% với nội dung Điều 59 khoản 3 Luật Doanh nghiệp 2020); điều kiện tiến hành họp theo Điều 58.

            ### Điều 8. Chủ tịch Hội đồng thành viên và Giám đốc

            Hội đồng thành viên bầu Chủ tịch; Giám đốc do HĐTV bổ nhiệm/thuê điều hành hằng ngày (Điều 64). **[P.6]** là người đại diện theo pháp luật — đại diện thực hiện quyền, nghĩa vụ phát sinh từ quyền đại diện theo Điều 12 Luật Doanh nghiệp 2020.

            ### Điều 9. Kiểm soát viên

            Công ty có từ 11 thành viên trở lên phải thành lập Ban kiểm soát; dưới 11 thành viên có thể lập theo nhu cầu (Điều 65). Kiểm soát viên giám sát Giám đốc, báo cáo tài chính theo Điều 66.

            ## Chương IV. TÀI CHÍNH, KẾ TOÁN, PHÂN PHỐI LỢI NHUẬN

            ### Điều 10. Năm tài chính và phân chia lợi nhuận

            Năm tài chính 01/01–31/12. Công ty chỉ được chia lợi nhuận cho thành viên khi hoàn thành nghĩa vụ thuế và nghĩa vụ tài chính khác, bảo đảm thanh toán đủ các khoản nợ sau khi chia (Điều 69 Luật Doanh nghiệp 2020). Tài khoản ngân hàng thông báo cho cơ quan đăng ký kinh doanh.

            ## Chương V. TỔ CHỨC LẠI, GIẢI THỂ — ĐIỀU KHOẢN THI HÀNH

            ### Điều 11. Chia, tách, hợp nhất, chuyển đổi, giải thể

            Thực hiện theo nghị quyết Hội đồng thành viên và Điều 192–202 Luật Doanh nghiệp 2020 cùng pháp luật liên quan.

            ### Điều 12. Điều khoản thi hành

            Điều lệ có hiệu lực kể từ ngày các thành viên thông qua; vấn đề chưa quy định áp dụng Luật Doanh nghiệp 2020, NĐ 168/2025/NĐ-CP (sửa bởi NĐ 296/2026/NĐ-CP) và pháp luật liên quan.

            | ĐẠI DIỆN CÁC THÀNH VIÊN (Ký, ghi rõ họ tên) | NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT |
            |---|---|
            | | [P.6] |

            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "tru_so", true),
                ("P.3", "nganh_nghe_ds", true), ("P.4", "von_dieu_le", true),
                ("P.5", "ds_thanh_vien_table", true), ("P.6", "dai_dien_phap_luat", true))),

        new Spec(LegalFormScope.JointStock, "DKDN_DIEULE_CP", "ĐIỀU LỆ CÔNG TY CỔ PHẦN",
            DocumentKind.DieuLe,
            Draft + QuocHieu + """
            # ĐIỀU LỆ
            # CÔNG TY CỔ PHẦN [P.1]

            *(Thống nhất ban hành tại Đại hội đồng cổ đông thành lập ngày ……/……/……)*

            ## Chương I. NHỮNG QUY ĐỊNH CHUNG

            ### Điều 1. Tên, trụ sở, thời hạn hoạt động

            1. Tên công ty: **[P.1]** — Tên viết tắt: ………………………
            2. Loại hình: Công ty cổ phần — tư cách pháp nhân kể từ ngày được cấp GCN ĐKDN.
            3. Trụ sở chính: [P.2]
            4. Thời hạn hoạt động: không thời hạn.

            ### Điều 2. Mục tiêu, ngành nghề kinh doanh

            [P.3]

            Công ty tự do kinh doanh những ngành nghề pháp luật không cấm; ngành có điều kiện chỉ kinh doanh khi đủ điều kiện.

            ### Điều 3. Vốn điều lệ, cổ phần, cổ phiếu

            1. Vốn điều lệ: **[P.4] đồng** — chia thành ……………… cổ phần phổ thông, mệnh giá ……………… đồng/cổ phần.
            2. Cổ phiếu: ghi danh. Cổ đông không được rút vốn đã góp bằng cổ phần phổ thông ra khỏi công ty dưới mọi hình thức, trừ trường hợp công ty mua lại cổ phần theo Luật Doanh nghiệp.
            3. Tăng, giảm vốn điều lệ; phát hành, mua lại cổ phần theo nghị quyết ĐHĐCĐ/HĐQT phù hợp Luật Doanh nghiệp và pháp luật chứng khoán (nếu thuộc phạm vi).

            ## Chương II. CỔ ĐÔNG

            ### Điều 4. Cổ đông sáng lập

            [P.5]

            ### Điều 5. Quyền và nghĩa vụ cổ đông

            Cổ đông phổ thông có quyền dự họp, biểu quyết ĐHĐCĐ (mỗi cổ phần 01 phiếu); nhận cổ tức; chuyển nhượng tự do trừ hạn chế Điều 120 (cổ đông sáng lập: trong 03 năm đầu chỉ chuyển nhượng cho nhau, ra ngoài phải được ĐHĐCĐ chấp thuận); ưu tiên mua cổ phần chào bán thêm tương ứng tỷ lệ; xem xét sổ sách. Nghĩa vụ: thanh toán đủ cổ phần đăng ký mua trong 90 ngày; chịu trách nhiệm trong phạm vi giá trị cổ phần (Điều 113–114 Luật Doanh nghiệp 2020).

            ## Chương III. TỔ CHỨC QUẢN TRỊ

            ### Điều 6. Cơ cấu tổ chức

            Đại hội đồng cổ đông — Hội đồng quản trị — Ban kiểm soát (nếu có) — Giám đốc (Tổng giám đốc).

            ### Điều 7. Đại hội đồng cổ đông

            ĐHĐCĐ là cơ quan quyết định cao nhất; họp thường niên trong 04 tháng kể từ kết thúc năm tài chính; điều kiện tiến hành, thẩm quyền, biểu quyết thực hiện theo Điều 135–147 Luật Doanh nghiệp 2020; nghị quyết thông qua khi được cổ đông đại diện ít nhất 65% tổng phiếu biểu quyết của người dự họp tán thành (riêng nội dung điểm b, đ, đ, g khoản 1 Điều 138: 65% tổng phiếu của tất cả cổ đông có quyền biểu quyết khi biểu quyết không tại họp).

            ### Điều 8. Hội đồng quản trị

            HĐQT gồm …… thành viên, nhiệm kỳ không quá 05 năm; quản trị công ty giữa hai kỳ ĐHĐCĐ theo Điều 150–160. Chủ tịch HĐQT do HĐQT bầu, có thể kiêm Giám đốc.

            ### Điều 9. Giám đốc và người đại diện theo pháp luật

            **[P.6]** là người đại diện theo pháp luật (Điều 12 Luật Doanh nghiệp 2020). Giám đốc do HĐQT bổ nhiệm điều hành hằng ngày (Điều 162).

            ### Điều 10. Ban kiểm soát

            Thành lập theo Điều 168 khi thuộc đối tượng bắt buộc hoặc theo nhu cầu công ty; nhiệm vụ theo Điều 170 Luật Doanh nghiệp 2020.

            ## Chương IV. TÀI CHÍNH — TỔ CHỨC LẠI — ĐIỀU KHOẢN THI HÀNH

            ### Điều 11. Tài chính, cổ tức

            Năm tài chính 01/01–31/12. Cổ tức cổ phần phổ thông chia theo nghị quyết ĐHĐCĐ khi hoàn thành nghĩa vụ thuế, tài chính và bảo đảm khả năng thanh toán (Điều 135 khoản 3).

            ### Điều 12. Tổ chức lại, giải thể, thi hành

            Chia, tách, hợp nhất, chuyển đổi, giải thể theo Điều 192–202 Luật Doanh nghiệp 2020. Điều lệ có hiệu lực từ ngày ĐHĐCĐ thông qua; vấn đề chưa quy định áp dụng Luật Doanh nghiệp 2020 và pháp luật liên quan.

            | ĐẠI DIỆN CÁC CỔ ĐÔNG SÁNG LẬP | NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT |
            |---|---|
            | | [P.6] |

            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "tru_so", true),
                ("P.3", "nganh_nghe_ds", true), ("P.4", "von_dieu_le", true),
                ("P.5", "ds_codong_table", true), ("P.6", "dai_dien_phap_luat", true))),

        new Spec(LegalFormScope.PrivateEnterprise, "DKDN_DIEULE_DNTN", "QUY ĐỊNH TỔ CHỨC DOANH NGHIỆP TƯ NHÂN",
            DocumentKind.DieuLe,
            Draft + QuocHieu + """
            # QUY ĐỊNH TỔ CHỨC VÀ HOẠT ĐỘNG
            # DOANH NGHIỆP TƯ NHÂN [P.1]

            *(Doanh nghiệp tư nhân không bắt buộc nộp điều lệ khi đăng ký — văn bản này lưu nội bộ làm căn cứ tổ chức hoạt động)*

            ### Điều 1. Tên, địa chỉ, vốn đầu tư

            - Tên doanh nghiệp: **[P.1]**
            - Địa chỉ trụ sở: [P.2]
            - Vốn đầu tư của chủ doanh nghiệp: **[P.3] đồng** — chủ DN tự đăng ký và chịu trách nhiệm về nghĩa vụ thuế, tài chính.

            ### Điều 2. Ngành, nghề kinh doanh

            [P.4]

            ### Điều 3. Chủ doanh nghiệp

            [P.5] là chủ doanh nghiệp — đại diện doanh nghiệp trong các giao dịch dân sự và chịu trách nhiệm bằng **toàn bộ tài sản** của mình về hoạt động của doanh nghiệp (Điều 188 Luật Doanh nghiệp 2020). Mỗi cá nhân chỉ được thành lập một doanh nghiệp tư nhân.

            ### Điều 4. Quản lý và kế toán

            Chủ doanh nghiệp trực tiếp hoặc thuê người quản lý điều hành; áp dụng chế độ kế toán theo quy định; năm tài chính 01/01–31/12.

            ### Điều 5. Thi hành

            Quy định này có hiệu lực cùng ngày ký; vấn đề chưa quy định áp dụng Chương VI Luật Doanh nghiệp 2020 về doanh nghiệp tư nhân.

            | | CHỦ DOANH NGHIỆP |
            |---|---|
            | | *(Ký, ghi rõ họ tên)* |
            | | [P.5] |

            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "tru_so", true),
                ("P.3", "von_dieu_le", true), ("P.4", "nganh_nghe_ds", true),
                ("P.5", "dai_dien_phap_luat", true))),

        // ══════════════════════════════════════════════════════════════════
        // DANH SÁCH — mẫu Phụ lục I TT 68/2025 (không bị TT 121/2026 thay thế)
        // ══════════════════════════════════════════════════════════════════
        new Spec(LegalFormScope.TnhhMultiMember, "DKDN_DS_THANHVIEN",
            "DANH SÁCH THÀNH VIÊN CÔNG TY TNHH 2+ (Mẫu Phụ lục I TT 68/2025)",
            DocumentKind.DanhSachChuThe,
            Draft + QuocHieu + """
            # DANH SÁCH THÀNH VIÊN
            ## CÔNG TY TRÁCH NHIỆM HỮU HẠN HAI THÀNH VIÊN TRỞ LÊN
            ### [P.1]

            *(Kèm theo Giấy đề nghị đăng ký doanh nghiệp)*

            [P.2]

            **Ghi chú kê khai:** thành viên là cá nhân kê đầy đủ họ tên, ngày sinh, quốc tịch, loại + số giấy tờ pháp lý của cá nhân, ngày cấp, nơi cấp, nơi thường trú/địa chỉ liên lạc; thành viên là tổ chức kê tên, mã số doanh nghiệp, trụ sở, người đại diện theo ủy quyền. Các trường chưa điền trong bảng: bổ sung tay trước khi nộp. Thời hạn góp đủ vốn: trong 90 ngày kể từ ngày được cấp GCN ĐKDN (Điều 47 Luật Doanh nghiệp 2020).

            [P.3]

            | NGƯỜI LẬP DANH SÁCH | NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT |
            |---|---|
            | *(Ký, ghi rõ họ tên)* | *(Ký, ghi rõ họ tên)* |

            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "ds_thanh_vien_table", true),
                ("P.3", "ngay_thang", true))),

        new Spec(LegalFormScope.JointStock, "DKDN_DS_CODONG",
            "DANH SÁCH CỔ ĐÔNG SÁNG LẬP (Mẫu Phụ lục I TT 68/2025)",
            DocumentKind.DanhSachChuThe,
            Draft + QuocHieu + """
            # DANH SÁCH CỔ ĐÔNG SÁNG LẬP
            ## CÔNG TY CỔ PHẦN [P.1]

            *(Kèm theo Giấy đề nghị đăng ký doanh nghiệp)*

            [P.2]

            **Ghi chú kê khai:** cổ đông là cá nhân kê đầy đủ họ tên, ngày sinh, quốc tịch, giấy tờ pháp lý + ngày cấp nơi cấp, địa chỉ; cổ đông là tổ chức kê tên, mã số doanh nghiệp, trụ sở và người đại diện theo ủy quyền. Số cổ phần đăng ký mua, giá trị cổ phần góp và tỷ lệ/100 vốn điều lệ kê cho từng cổ đông; thời hạn thanh toán đủ trong 90 ngày kể từ ngày được cấp GCN ĐKDN (Điều 113 Luật Doanh nghiệp 2020).

            [P.3]

            | NGƯỜI LẬP DANH SÁCH | NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT |
            |---|---|
            | *(Ký, ghi rõ họ tên)* | *(Ký, ghi rõ họ tên)* |

            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "ds_codong_table", true),
                ("P.3", "ngay_thang", true))),

        new Spec(LegalFormScope.TnhhOneMember | LegalFormScope.TnhhMultiMember | LegalFormScope.JointStock | LegalFormScope.PrivateEnterprise, "DKDN_DS_CSHL",
            "DANH SÁCH/KHAI BÁO CHỦ SỞ HỮU HƯỞNG LỢI (Đ.17 NĐ 168/2025 — lưu nội bộ, xem ghi chú TT 121/2026)",
            DocumentKind.DanhSachChuThe,
            Draft + QuocHieu + """
            # DANH SÁCH / KHAI BÁO CHỦ SỞ HỮU HƯỞNG LỢI
            ## [P.1]

            *(Chủ sở hữu hưởng lợi theo quy định tại Điều 17 Nghị định 168/2025/NĐ-CP và hướng dẫn về phòng, chống rửa tiền. Mẫu riêng tại Phụ lục I TT 68/2025 đã bãi bỏ bởi Thông tư 121/2026/TT-BTC — văn bản này lưu nội bộ doanh nghiệp và xuất trình khi cơ quan đăng ký kinh doanh yêu cầu.)*

            **Khai báo:** [P.2]

            [P.3]

            **Tiêu chí xác định** *(tham khảo)*: cá nhân trực tiếp/gián tiếp sở hữu từ 25% vốn điều lệ trở lên; hoặc có quyền chi phối việc thông qua quyết định quan trọng của doanh nghiệp.

            [P.4]

            | NGƯỜI LẬP | NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT |
            |---|---|
            | *(Ký, ghi rõ họ tên)* | *(Ký, ghi rõ họ tên)* |

            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "khai_bao_cshl", true),
                ("P.3", "ds_cshl_table", false), ("P.4", "ngay_thang", true))),

        new Spec(LegalFormScope.TnhhOneMember | LegalFormScope.TnhhMultiMember | LegalFormScope.JointStock | LegalFormScope.PrivateEnterprise, "DKDN_UYQUYEN",
            "GIẤY ỦY QUYỀN THỰC HIỆN THỦ TỤC ĐKDN (Phụ lục I TT 68/2025)",
            DocumentKind.GiayUyQuyen,
            Draft + QuocHieu + """
            [P.5]

            # GIẤY ỦY QUYỀN

            **(V/v thực hiện thủ tục đăng ký doanh nghiệp)**

            ## Bên ủy quyền

            Ông/bà: **[P.1]** — Chức vụ: Người đại diện theo pháp luật / Chủ sở hữu — của **[P.2]**

            ## Bên được ủy quyền

            [P.3]

            ## Nội dung ủy quyền

            [P.4]

            ## Phạm vi, thời hạn và trách nhiệm

            Bên được ủy quyền không được ủy quyền lại cho bên thứ ba; chịu trách nhiệm trước pháp luật và trước bên ủy quyền về việc thực hiện đúng nội dung ủy quyền. Giấy ủy quyền có hiệu lực kể từ ngày ký đến khi hoàn thành việc ủy quyền.

            | BÊN ĐƯỢC ỦY QUYỀN | BÊN ỦY QUYỀN |
            |---|---|
            | *(Ký, ghi rõ họ tên)* | *(Ký, ghi rõ họ tên, đóng dấu nếu có)* |
            | | [P.1] |

            """,
            Schema(("P.1", "dai_dien_phap_luat", true), ("P.2", "ten_doanh_nghiep", true),
                ("P.3", "nguoi_uy_quyen", false), ("P.4", "noi_dung_uy_quyen", true),
                ("P.5", "ngay_thang", true))),

        // ══════════════════════════════════════════════════════════════════
        // THAY ĐỔI ĐKDN (BR-6 dùng — seed sẵn)
        // ══════════════════════════════════════════════════════════════════
        new Spec(LegalFormScope.All, "TBDK_THAYDOI", "THÔNG BÁO THAY ĐỔI NỘI DUNG ĐĂNG KÝ DOANH NGHIỆP",
            DocumentKind.ThongBaoThayDoi,
            Draft + QuocHieu + """
            [P.4]

            # THÔNG BÁO THAY ĐỔI NỘI DUNG ĐĂNG KÝ DOANH NGHIỆP

            **Kính gửi:** Cơ quan đăng ký kinh doanh cấp tỉnh — Phòng Đăng ký kinh doanh, Sở Tài chính

            - Tên doanh nghiệp: **[P.1]**
            - Mã số doanh nghiệp: [P.2]

            Theo Nghị quyết/Quyết định của ……………………… ngày ……/……/……, doanh nghiệp thông báo thay đổi nội dung đăng ký doanh nghiệp như sau:

            ## Nội dung thay đổi

            | Nội dung thay đổi | Trước thay đổi | Sau thay đổi |
            |---|---|---|
            | [P.3] | ……………………… | ……………………… |

            Người đại diện theo pháp luật cam đoan thông tin kê khai là trung thực, chính xác và chịu trách nhiệm trước pháp luật.

            | | NGƯỜI ĐẠI DIỆN THEO PHÁP LUẬT |
            |---|---|
            | | *(Ký, ghi rõ họ tên, đóng dấu)* |

            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "ma_so_doanh_nghiep", false),
                ("P.3", "noi_dung_thay_doi", false), ("P.4", "ngay_thang", true))),

        new Spec(LegalFormScope.TnhhMultiMember, "TBDK_BIENBAN_HDT", "BIÊN BẢN HỌP HỘI ĐỒNG THÀNH VIÊN (TNHH2)",
            DocumentKind.BienBan,
            Draft + QuocHieu + """
            # BIÊN BẢN HỌP HỘI ĐỒNG THÀNH VIÊN
            ## CÔNG TY TNHH [P.1]

            Hôm nay, vào hồi …… giờ …… ngày ……/……/……, tại trụ sở công ty, Hội đồng thành viên tiến hành họp với các nội dung sau:

            ## I. Thành phần tham dự

            [P.2]

            Tỷ lệ vốn góp tham dự: ………% — đủ điều kiện tiến hành họp theo Điều 58 Luật Doanh nghiệp 2020.

            - Chủ tọa: ……………………… — Thư ký: ………………………

            ## II. Nội dung và kết quả biểu quyết

            [P.3]

            | Nội dung | Tán thành | Không tán thành | Kết quả |
            |---|---|---|---|
            | Theo danh sách trên | ……% | ……% | ☐ Thông qua / ☐ Không thông qua |

            Cuộc họp kết thúc vào hồi …… giờ …… cùng ngày. Biên bản được đọc lại, các thành viên nhất trí ký xác nhận.

            | THƯ KÝ | CHỦ TỌA |
            |---|---|
            | *(Ký, ghi rõ họ tên)* | *(Ký, ghi rõ họ tên)* |

            [P.4]
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "ds_thanh_vien_table", true),
                ("P.3", "noi_dung_thay_doi", false), ("P.4", "ngay_thang", true))),

        new Spec(LegalFormScope.JointStock, "TBDK_BIENBAN_DHDCD", "BIÊN BẢN HỌP ĐẠI HỘI ĐỒNG CỔ ĐÔNG (CTCP)",
            DocumentKind.BienBan,
            Draft + QuocHieu + """
            # BIÊN BẢN HỌP ĐẠI HỘI ĐỒNG CỔ ĐÔNG
            ## CÔNG TY CỔ PHẦN [P.1]

            Hôm nay, vào hồi …… giờ …… ngày ……/……/……, tại ………………………, Đại hội đồng cổ đông tiến hành họp:

            ## I. Kiểm tra tư cách cổ đông và thành phần

            [P.2]

            Tổng số phiếu biểu quyết tham dự: ……………… — đạt ……% tổng số phiếu — đủ/không đủ điều kiện tiến hành theo Điều 145 Luật Doanh nghiệp 2020.

            ## II. Nội dung và kết quả biểu quyết

            [P.3]

            | Nội dung | Tán thành | Không tán thành | Kết quả |
            |---|---|---|---|
            | Theo danh sách trên | ……% | ……% | ☐ Thông qua / ☐ Không thông qua |

            Cuộc họp kết thúc vào hồi …… giờ …… cùng ngày.

            | THƯ KÝ | CHỦ TỌA ĐOÀN |
            |---|---|
            | *(Ký, ghi rõ họ tên)* | *(Ký, ghi rõ họ tên)* |

            [P.4]
            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "ds_codong_table", true),
                ("P.3", "noi_dung_thay_doi", false), ("P.4", "ngay_thang", true))),

        new Spec(LegalFormScope.TnhhOneMember | LegalFormScope.PrivateEnterprise, "TBDK_QUYETDINH_CSH", "QUYẾT ĐỊNH CỦA CHỦ SỞ HỮU (TNHH1/DNTN)",
            DocumentKind.BienBan,
            Draft + QuocHieu + """
            [P.4]

            # QUYẾT ĐỊNH
            **(V/v thay đổi nội dung đăng ký doanh nghiệp)**

            **CHỦ SỞ HỮU [P.1]**

            Căn cứ Luật Doanh nghiệp 2020; Căn cứ Điều lệ công ty; Xét nhu cầu hoạt động,

            ## QUYẾT ĐỊNH:

            **Điều 1.** [P.3]

            **Điều 2.** Giao người đại diện theo pháp luật thực hiện thủ tục thông báo thay đổi nội dung đăng ký doanh nghiệp với cơ quan đăng ký kinh doanh trong thời hạn 10 ngày kể từ ngày có thay đổi (Điều 56 NĐ 168/2025/NĐ-CP).

            **Điều 3.** Quyết định có hiệu lực kể từ ngày ký.

            | | CHỦ SỞ HỮU |
            |---|---|
            | | *(Ký, ghi rõ họ tên)* |
            | | [P.2] |

            """,
            Schema(("P.1", "ten_doanh_nghiep", true), ("P.2", "dai_dien_phap_luat", true),
                ("P.3", "noi_dung_thay_doi", false), ("P.4", "ngay_thang", true))),

        new Spec(LegalFormScope.Cooperative, "TBDK_BIENBAN_HTX", "BIÊN BẢN HỌP THÀNH VIÊN HỢP TÁC XÃ",
            DocumentKind.BienBan,
            Draft + QuocHieu + """
            # BIÊN BẢN HỌP THÀNH VIÊN
            ## HỢP TÁC XÃ [P.1]

            Hôm nay, vào hồi …… giờ …… ngày ……/……/……, tại ………………………, các thành viên hợp tác xã tiến hành họp:

            ## I. Thành phần tham dự

            [P.2]

            Số thành viên tham dự: ………/……… — đủ tỷ lệ theo điều lệ và Luật Hợp tác xã 2023.

            ## II. Nội dung và kết quả biểu quyết

            [P.3]

            | Nội dung | Tán thành | Kết quả |
            |---|---|---|
            | Theo danh sách trên | ……% | ☐ Thông qua / ☐ Không thông qua |

            *(Nguyên tắc biểu quyết: mỗi thành viên chính thức một phiếu — không tính theo vốn góp.)*

            | THƯ KÝ | CHỦ TỌA |
            |---|---|
            | *(Ký, ghi rõ họ tên)* | *(Ký, ghi rõ họ tên)* |

            [P.4]
            """,
            Schema(("P.1", "ten_hop_tac_xa", true), ("P.2", "ds_thanh_vien_htx_table", true),
                ("P.3", "noi_dung_thay_doi", false), ("P.4", "ngay_thang", true))),

        // ══════════════════════════════════════════════════════════════════
        // HỘ KINH DOANH — Mẫu Phụ lục II TT 68/2025/TT-BTC
        // ══════════════════════════════════════════════════════════════════
        new Spec(LegalFormScope.HouseholdBusiness, "HKD_GIAYDENNGHI",
            "GIẤY ĐỀ NGHỊ ĐĂNG KÝ HỘ KINH DOANH (Mẫu 1 Phụ lục II TT 68/2025)",
            DocumentKind.GiayDeNghiDangKy,
            Draft + QuocHieu + """
            [P.NGAYTHANG]

            # GIẤY ĐỀ NGHỊ ĐĂNG KÝ HỘ KINH DOANH

            **Kính gửi:** Cơ quan đăng ký kinh doanh cấp xã — Ủy ban nhân dân xã/phường/đặc khu nơi đặt trụ sở

            Tôi là (ghi họ tên bằng chữ in hoa): **[P.1]**

            Sinh ngày: ……/……/………    Giới tính: ………………

            Số định danh cá nhân: …………………………………

            Điện thoại (nếu có): [P.2]    Thư điện tử (nếu có): [P.3]

            *(Trường hợp việc kết nối với Cơ sở dữ liệu quốc gia về dân cư bị gián đoạn: kê khai thêm dân tộc, quốc tịch, nơi thường trú, nơi ở hiện tại.)*

            **Đăng ký hộ kinh doanh do tôi là chủ hộ với các nội dung sau:**

            **1. Tên hộ kinh doanh:**

            - Tên viết bằng tiếng Việt (ghi bằng chữ in hoa): **[P.4]**
            - Tên viết bằng tiếng nước ngoài (nếu có): …………………………………
            - Tên viết tắt (nếu có): …………………………………

            **2. Trụ sở của hộ kinh doanh:**

            [P.5]

            Điện thoại: [P.2]    Thư điện tử: [P.3]

            ☐ Không kinh doanh tại trụ sở *(đánh dấu X nếu hộ kinh doanh không có địa điểm kinh doanh cố định)*

            **3. Ngành, nghề kinh doanh** *(ghi mã ngành cấp 4 Hệ thống ngành kinh doanh Việt Nam)*:

            [P.6]

            **4. Vốn kinh doanh:** ……………………… đồng *(bằng chữ: ……………………………………)*

            **5. Thông tin đăng ký thuế:**

            - Địa chỉ nhận thông báo thuế *(chỉ kê nếu khác trụ sở)*: …………………………………
            - Ngày bắt đầu hoạt động *(nếu không phải ngày cấp GCN)*: ……/……/………
            - Tổng số lao động (dự kiến): ……………
            - Phương pháp tính thuế GTGT: ☐ Phương pháp kê khai    ☐ Phương pháp khoán

            **6. Chủ thể thành lập hộ kinh doanh:** ☐ Cá nhân    ☐ Các thành viên hộ gia đình

            **7. Thông tin các thành viên hộ gia đình cùng đăng ký** *(nếu có)*:

            [P.7]

            Tôi cam đoan thông tin trên là trung thực, chính xác và chịu trách nhiệm trước pháp luật.

            | | CHỦ HỘ KINH DOANH |
            |---|---|
            | | *(Ký, ghi rõ họ tên)* |
            | | [P.1] |

            """,
            Schema(("P.1", "chu_ho", true), ("P.2", "sdt_lien_he", false), ("P.3", "email_lien_he", false),
                ("P.4", "ten_ho_kinh_doanh", true), ("P.5", "dia_diem_kinh_doanh", true),
                ("P.6", "nganh_nghe_ds", true), ("P.7", "thanh_vien_ho_table", false))),

        new Spec(LegalFormScope.HouseholdBusiness, "HKD_BIENBAN_HOGIADINH",
            "BIÊN BẢN HỌP THÀNH VIÊN HỘ GIA ĐÌNH (Mẫu Phụ lục II TT 68/2025)",
            DocumentKind.BienBan,
            Draft + QuocHieu + """
            # BIÊN BẢN HỌP THÀNH VIÊN HỘ GIA ĐÌNH
            ## (Về việc đăng ký hộ kinh doanh)

            Hôm nay, vào hồi …… giờ …… ngày ……/……/……, tại ………………………, các thành viên hộ gia đình tiến hành họp về việc đăng ký hộ kinh doanh "**[P.1]**".

            ## I. Thành phần tham dự

            [P.2]

            ## II. Nội dung đã thống nhất

            1. Nhất trí thành lập và đăng ký hộ kinh doanh "**[P.1]**";
            2. Nhất trí cử ông/bà ……………………… làm **chủ hộ kinh doanh** — đại diện hộ kinh doanh trong các quan hệ pháp luật và chịu trách nhiệm về nghĩa vụ của hộ kinh doanh;
            3. Các thành viên hộ gia đình cùng chịu trách nhiệm bằng toàn bộ tài sản của mình đối với nghĩa vụ phát sinh từ hoạt động của hộ kinh doanh.

            ## III. Biểu quyết

            Tỷ lệ tán thành: 100% thành viên tham dự.

            Biên bản kết thúc vào hồi …… giờ …… cùng ngày, được đọc lại cho các thành viên cùng nghe và ký xác nhận.

            | THƯ KÝ | CHỦ TỌA | CÁC THÀNH VIÊN HỘ GIA ĐÌNH |
            |---|---|---|
            | *(Ký, họ tên)* | *(Ký, họ tên)* | *(Ký, họ tên từng người)* |

            [P.3]
            """,
            Schema(("P.1", "ten_ho_kinh_doanh", true), ("P.2", "thanh_vien_ho_table", true),
                ("P.3", "ngay_thang", true))),

        new Spec(LegalFormScope.HouseholdBusiness, "HKD_UYQUYEN_CHUHO",
            "VĂN BẢN CỬ LÀM CHỦ HỘ / ỦY QUYỀN NỘP HỒ SƠ",
            DocumentKind.GiayUyQuyen,
            Draft + QuocHieu + """
            [P.4]

            # VĂN BẢN CỬ LÀM CHỦ HỘ KINH DOANH

            Các thành viên hộ gia đình (theo biên bản họp kèm theo) nhất trí cử ông/bà **[P.1]** làm **chủ hộ kinh doanh "[P.2]"** — đại diện hộ kinh doanh trong các giao dịch và thực hiện mọi thủ tục pháp lý liên quan.

            ## Ủy quyền thực hiện thủ tục (nếu có)

            Chủ hộ ủy quyền cho: [P.3] — thực hiện nộp hồ sơ đăng ký, bổ sung/sửa đổi theo yêu cầu và nhận kết quả. Người được ủy quyền không được ủy quyền lại; giấy ủy quyền có hiệu lực đến khi hoàn thành việc ủy quyền.

            | NGƯỜI ĐƯỢC ỦY QUYỀN | CHỦ HỘ / CÁC THÀNH VIÊN |
            |---|---|
            | *(Ký, ghi rõ họ tên)* | *(Ký, ghi rõ họ tên)* |

            """,
            Schema(("P.1", "chu_ho", true), ("P.2", "ten_ho_kinh_doanh", true),
                ("P.3", "nguoi_uy_quyen", false), ("P.4", "ngay_thang", true))),

        // ══════════════════════════════════════════════════════════════════
        // HỢP TÁC XÃ — Luật HTX 17/2023 + TT 09/2024/TT-BKHĐT + NĐ 295/2026
        // ══════════════════════════════════════════════════════════════════
        new Spec(LegalFormScope.Cooperative, "HTX_GIAYDENNGHI",
            "GIẤY ĐỀ NGHỊ ĐĂNG KÝ THÀNH LẬP HỢP TÁC XÃ (TT 09/2024/TT-BKHĐT + NĐ 295/2026)",
            DocumentKind.GiayDeNghiDangKy,
            Draft + QuocHieu + """
            [P.NGAYTHANG]

            # GIẤY ĐỀ NGHỊ ĐĂNG KÝ THÀNH LẬP HỢP TÁC XÃ

            **Kính gửi:** Cơ quan đăng ký kinh doanh cấp tỉnh — Phòng Đăng ký kinh doanh, Sở Tài chính

            Tôi là (ghi họ tên bằng chữ in hoa): **[P.1]**

            Ngày, tháng, năm sinh: ……/……/………    Giới tính: ………………

            Số định danh cá nhân: …………………………………

            Điện thoại: [P.2]    Thư điện tử: [P.3]

            **Được sự ủy quyền/đại diện các thành viên thành lập, đăng ký hợp tác xã với các nội dung sau:**

            **1. Tên hợp tác xã:**

            - Tên viết bằng tiếng Việt (ghi bằng chữ in hoa): **[P.4]**
            - Tên viết tắt (nếu có): …………………………………

            **2. Trụ sở chính:**

            [P.5]

            Điện thoại: [P.2]    Thư điện tử: [P.3]    Website (nếu có): ………………………

            **3. Ngành, nghề, lĩnh vực hoạt động** *(mã ngành cấp 4)*:

            [P.6]

            **4. Vốn điều lệ (dự kiến):** ……………………… đồng *(bằng chữ: ……………………………)*

            **5. Số thành viên thành lập:** [P.7] thành viên chính thức *(tối thiểu 05 theo khoản 7 Điều 4 Luật Hợp tác xã 2023)*

            **6. Người đại diện theo pháp luật:**

            | TT | Nội dung | Kê khai |
            |---|---|---|
            | 1 | Họ và tên (chữ in hoa) | **[P.1]** |
            | 2 | Chức danh | Chủ tịch Hội đồng quản trị |
            | 3 | Ngày, tháng, năm sinh | ……/……/……… |
            | 4 | Số định danh cá nhân | …………………………… |
            | 5 | Nơi thường trú | ……………………………………… |
            | 6 | Địa chỉ liên lạc | ……………………………………… |

            **7. Hồ sơ kèm theo:**

            - Điều lệ hợp tác xã;
            - Nghị quyết hội nghị thành lập;
            - Danh sách thành viên chính thức, thành viên liên kết góp vốn (nếu có);
            - Danh sách, số định danh cá nhân của người đại diện theo pháp luật;
            - Chương trình dự kiến hoạt động.

            Tôi cam đoan thông tin kê khai trên là trung thực, chính xác và chịu trách nhiệm trước pháp luật.

            | | NGƯỜI ĐẠI DIỆN CÁC THÀNH VIÊN THÀNH LẬP |
            |---|---|
            | | *(Ký, ghi rõ họ tên)* |
            | | [P.1] |

            """,
            Schema(("P.1", "dai_dien_phap_luat", true), ("P.2", "sdt_lien_he", false),
                ("P.3", "email_lien_he", false), ("P.4", "ten_hop_tac_xa", true),
                ("P.5", "tru_so", true), ("P.6", "nganh_nghe_ds", true), ("P.7", "so_thanh_vien", true))),

        new Spec(LegalFormScope.Cooperative, "HTX_DIEULE", "ĐIỀU LỆ HỢP TÁC XÃ",
            DocumentKind.DieuLe,
            Draft + QuocHieu + """
            # ĐIỀU LỆ HỢP TÁC XÃ [P.1]

            *(Thông qua tại Hội nghị thành lập ngày ……/……/…… — soạn theo nội dung bắt buộc tại Điều 40 Luật Hợp tác xã 2023)*

            ## Chương I. TÊN GỌI, MỤC TIÊU, NGÀNH NGHỀ

            ### Điều 1. Tên, trụ sở, biểu tượng

            1. Tên hợp tác xã: **[P.1]**
            2. Trụ sở chính: [P.2]
            3. Biểu tượng: ……………………… *(nếu có)*
            4. Tư cách pháp nhân kể từ ngày được cấp Giấy chứng nhận đăng ký hợp tác xã.

            ### Điều 2. Mục tiêu và ngành, nghề kinh doanh

            1. Mục tiêu: tự nguyện cùng góp vốn, góp sức lao động, liên kết hỗ trợ lẫn nhau trong sản xuất kinh doanh, tạo việc làm và nâng cao thu nhập của thành viên theo nguyên tắc tự chủ, tự chịu trách nhiệm, bình đẳng, dân chủ (Điều 3 Luật Hợp tác xã 2023).
            2. Ngành, nghề kinh doanh:

            [P.3]

            ## Chương II. THÀNH VIÊN

            ### Điều 3. Điều kiện, thủ tục kết nạp thành viên

            1. Cá nhân/tổ chức tự nguyện, đủ năng lực hành vi dân sự, cam kết tuân thủ điều lệ được kết nạp khi có đơn/văn bản đề nghị và Hội đồng quản trị xem xét chấp thuận.
            2. Thành viên chính thức góp vốn và sử dụng sản phẩm, dịch vụ hoặc góp sức lao động của hợp tác xã; thành viên liên kết chỉ góp vốn (nếu có).
            3. Hợp tác xã thành lập với tối thiểu 05 thành viên chính thức (khoản 7 Điều 4 Luật Hợp tác xã 2023). Danh sách thành viên thành lập:

            [P.4]

            ### Điều 4. Chấm dứt tư cách thành viên

            Tư cách thành viên chấm dứt khi: tự nguyện xin ra và được chấp thuận; bị khai trừ khi vi phạm nghiêm trọng điều lệ hoặc không thực hiện nghĩa vụ; chết/mất tích/mất năng lực; thành viên chính thức không còn đáp ứng mức sử dụng sản phẩm/dịch vụ tối thiểu: ……………… *(ghi cụ thể)* trong thời gian …… tháng liên tục. Thủ tục và quyền lợi tài sản khi chấm dứt theo Điều 20–21 Luật Hợp tác xã 2023.

            ### Điều 5. Quyền và nghĩa vụ của thành viên

            Quyền: tham dự và biểu quyết tại Đại hội thành viên theo nguyên tắc **mỗi thành viên chính thức một phiếu** (thành viên liên kết góp vốn có thể nhiều hơn theo vốn góp nhưng không vượt tỷ lệ điều lệ quy định); ứng cử, đề cử, bầu cử; hưởng lợi ích phân phối; ưu tiên sử dụng sản phẩm dịch vụ; được hỗ trợ, đào tạo, thông tin. Nghĩa vụ: tuân thủ điều lệ, nghị quyết; góp vốn đủ, đúng hạn; thực hiện giao dịch với hợp tác xã theo cam kết; bảo vệ tài sản chung (Điều 17–19).

            ## Chương III. TỔ CHỨC QUẢN TRỊ

            ### Điều 6. Cơ cấu tổ chức quản trị

            Hợp tác xã áp dụng mô hình: **Đại hội thành viên — Hội đồng quản trị — Giám đốc — Ban kiểm soát** *(mô hình rút gọn không bắt buộc HĐQT nếu dưới 20 thành viên — khoản 2 Điều 53; ghi chọn lại cho phù hợp trước khi in)*.

            ### Điều 7. Đại hội thành viên

            Là cơ quan quyết định cao nhất; họp thường niên ít nhất 01 lần/năm; quyết định thông qua điều lệ, chiến lược, bầu/bãi nhiệm HĐQT, Ban kiểm soát, phân phối thu nhập, tổ chức lại, giải thể. Nghị quyết thông qua khi được ít nhất **75% tổng số phiếu** của thành viên dự họp tán thành đối với nội dung quan trọng theo Điều 58; nội dung khác 50% trở lên. Điều kiện tiến hành họp: ít nhất 50% tổng số thành viên chính thức dự họp.

            ### Điều 8. Hội đồng quản trị, Chủ tịch, Giám đốc

            HĐQT gồm từ 03–05 thành viên do Đại hội bầu, nhiệm kỳ 05 năm; quản trị giữa hai kỳ đại hội. Chủ tịch HĐQT do HĐQT bầu. Giám đốc do HĐQT bổ nhiệm/thuê điều hành (Điều 64–69).

            ### Điều 9. Người đại diện theo pháp luật

            **[P.5]** — Chủ tịch Hội đồng quản trị — là người đại diện theo pháp luật của hợp tác xã theo Điều 14 Luật Hợp tác xã 2023.

            ### Điều 10. Ban kiểm soát / Kiểm soát viên

            Ban kiểm soát 03–05 thành viên do Đại hội bầu; giám sát HĐQT, Giám đốc, báo cáo tài chính; không được là thành viên HĐQT, Giám đốc (Điều 70–72).

            ## Chương IV. VỐN, TÀI SẢN, TÀI CHÍNH

            ### Điều 11. Vốn điều lệ và vốn góp của thành viên

            1. Vốn điều lệ (dự kiến): ……………………… đồng.
            2. Mức vốn góp tối thiểu của thành viên chính thức: ……………… đồng; tối đa không vượt quá 20% tổng vốn góp của một cá nhân (trừ quy định khác); hình thức góp: tiền/tài sản; thời hạn góp: ………………
            3. Tăng, giảm vốn điều lệ do Đại hội thành viên quyết định; tài sản góp vốn định giá theo nguyên tắc thỏa thuận/định giá độc lập theo Điều 35.

            ### Điều 12. Trả lại phần vốn góp khi chấm dứt tư cách thành viên

            Thành viên chấm dứt tư cách được trả lại phần vốn góp sau khi trừ các khoản nợ và tổn thất theo tỷ lệ quy định tại Điều 21 Luật Hợp tác xã 2023.

            ### Điều 13. Giao dịch nội bộ

            Tỷ lệ giá trị giao dịch nội bộ tối thiểu giữa hợp tác xã với thành viên: ……% tổng giá trị giao dịch/năm.

            ### Điều 14. Lập quỹ và phân phối thu nhập

            Thu nhập sau khi bù lỗ, nộp thuế được phân phối: trích tối thiểu **05% vào quỹ đầu tư phát triển**; quỹ dự phòng tài chính; quỹ phúc lợi; phần còn lại chia cho thành viên **theo mức độ sử dụng sản phẩm/dịch vụ và góp sức lao động** là chính, phần theo vốn góp không vượt quá tỷ lệ do đại hội quyết định (Điều 81–82 Luật Hợp tác xã 2023).

            ### Điều 15. Quản lý tài chính, xử lý lỗ

            Kế toán theo chế độ kế toán hợp tác xã; báo cáo tài chính công khai với thành viên; lỗ xử lý bằng quỹ dự phòng tài chính trước, phần còn lại phân bổ theo điều lệ.

            ## Chương V. TỔ CHỨC LẠI, GIẢI THỂ, THI HÀNH

            ### Điều 16. Chia, tách, hợp nhất, chuyển đổi, giải thể

            Thực hiện theo nghị quyết Đại hội thành viên và Chương VII Luật Hợp tác xã 2023 cùng NĐ 295/2026/NĐ-CP.

            ### Điều 17. Sửa đổi, bổ sung điều lệ — thi hành

            Việc sửa đổi, bổ sung điều lệ do Đại hội thành viên quyết định. Điều lệ có hiệu lực kể từ ngày Hội nghị thành lập thông qua; vấn đề chưa quy định áp dụng Luật Hợp tác xã 2023 và pháp luật liên quan.

            | | CHỦ TỊCH HỘI ĐỒNG QUẢN TRỊ |
            |---|---|
            | | *(Ký, ghi rõ họ tên)* |
            | | [P.5] |

            """,
            Schema(("P.1", "ten_hop_tac_xa", true), ("P.2", "tru_so", true),
                ("P.3", "nganh_nghe_ds", true), ("P.4", "ds_thanh_vien_htx_table", true),
                ("P.5", "dai_dien_phap_luat", true))),

        new Spec(LegalFormScope.Cooperative, "HTX_DS_THANHVIEN", "DANH SÁCH THÀNH VIÊN THÀNH LẬP HTX",
            DocumentKind.DanhSachChuThe,
            Draft + QuocHieu + """
            # DANH SÁCH THÀNH VIÊN CHÍNH THỨC THÀNH LẬP
            ## HỢP TÁC XÃ [P.1]

            *(Kèm theo Giấy đề nghị đăng ký thành lập hợp tác xã — TT 09/2024/TT-BKHĐT)*

            [P.2]

            **Ghi chú kê khai:** mỗi thành viên kê đầy đủ: họ tên, ngày sinh, số định danh cá nhân, nơi thường trú/địa chỉ liên lạc, vốn góp cam kết và thời hạn góp, chữ ký của thành viên. Trường chưa có trong bảng: bổ sung tay trước khi nộp.

            **Danh sách thành viên liên kết góp vốn (nếu có):** ………………………………………

            [P.3]

            | NGƯỜI LẬP DANH SÁCH | NGƯỜI ĐẠI DIỆN CÁC THÀNH VIÊN THÀNH LẬP |
            |---|---|
            | *(Ký, ghi rõ họ tên)* | *(Ký, ghi rõ họ tên)* |

            """,
            Schema(("P.1", "ten_hop_tac_xa", true), ("P.2", "ds_thanh_vien_htx_table", true),
                ("P.3", "ngay_thang", true))),

        new Spec(LegalFormScope.Cooperative, "HTX_BIENBAN_THANHLAP", "NGHỊ QUYẾT HỘI NGHỊ THÀNH LẬP HỢP TÁC XÃ (kèm biên bản)",
            DocumentKind.BienBan,
            Draft + QuocHieu + """
            # NGHỊ QUYẾT HỘI NGHỊ THÀNH LẬP
            # HỢP TÁC XÃ [P.1]

            Hôm nay, vào hồi …… giờ …… ngày ……/……/……, tại ………………………, các thành viên dự kiến của hợp tác xã tiến hành Hội nghị thành lập.

            ## I. Thành phần tham dự

            [P.2]

            Số thành viên tham dự: ……… — đạt 100% thành viên dự kiến thành lập, đủ điều kiện tiến hành.

            - Chủ tọa: ……………………… — Thư ký: ………………………

            ## II. Nội dung đã biểu quyết và thống nhất

            Hội nghị đã biểu quyết theo nguyên tắc mỗi thành viên một phiếu và nhất trí **100%** các nội dung sau:

            1. **Thành lập hợp tác xã** với tên "**[P.1]**";
            2. **Thông qua Điều lệ** hợp tác xã (bản đầy đủ kèm theo);
            3. **Thống nhất chương trình dự kiến hoạt động** của hợp tác xã;
            4. **Bầu Hội đồng quản trị** nhiệm kỳ đầu gồm …… người; bầu ông/bà ……………………… làm **Chủ tịch Hội đồng quản trị**;
            5. **Bầu Ban kiểm soát/Kiểm soát viên** (nếu có): ………………………;
            6. **Cử ông/bà [P.3] làm người đại diện theo pháp luật** và là người liên hệ thực hiện thủ tục đăng ký thành lập với cơ quan đăng ký kinh doanh;
            7. Thống nhất mức vốn góp và cam kết góp vốn của từng thành viên theo danh sách kèm theo.

            ## III. Thi hành

            Nghị quyết có hiệu lực kể từ ngày thông qua. Các thành viên cam kết thực hiện nghiêm túc nghị quyết và điều lệ.

            Hội nghị kết thúc vào hồi …… giờ …… cùng ngày. Nghị quyết (kèm biên bản) được đọc lại, các thành viên cùng ký xác nhận.

            | THƯ KÝ | CHỦ TỌA | CÁC THÀNH VIÊN THÀNH LẬP |
            |---|---|---|
            | *(Ký, họ tên)* | *(Ký, họ tên)* | *(Ký đủ từng người)* |

            [P.4]
            """,
            Schema(("P.1", "ten_hop_tac_xa", true), ("P.2", "ds_thanh_vien_htx_table", true),
                ("P.3", "dai_dien_phap_luat", true), ("P.4", "ngay_thang", true))),

        new Spec(LegalFormScope.Cooperative, "HTX_CHUONGTRINH_HD", "CHƯƠNG TRÌNH DỰ KIẾN HOẠT ĐỘNG HTX",
            DocumentKind.ChuongTrinhHoatDong,
            Draft + QuocHieu + """
            # CHƯƠNG TRÌNH DỰ KIẾN HOẠT ĐỘNG
            # HỢP TÁC XÃ [P.1]

            *(Thuyết minh kèm hồ sơ đăng ký thành lập — thể hiện tính khả thi và lợi ích của thành viên theo Điều 30 Luật Hợp tác xã 2023)*

            ## 1. Tổng quan

            - Số thành viên thành lập: **[P.2]** thành viên chính thức
            - Lĩnh vực hoạt động chính: [P.3]

            ## 2. Sản phẩm, dịch vụ và thị trường

            [P.4]

            ## 3. Kế hoạch 03 năm đầu

            | Nội dung | Năm 1 | Năm 2 | Năm 3 |
            |---|---|---|---|
            | Doanh thu dự kiến (đồng) | ……………… | ……………… | ……………… |
            | Số thành viên mục tiêu | ……… | ……… | ……… |
            | Việc làm tạo ra (người) | ……… | ……… | ……… |
            | Giao dịch nội bộ mục tiêu (%) | ……… | ……… | ……… |

            ## 4. Lợi ích của thành viên

            - Tăng thu nhập nhờ liên kết, giảm chi phí đầu vào, tăng sức mạnh thương lượng đầu ra;
            - Được hỗ trợ kỹ thuật, đào tạo, tiếp cận vốn và thị trường;
            - Phân phối thu nhập theo mức độ sử dụng sản phẩm/dịch vụ và góp sức lao động theo điều lệ.

            ## 5. Nguồn lực và rủi ro

            Nguồn vốn: vốn góp thành viên + huy động hợp pháp khác. Rủi ro chính và giảm thiểu: …………………………………………………………

            | | NGƯỜI ĐẠI DIỆN CÁC THÀNH VIÊN THÀNH LẬP |
            |---|---|
            | | *(Ký, ghi rõ họ tên)* |

            """,
            Schema(("P.1", "ten_hop_tac_xa", true), ("P.2", "so_thanh_vien", true),
                ("P.3", "nganh_nghe_ds", true), ("P.4", "chuong_trinh_hd", false))),

        // ══════════════════════════════════════════════════════════════════
        // Nội bộ
        // ══════════════════════════════════════════════════════════════════
        new Spec(LegalFormScope.All, "HD_NOP", "HƯỚNG DẪN NỘP HỒ SƠ (tài liệu nội bộ đội dịch vụ)",
            DocumentKind.HuongDanNop,
            Draft + """
            # CHECKLIST NỘP HỒ SƠ — TÀI LIỆU NỘI BỘ

            > Hướng dẫn chi tiết sinh động theo case qua `BuildSubmissionGuide` — file này là khung in chung.

            ## Trước khi nộp
            - [ ] Kiểm tra đủ giấy tờ định danh (CCCD/CMND bản sao công chứng)
            - [ ] Đối chiếu tên/địa chỉ/ngành nghề trên bộ mẫu với hồ sơ gốc
            - [ ] Điền tay các trường còn để trống "…………" trên bản in (ngày sinh, số định danh, quê quán...)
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
    /// mẫu đã có: cập nhật biểu mẫu = Spec sửa + bump SeedVersion + seed lại có chủ đích.
    /// v1 (sample cũ) vẫn tồn tại trong DB nhưng query render lấy version cao nhất
    /// (DocumentTemplateService OrderByDescending Version) nên v2 tự thay thế.
    /// </summary>
    public static async Task<int> EnsureSeededAsync(IVanAnDbContext db, CancellationToken ct = default)
    {
        var existing = await db.DocumentTemplates.IgnoreQueryFilters()
            .Where(t => t.IsPlatformDefault)
            .ToListAsync(ct);
        var missing = All
            .Where(s => !existing.Any(e => e.Code == s.Code && e.Version == SeedVersion))
            .Select(s => new DocumentTemplate(
                TenantId.Empty, s.Code, s.Name, s.Kind,
                version: SeedVersion, new DateTime(2026, 1, 1), HtxSector.Common, parentCode: null,
                s.BodyMarkdown, s.ParamSchemaJson, s.Scope, isPlatformDefault: true))
            .ToList();
        db.DocumentTemplates.AddRange(missing);

        var touched = missing.Count;
        foreach (var tpl in existing)
        {
            var spec = All.FirstOrDefault(s => s.Code == tpl.Code && tpl.Version == SeedVersion);
            if (spec is not null && tpl.Scope != spec.Scope) { tpl.SetScope(spec.Scope); touched++; }
        }

        // BR-12: deactivate version cũ của mã đã có bản SeedVersion — render/list lấy
        // version cao nhất nhưng dropdown sẽ duplicate nếu bản cũ vẫn active.
        var codesAtSeedVersion = existing.Where(e => e.Version == SeedVersion).Select(e => e.Code)
            .Concat(missing.Select(m => m.Code))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var tpl in existing)
        {
            if (tpl.IsActive && tpl.Version < SeedVersion && codesAtSeedVersion.Contains(tpl.Code))
            {
                tpl.SetActive(false);
                touched++;
            }
        }

        if (touched == 0) return 0;
        await db.SaveChangesAsync(ct);
        return touched;
    }
}
