---
name: thong-bao-website-bct
description: >-
  Hướng dẫn và làm cùng người dùng toàn bộ thủ tục thông báo website thương mại
  điện tử với Bộ Công Thương trên online.gov.vn: phân loại thủ tục, chuẩn bị tài
  khoản dichvucong.moit.gov.vn, bổ sung thông tin người bán và các trang chính sách
  trên website, kiểm tra website, tạo 8 file PDF đính kèm, điền form, xử lý khi hồ
  sơ bị trả về "Cần bổ sung thông tin", gắn logo "Đã thông báo" sau khi được xác
  nhận. Áp dụng cho cả cá nhân kinh doanh và doanh nghiệp. Dùng skill này bất cứ khi
  nào người dùng nhắc tới thông báo/đăng ký website với Bộ Công Thương, Sở Công
  Thương, online.gov.vn, logo "Đã thông báo" hay tích xanh, NĐ 248/2026, chính sách
  bắt buộc cho web bán hàng, hồ sơ TMĐT bị yêu cầu bổ sung, hoặc hỏi web có thanh
  toán online thì cần làm thủ tục gì, kể cả khi họ không gọi đúng tên thủ tục.
---

# Thông báo website TMĐT với Bộ Công Thương

Skill này đưa một website bán hàng của chính chủ (có đặt hàng hoặc thanh toán online) đến trạng thái "Đã xác nhận" trên online.gov.vn, rồi gắn logo "Đã thông báo" lên web.

Nó kết hợp hai nguồn:
- Quy trình thực tế đã làm cho dhigh.net: cá nhân kinh doanh, gửi hồ sơ, bị yêu cầu bổ sung một lần, được Sở Công Thương Nghệ An xác nhận ngày 17/12/2026, khoảng một tuần sau lần gửi đầu. Chi tiết ở `references/kinh-nghiem-thuc-te.md`.
- Bộ mẫu và hướng dẫn của dự án mã nguồn mở `vbc-official/vn-tmdt-compliance` (MIT): 9 mẫu chính sách, Tờ khai Mẫu 01, Quyết định ban hành, thể thức NĐ 30/2020, hồ sơ sàn trung gian.

Skill hỗ trợ kỹ thuật và soạn thảo, không thay thế tư vấn pháp lý. Các số điều luật trong tài liệu kèm theo lấy từ dự án gốc và chưa được đối chiếu với văn bản chính thức, nên khi người dùng cần trích dẫn chính xác, hãy khuyên họ đối chiếu văn bản gốc hoặc hỏi Sở Công Thương.

## Nguyên tắc khi làm thay người dùng

Thủ tục này gắn với danh tính pháp lý và trách nhiệm của người bán, nên có những việc chỉ người dùng được làm:

- **Đăng nhập:** người dùng tự đăng nhập VNeID hoặc tài khoản. Không nhập mật khẩu, mã OTP hay thông tin VNeID thay họ. Nếu trình duyệt bị đưa về trang đăng nhập, dừng lại và nhờ họ đăng nhập.
- **Gửi hồ sơ:** không bấm "Lưu & Gửi duyệt", "Gửi duyệt hồ sơ", "Đề nghị chấm dứt" hay ký số. Được bấm "Lưu nháp" hoặc "Lưu" khi người dùng đồng ý, vì chỉ lưu bản nháp.
- **Nội dung chính sách:** người bán chịu trách nhiệm về những gì công bố. Soạn nội dung từ thông tin thật của họ (giá, tài khoản, kênh hỗ trợ), không tự đặt ra cam kết như thời hạn hoàn tiền hay SLA mà họ chưa đồng ý. Chỗ nào chưa biết thì hỏi.
- **Dữ liệu cá nhân:** CCCD, giấy đăng ký kinh doanh, file hồ sơ là dữ liệu nhạy cảm. Không đưa vào repo công khai, không dán vào dịch vụ bên ngoài.
- **Logo:** chỉ gắn logo "Đã thông báo" sau khi hồ sơ có trạng thái "Đã xác nhận" và dùng đúng mã nhúng hệ thống cấp.

## Chọn lộ trình

Trước hết xác định loại thủ tục theo `references/phan-loai-thu-tuc.md`:
- Web chỉ giới thiệu, không đặt hàng online: không cần thông báo.
- Tự bán hàng hoặc dịch vụ của mình, có đặt hàng hoặc thanh toán online: **Thông báo**, gửi Sở Công Thương tỉnh. Skill này tập trung vào trường hợp này.
- Cho người khác mở gian hàng, bán hộ, giữ tiền hộ: **Đăng ký** sàn trung gian với Cục TMĐT và Kinh tế số. Đọc `references/san-trung-gian-mau02-05.md`, hồ sơ phức tạp hơn nhiều.

