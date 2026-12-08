# D1 — HỢP ĐỒNG CUNG CẤP DỊCH VỤ PHẦN MỀM (SaaS) — MẪU DRAFT

> Bản draft phục vụ review luật sư — task B1 (pilot kit G0).
> Dùng cho: cửa hàng lẻ (Shop Solo/Pro) và HTX/HTX-cell ký hợp đồng tenant.
> Mọi con số đánh dấu `[đề xuất]` = chờ luật sư/kế toán chốt.

---

## ĐIỀU 1 — CÁC BÊN

**Bên A (Nhà cung cấp):** Công ty [tên pháp nhân Vạn An] — MST [___] — đại diện [___].

**Bên B (Khách hàng):** [Tên cửa hàng / Hợp tác xã ___] — MST/MSHTX [___] — đại diện [___].

**Phụ lục kèm:** PL-01 Phạm vi dịch vụ & SLA · PL-02 Bảng giá · PL-03 Phụ lục quản trị HTX (chỉ khi Bên B là HTX — xem §6).

## ĐIỀU 2 — PHẠM VI DỊCH VỤ

Bên A cung cấp nền tảng phần mềm dạng dịch vụ (SaaS) gồm các module theo gói Bên B đăng ký:

| Gói | Module chính |
|---|---|
| Shop Solo | POS/bán hàng, danh mục, đơn, báo cáo cơ bản, cửa hàng online (KhachLink tenant) |
| Shop Pro | Solo + kế toán hộ kinh doanh (sổ sách TT 71/2025), hóa đơn điện tử (NĐ 123/2020, TT 78/2021) |
| HTX Cell | Pro + module HTX: sổ vốn thành viên, quản trị (nhiệm kỳ/chức danh), phân loại giao dịch nội bộ/ngoại, patronage, quỹ chung, nghị quyết phân phối, phân phối có duyệt (4-eyes), phiếu chi, khấu trừ TNCN, member statement |

Dịch vụ KHÔNG bao gồm (trừ khi phụ lục riêng): tư vấn pháp lý/kế toán, kê khai thuế thay Bên B, nghĩa vụ chứng từ của Bên B, chi trả/ví điện tử, trung gian thanh toán.

## ĐIỀU 3 — PHÍ VÀ THANH TOÁN

1. Phí định kỳ theo PL-02: Solo [100.000–300.000đ]/tháng `[đề xuất]`; Pro [___]; HTX Cell [3.000.000–5.000.000đ]/tháng `[đề xuất]`.
2. Thanh toán trước [hàng tháng/quý]. Quá hạn [15] ngày → quyền tạm ngưng dịch vụ sau khi thông báo.
3. Phí không bao gồm: thuế/chứng từ phát sinh từ hoạt động kinh doanh của Bên B, phí đối tác bên thứ ba (VD: nhà cung cấp HĐĐT, cổng thanh toán khi tích hợp).

## ĐIỀU 4 — DỮ LIỆU, DATA-PORTABILITY VÀ EXIT

1. **Dữ liệu của Bên B:** đơn hàng, danh mục hàng, doanh thu, công nợ, sổ sách kế toán, dữ liệu thành viên HTX — **thuộc sở hữu Bên B**. Bên A được xử lý để cung cấp dịch vụ, không dùng cho mục đích khác trừ khi có đồng ý.
2. **Dữ liệu khách hàng cuối (end-customer):** định danh + lịch sử tiêu dùng **xuyên cửa hàng** trên nền tảng thuộc quản lý của nền tảng; dữ liệu riêng của gian hàng Bên B thuộc Bên B. Việc xử lý tuân thủ NĐ 13/2023/NĐ-CP về bảo vệ dữ liệu cá nhân; việc chuyển dữ liệu cá nhân cho bên thứ ba cần đồng ý của chủ thể dữ liệu trừ ngoại lệ luật định.
3. **Xuất dữ liệu (data-portability):** khi chấm dứt hợp đồng, Bên A xuất dữ liệu của Bên B dạng có cấu trúc (CSV/Excel hoặc API xuất) trong vòng **[90] ngày** `[đề xuất]` kể từ ngày chấm dứt. Sau hạn đó Bên A được xóa dữ liệu Bên B khỏi hệ thống (trừ dữ liệu phải lưu theo luật: chứng từ kế toán, hóa đơn).
4. **Không lock-in cấu trúc:** dữ liệu xuất phải đọc được bằng công cụ phổ thông, không yêu cầu mua license riêng.

## ĐIỀU 5 — SLA CƠ BẢN (PL-01)

- Uptime mục tiêu: **[99,0]%**/tháng `[đề xuất]` (không tính bảo trì định kỳ đã báo trước ≥48h).
- Backup dữ liệu: định kỳ **[hàng ngày]**, lưu **[30] ngày** `[đề xuất]`.
- Kênh hỗ trợ: [email/Zalo/hotline] — phản hồi sự cố nghiêm trọng trong [4] giờ làm việc.
- Giới hạn trách nhiệm: Bên A không chịu trách nhiệm gián tiếp; trần bồi thường = [3] tháng phí dịch vụ `[đề xuất]`.

## ĐIỀU 6 — PHỤ LỤC QUẢN TRỊ HTX (PL-03 — chỉ khi Bên B là HTX)

1. **HTX đã có sẵn** ký dịch vụ như tenant thường: hợp đồng này + PL-03 (ma trận module HTX đã mô tả ở §2).
2. **HTX mới lập** (được kiến tạo qua chương trình hạt nhân): bổ sung cam kết — Bên A cung cấp công cụ ghi sổ/quy trình; **Bên B tự chịu trách nhiệm** về: tính hợp lệ nghị quyết ĐHĐT, số liệu nhập vào, kê khai thuế, lưu chứng từ gốc. Nền tảng là công cụ ghi chép, KHÔNG thay thế quyết định quản trị hay nghĩa vụ pháp lý của HTX.
3. Số liệu hệ thống (patronage, quỹ, phân phối) là **minh họa theo dữ liệu đầu vào**; con số chính thức là số trong nghị quyết/chứng từ do HTX phê duyệt.
4. Vai trò duyệt phân phối (maker/checker) do Bên B phân quyền; Bên A không đứng tên trong quyết định tài chính của Bên B.

## ĐIỀU 7 — CHẤM DỨT, BẢO MẬT, GIẢI QUYẾT TRANH CHẤP

1. Chấm dứt: mỗi bên được chấm dứt khi báo trước [30] ngày; hợp đồng không cam kết tối thiểu `[đề xuất]`.
2. Bảo mật: mỗi bên giữ bí mật dữ liệu thương mại của bên kia; nghĩa vụ tồn tại [2] năm sau chấm dứt.
3. Vi phạm bảo mật dữ liệu cá nhân: bên vi phạm chịu trách nhiệm theo NĐ 13/2023 và pháp luật liên quan.
4. Tranh chấp: ưu tiên thương lượng [30] ngày → Tòa án nơi Bên A đặt trụ sở `[đề xuất — cân nhắc trọng tài VIAC nếu muốn nhanh/kín]`.
5. Luật điều chỉnh: pháp luật Việt Nam.

---

### Checklist trước khi ký (cho sale/admin)
- [ ] Gói + phí khớp PL-02 · [ ] Tenant/domain đúng · [ ] Nếu HTX mới: đã kèm PL-03 + giải thích §6.2 · [ ] Mốc xuất dữ liệu 90 ngày đã nói rõ · [ ] Không cam kết tính năng chưa có (vd: auto-split payment — ghi "theo lộ trình")
