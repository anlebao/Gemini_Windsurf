# Thể thức Văn bản Hành chính theo Nghị định 30/2020/NĐ-CP

> Nguồn: dự án vbc-official/vn-tmdt-compliance (MIT). Các số điều luật do tác giả gốc trích, chưa được đối chiếu với văn bản chính thức.

1. **Khổ giấy & Căn lề A4:** Trên `20mm`, Dưới `20mm`, Trái `30mm`, Phải `15mm`.
2. **Phông chữ & Đoạn văn:** `Times New Roman`, cỡ `13-14pt`, giãn dòng `1.35`, canh đều (`justify`), thụt đầu dòng `1.27cm`.
3. **Phần đầu văn bản (Bảng 2 cột không viền):**
   - Cột trái (42%): Tên tổ chức in hoa đậm `12pt`, gạch ngang ngắn dưới tên, dòng `Số: .../QĐ-...` (với Quyết định) hoặc `Số: .../TK-...` (với Tờ khai). *Lưu ý:* Quy định ban hành kèm theo Quyết định **không** đánh số ký hiệu riêng ở cột trái và **không** ghi ngày tháng ở cột phải, mà ghi dòng nghiêng dưới tiêu đề: *(Ban hành kèm theo Quyết định số ... ngày ... tháng ... năm ... của ...)*.
   - Cột phải (58%): `CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM` (`12pt` đậm, không xuống dòng) + `Độc lập - Tự do - Hạnh phúc` (`13pt` đậm, gạch chân) + Địa danh, ngày ... tháng ... năm ... (nghiêng).
4. **Đánh số trang:** Trang 1 không đánh số; từ trang 2 đánh số `2, 3, ...` cỡ `13pt` tại **giữa mép trên** (`~12mm` từ mép trên), không ghi chữ "Trang". Khi gộp nhiều văn bản vào 1 PDF, mỗi văn bản con giữ bộ số trang riêng bắt đầu lại từ trang 1.
5. **Khối chữ ký & Bảo toàn chữ ký số:** Đặt `page-break-inside: avoid` để chữ ký không bị cắt đôi hoặc rơi sang trang trắng riêng. Sau khi đã ký số bằng USB Token, tuyệt đối không chỉnh sửa hay ghép lại file PDF vì sẽ làm hỏng `/ByteRange`.

## Dùng script xuất hồ sơ

`scripts/build-dossier-pdfs.cjs` tạo Tờ khai Mẫu 01, Quyết định ban hành, 9 quy định theo thể thức trên, và bản gộp cho dòng 5 (05+08+09) và dòng 8 (Tờ khai + Quyết định + 08 + 09):

```
node scripts/build-dossier-pdfs.cjs --config tmdt-profile.json --out ho-so-tmdt [--channel chrome]
```

Cần `playwright` và `pdf-lib` cài trong thư mục đang đứng. Script cũng ghi bản HTML của từng quy định vào `ho-so-tmdt/web-html/` để đăng lên website.

Các mẫu trong `assets/templates/` viết cho doanh nghiệp bán dịch vụ hạ tầng số (CPU/RAM, SLA, hoá đơn GTGT). Sửa lại cho đúng ngành hàng thật trước khi xuất; đừng để nguyên những cam kết người bán không thực hiện được.