Với hồ sơ Thông báo, chọn một trong hai lộ trình làm tài liệu:

| | Lộ trình gọn (đã được duyệt thực tế) | Lộ trình đầy đủ (theo bộ mẫu VBC) |
|---|---|---|
| Hợp với | Cá nhân kinh doanh, hộ kinh doanh, web nhỏ | Doanh nghiệp, hoặc khi Sở địa phương đòi văn bản có thể thức |
| Chính sách | Các trang chính sách viết sẵn trên web | Bộ 9 quy định ban hành kèm Quyết định có số hiệu |
| 8 file PDF | Chụp trực tiếp các trang trên web (`scripts/capture-live-pages.cjs`) | Tạo từ mẫu theo thể thức NĐ 30/2020 (`scripts/build-dossier-pdfs.cjs`), có thể ký số |
| Ví dụ | dhigh.net, Sở Công Thương Nghệ An | Xem `references/ho-so-doanh-nghiep-nd30.md` |

Nếu người dùng là cá nhân và không có yêu cầu riêng, đề xuất lộ trình gọn. Yêu cầu của từng Sở có thể khác nhau, nên nói rõ rằng lộ trình gọn đã được duyệt ở Nghệ An, không phải bảo đảm cho mọi tỉnh.

## Quy trình

### 1. Tài khoản

Người dùng cần tài khoản trên https://dichvucong.moit.gov.vn (đăng nhập VNeID), hồ sơ doanh nghiệp hoặc cá nhân đầy đủ (với cá nhân: họ tên, ngày sinh, CCCD và ảnh CCCD, địa chỉ, điện thoại, email), đã đăng ký dịch vụ "Thủ tục thông báo, đăng ký TMĐT" và có trạng thái "Đã duyệt". Sau đó đăng nhập https://online.gov.vn để làm hồ sơ. Các lỗi đã gặp và cách xử lý nằm ở `references/dien-form-online-gov-vn.md`, mục Tài khoản.

### 2. Thu thập thông tin người bán

Ghi vào một file `tmdt-profile.json`, đặt ở ngoài repo công khai. Có hai mẫu:
- `assets/tmdt-profile.ca-nhan.sample.json` cho cá nhân
- `assets/tmdt-profile.doanh-nghiep.sample.json` cho doanh nghiệp

Lấy từ giấy tờ hoặc từ chính người dùng, không suy đoán: tên người bán, mã số thuế (cá nhân hiện dùng số CCCD 12 số), địa chỉ chính xác, điện thoại, email, tên miền, nhà cung cấp hosting, mô tả hàng hoá dịch vụ, bảng giá và giá đã gồm VAT hay chưa, tài khoản nhận tiền, giờ hỗ trợ, ngày dự kiến website chính thức hoạt động. Doanh nghiệp thêm số và ngày giấy ĐKDN, nơi cấp, chức danh người đại diện, số và ngày Quyết định ban hành quy định.

Kiểm tra: `python3 scripts/validate_profile.py tmdt-profile.json`

### 3. Hoàn thiện website trước khi nộp

Sở kiểm tra trực tiếp trên website, không chỉ đọc form. Đây là bước quyết định hồ sơ có bị trả về hay không. Danh sách đầy đủ và mức độ ưu tiên ở `references/chuan-bi-website.md`. Tóm tắt những gì Sở đã yêu cầu bổ sung với dhigh.net:

1. Chân trang của mọi trang ghi chủ sở hữu hoặc người đại diện, địa chỉ, số điện thoại, mã số thuế, email.
2. Một trang sản phẩm, dịch vụ và bảng giá chi tiết, giá bằng VNĐ.
3. Mỗi chính sách một trang riêng, có link ở chân trang: bảo mật, thanh toán, giao nhận, bảo hành, đổi trả và hoàn tiền. Cùng với điều khoản sử dụng, tiếp nhận khiếu nại, hỗ trợ.
4. Trang giới thiệu ghi ngày website chính thức hoạt động, khớp với ngày khai trong form.

Bán dịch vụ số vẫn cần chính sách giao nhận và bảo hành: ghi rõ giao qua mạng, không phí vận chuyển, bao lâu nhận được, lỗi thì xử lý thế nào.

Trong lúc chờ duyệt, nên tạm khoá chức năng mua hàng (ví dụ nút "Đang bảo trì" kèm một công tắc trong trang quản trị) để không bán khi chưa có kết quả.

Khi sửa code website, giữ thông tin người bán ở một chỗ duy nhất (một file cấu hình hoặc hằng số) để chân trang và các trang chính sách luôn khớp nhau. Mẫu nội dung chính sách nằm trong `assets/templates/` (viết cho doanh nghiệp bán dịch vụ hạ tầng số, cần sửa cho đúng ngành hàng); component chân trang React mẫu ở `assets/templates/TmdtLegalComponents.tsx`.

