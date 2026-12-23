namespace VanAn.CoreHub.Services.BusinessRegistration;

/// <summary>
/// BR-10: nhãn tiếng Việt cho doc kind / dossier template code — hiển thị cho người dùng
/// thay mã hệ thống (vd "cccd_front" → "Ảnh CCCD/CMND mặt trước"). Fallback: trả về mã gốc.
/// </summary>
public static class DocKindLabels
{
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        // Doc kinds upload (BR-4 slots)
        ["cccd_front"] = "Ảnh CCCD/CMND mặt trước",
        ["cccd_back"] = "Ảnh CCCD/CMND mặt sau",
        ["chuong_trinh_hd"] = "Chương trình hoạt động dự kiến",
        ["khac_dau"] = "Giấy chứng nhận khắc dấu",
        ["treo_bien"] = "Ảnh treo biển hiệu",
        ["cks_token"] = "Chứng thư chữ ký số",
        ["tk_ngan_hang"] = "Xác nhận tài khoản ngân hàng",
        ["khai_thue_dau"] = "Tờ khai thuế ban đầu",
        ["gop_von_90n"] = "Chứng từ góp vốn (trong 90 ngày)",
        ["niem_yet_neu_du_dk"] = "Giấy tờ niêm yết (nếu đủ điều kiện)",
        ["other"] = "Giấy tờ khác",
        // Dossier templates — doanh nghiệp
        ["DKDN_GIAYDENNGHI_TNHH1"] = "Giấy đề nghị đăng ký doanh nghiệp (TNHH 1 thành viên)",
        ["DKDN_GIAYDENNGHI_TNHH2"] = "Giấy đề nghị đăng ký doanh nghiệp (TNHH 2+ thành viên)",
        ["DKDN_GIAYDENNGHI_CP"] = "Giấy đề nghị đăng ký doanh nghiệp (cổ phần)",
        ["DKDN_GIAYDENNGHI_DNTN"] = "Giấy đề nghị đăng ký doanh nghiệp (tư nhân)",
        ["DKDN_DIEULE_TNHH1"] = "Điều lệ công ty TNHH một thành viên",
        ["DKDN_DIEULE_TNHH2"] = "Điều lệ công ty TNHH hai thành viên trở lên",
        ["DKDN_DIEULE_CP"] = "Điều lệ công ty cổ phần",
        ["DKDN_DIEULE_DNTN"] = "Điều lệ doanh nghiệp tư nhân",
        ["DKDN_DS_CSHL"] = "Danh sách chủ sở hữu hưởng lợi",
        ["DKDN_DS_THANHVIEN"] = "Danh sách thành viên công ty",
        ["DKDN_DS_CODONG"] = "Danh sách cổ đông sáng lập",
        ["DKDN_UYQUYEN"] = "Giấy ủy quyền nộp hồ sơ",
        ["HD_NOP"] = "Hướng dẫn nộp hồ sơ",
        // Dossier templates — HKD
        ["HKD_GIAYDENNGHI"] = "Giấy đề nghị đăng ký hộ kinh doanh",
        ["HKD_BIENBAN_HOGIADINH"] = "Biên bản họp hộ gia đình",
        ["HKD_UYQUYEN_CHUHO"] = "Giấy ủy quyền cho chủ hộ",
        // Dossier templates — HTX
        ["HTX_GIAYDENNGHI"] = "Giấy đề nghị đăng ký thành lập hợp tác xã",
        ["HTX_DIEULE"] = "Điều lệ hợp tác xã",
        ["HTX_DS_THANHVIEN"] = "Danh sách thành viên hợp tác xã",
        ["HTX_BIENBAN_THANHLAP"] = "Biên bản họp thành lập hợp tác xã",
        ["HTX_CHUONGTRINH_HD"] = "Chương trình hoạt động của hợp tác xã",
    };

    public static string Label(string? kind)
        => !string.IsNullOrWhiteSpace(kind) && Labels.TryGetValue(kind, out var label) ? label : kind ?? "";
}