### 4. Kiểm tra website đang chạy

Sau khi deploy, chạy:

```
node scripts/audit-live-site.cjs --base https://ten-mien.vn --config tmdt-profile.json [--checkout /duong-dan-thanh-toan]
```

Script kiểm tra từng trang chính sách trả về 200 và có nội dung thật (không phải trang 404 của ứng dụng một trang), chân trang có đủ thông tin người bán, và trang thanh toán có ô tích đồng ý chưa được tích sẵn. Cần Node 18+ và `playwright` cài trong thư mục đang đứng (`npm i -D playwright`); nếu Playwright chưa tải trình duyệt thì thêm `--chrome "/đường/dẫn/Google Chrome"`. Sửa hết mục FAIL trước khi tạo PDF.

### 5. Tạo 8 file PDF đính kèm

Form có 8 dòng, mỗi dòng nhận một file PDF. Bảng ánh xạ dòng với trang web ở `references/dien-form-online-gov-vn.md`, mục File đính kèm.

- Lộ trình gọn: sửa `assets/dossier-map.sample.json` theo đường dẫn thật của web, rồi chạy
  `node scripts/capture-live-pages.cjs --base https://ten-mien.vn --map dossier-map.json --out ho-so-pdf`
  Script chụp từng trang thành PDF và gộp các trang cùng dòng thành một file (cần `playwright`, nên có `pdf-lib` để gộp).
- Lộ trình đầy đủ: `node scripts/build-dossier-pdfs.cjs --config tmdt-profile.json --out ho-so-tmdt` (thêm `--chrome` nếu cần), rồi ký số nếu Sở yêu cầu. Sau khi ký số, không sửa hay ghép lại file.

Mở vài file ra xem trước khi nộp: đủ trang, không bị cắt, có thông tin người bán. Nội dung PDF, form và web phải khớp nhau, từ giá tiền đến số tài khoản.

### 6. Điền form

Trên online.gov.vn chọn đúng loại nền tảng rồi "Tạo hồ sơ mới". Nội dung từng ô, mẹo nhập liệu và lưu ý khi tự động hoá trình duyệt ở `references/dien-form-online-gov-vn.md`. Hai điểm hay vấp:
- Dữ liệu chỉ nằm trên tab cho đến khi bấm "Lưu nháp". Tải lại trang là mất hết, nên lưu nháp sớm (hỏi người dùng trước khi bấm).
- Nhà cung cấp hosting không có trong danh sách thì chọn "Khác" và gõ tên.

Khi xong, liệt kê lại cho người dùng từng mục đã điền và nhắc họ đọc lại 7 ô chính sách, rồi để họ tự bấm "Lưu & Gửi duyệt".

### 7. Khi bị yêu cầu bổ sung

Hồ sơ chuyển sang "Cần bổ sung thông tin" kèm nội dung yêu cầu và thời hạn (dhigh.net còn 80 ngày khi kiểm tra). Cách làm:
1. Đọc kỹ từng ý yêu cầu, đối chiếu với web hiện tại.
2. Sửa web, deploy, chạy lại bước 4.
3. Tạo lại PDF (bước 5), mở hồ sơ, xoá file cũ và tải file mới ở đúng dòng, bấm "Lưu".
4. Soạn sẵn cho người dùng một đoạn phản hồi liệt kê từng yêu cầu kèm đường dẫn trang đã bổ sung, để họ dán vào nếu form có ô phản hồi, rồi họ tự bấm gửi.

### 8. Sau khi được xác nhận

Đọc `references/sau-khi-duoc-xac-nhan.md`. Tóm tắt:
- Trong hồ sơ có mục "Thông tin xác nhận & Liên kết công khai": lấy mã nhúng HTML của logo và gắn vào chân trang, giữ nguyên đường dẫn tới trang tra cứu công khai.
- Mở lại chức năng mua hàng.
- Khi đổi thông tin đã khai (giá, chính sách, tài khoản thanh toán, hosting, địa chỉ, chủ sở hữu), cập nhật hồ sơ bằng "Chỉnh sửa hồ sơ". Hệ thống có nhắc thời hạn 20 ngày làm việc.

## Bàn giao cho người dùng

Kết thúc mỗi phiên làm việc, báo cho người dùng:
- Hồ sơ đang ở bước nào, trạng thái trên online.gov.vn nếu xem được.
- Những gì đã làm và đã kiểm tra, kèm đường dẫn file (profile, thư mục PDF).
- Việc họ cần tự làm tiếp: đăng nhập, đọc lại, bấm gửi, deploy website.
- Điều gì chưa chắc chắn (ví dụ quy định có thể khác ở tỉnh của họ).
