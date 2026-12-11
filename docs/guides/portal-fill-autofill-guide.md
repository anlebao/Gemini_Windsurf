# Hướng dẫn sử dụng — Portal Fill (điền form cổng ĐKKD 1 click)

> Dành cho nhân viên dịch vụ nộp hồ sơ ĐKKD. Tính năng: **1 file JSON xuất từ VanAn + 1 click bookmarklet** → form trên cổng quốc gia tự điền — không phải gõ lại tên/địa chỉ/vốn/VSIC/thành viên.
> Version: `portal-fill.js` v3 · Cập nhật: 2026-12-10

---

## 1. Nguyên tắc — việc nào tự động, việc nào PHẢI làm tay

| Tự động (bookmarklet) | PHẢI làm tay (bắt buộc có người) |
|---|---|
| Điền text field: tên, địa chỉ, vốn, VSIC | Đăng nhập cổng (VNeID / tài khoản / chữ ký số USB) |
| Điền person-block: họ tên, CCCD, ngày sinh, giới tính, liên hệ | Bấm **"Kiểm tra trùng tên"** trước khi lưu tên |
| Lặp thành viên (HTX ≥7 người, từng người 1 form) | Verify lại radio Giới tính (kiểm chứng bằng mắt) |
| Chọn radio: loại hình, thành lập mới, người nộp = đại diện | Đính kèm file giấy tờ (`input[type=file]` không script được) |
| Điền VSIC — mỗi lần chạy thêm 1 mã | Ký điện tử + bấm **Nộp hồ sơ** |
| | Nhập `PortalDossierRef` (mã hồ sơ cổng) lại vào case VanAn |

> ⚠️ Script **không bấm Lưu, không bấm Nộp** — mọi bước lưu/nộp do user chủ động. File JSON chỉ chạy trong tab user, không gửi dữ liệu đi đâu.

---

## 2. Cài đặt 1 lần — bookmarklet

1. Mở case detail trên ShopERP → tab **Dossier** → khung hướng dẫn BR-9 → chọn 1 trong 3 cách:
   - **Cách tự động nhất (khuyên dùng):** bấm **"↓ cài tự động (.bat)"** → đóng hẳn
     Chrome/Edge → double-click file vừa tải (nếu Windows hỏi: *More info → Run anyway*)
     → mở lại trình duyệt — bookmark đã nằm sẵn trên thanh bookmark.
     (File `.bat` tự chứa script ghi trực tiếp vào Bookmarks của Chrome+Edge, idempotent,
     backup `.bak-vanan` — an toàn chạy lại nhiều lần, tự update `?v=` mới nhất.)
   - **File import:** bấm **"↓ file import"** → `Ctrl+Shift+O` (Bookmarks) →
     **Import bookmarks** → chọn file vừa tải.
   - **IT cài hộ trên máy dev:** `scripts/install-portal-fill-bookmark.ps1` (bản repo).
   - **Kéo thả:** kéo link **"VanAn Portal Fill"** thả lên thanh bookmark
     (⚠ phải KÉO THẢ — click link sẽ chạy script ngay trên trang ShopERP, trông như lỗi).
   - **Copy tay:** mở link "file txt" → copy dòng `javascript:(...)` → tạo bookmark mới
     (`Ctrl+D` → sửa URL → dán).
2. **Lưu ý cache:** mỗi khi script nâng version (`?v=N` trong URL), phải **kéo lại bookmark** (hoặc sửa URL bookmark) theo bản mới nhất. Hiện tại `?v=4`.

---

## 3. Xuất file JSON từ VanAn

1. Case detail → tab **Dossier** → nút **"Xuất cổng ĐKKD"** → tải `portal-<caseRef>.json`.
2. File chứa: `portalForm` (`dn`/`htx`/`hkd`), `fields` (tên/địa chỉ/vốn/điện thoại/email), `vsicCodes`, `legalRep`, `members[]`, `docs[]`, `warnings[]`.
3. ⚠️ File có **PII thành viên** (CCCD, ngày sinh) — gửi qua kênh an toàn, xóa sau khi nộp.

---

## 4. Doanh nghiệp — `dangkyquamang.dkkd.gov.vn`

1. Đăng nhập cổng (VNeID hoặc tài khoản ĐKKD) → mở hồ sơ thành lập mới tới **trang wizard** (danh sách khối dữ liệu bên trái).
2. Bấm bookmark **VanAn Portal Fill** → chọn file JSON.
3. Script tự đi tuần tự các khối: hình thức (=Thành lập mới) → địa chỉ (+ điện thoại/email) → VSIC từng mã → tên DN → vốn điều lệ + nguồn tư nhân 100% → chủ sở hữu (Cá nhân) → ĐDPL (chức danh Giám đốc) → người nộp (đại diện + postal) → biên lai điện tử.
4. Panel kết quả hiện góc phải: đã điền X ô / còn Y ô điền tay + danh sách thành viên điền tay + giấy tờ cần attach.
5. **Kiểm tra kỹ từng khối → bấm Lưu từng khối → attach file → ký → nộp.**

## 5. Hợp tác xã — `htx.dkkd.gov.vn` (KHÁC dn: nhiều trang)

> ⚠️ Wizard HTX **mỗi khối là 1 trang riêng** — script chỉ điền được **trang đang hiển thị**. Luật: **đi tới khối nào, bấm bookmarklet khối đó** (không cần chọn file lại — JSON lưu sẵn trong session).

| Thứ tự | Trang/khối | Script làm gì khi bấm |
|---|---|---|
| 0 | Chọn loại ĐK | tick "Thành lập mới" → bấm Tiếp theo |
| 0b | Chọn loại hình | tick "Hợp tác xã" → Tiếp theo → "Bắt đầu" |
| 1 | Hình thức đăng ký | chọn "Thành lập mới" → **Lưu** |
| 2 | Tên hợp tác xã | điền tên VN/ngoại/viết tắt → bấm **Kiểm tra trùng tên** (tay) → **Lưu** |
| 3 | Địa chỉ trụ sở | street + tỉnh + phường + phone/email → **Lưu** |
| 4 | Ngành nghề | gõ 1 mã VSIC + **tự bấm Thêm** → postback → bấm bookmarklet lần nữa cho mã tiếp (lặp đến hết) |
| 5 | Vốn điều lệ | vốn VNĐ + nguồn đầu = 100% → **Lưu** |
| 6 | Thành viên | trên trang **danh sách**: bấm bookmarklet → tự mở form "Tạo mới" → bấm bookmarklet lần nữa → điền thành viên #k → **Lưu** → lặp đến hết members |
| 7 | Giám đốc | "Tạo mới" (tay) → bấm bookmarklet → điền person + chức danh (chọn tay nếu nhiều nghĩa) → **Lưu** |
| 8 | Người đại diện PL | như khối 7 |
| 9 | Thuế | đ/c nhận thông báo=trụ sở + phone/email + tên giám đốc; VAT/kế toán chọn tay → **Lưu** |
| 10 | Người nộp | tick "người có thẩm quyền" + person-block + địa chỉ bưu điện → **Lưu** |
| – | Văn bản đính kèm | **tay** — attach từng file pack |

Report luôn ghi trang vừa fill (`[htx] → member-form (3/7)`) + gợi ý bước kế tiếp.

## 6. Hộ kinh doanh — `hokinhdoanh.dkkd.gov.vn` (multi-page như HTX)

Login: **VNeID** (iframe modal trên trang chủ — gõ số định danh + mật khẩu VNeID hoặc quét QR).
Wizard HKD cũng nhiều trang — chạy bookmarklet trên từng khối (payload nằm trong sessionStorage).

| # | Khối sidebar | Script làm gì |
|---|---|---|
| 0 | Chọn loại | tick "Thành lập mới" → **Tiếp theo** → **Bắt đầu** (không có bước chọn loại hình) |
| 1 | Hình thức đăng ký | chọn "Thành lập mới" → **Lưu** |
| 2 | Địa chỉ | street + Tỉnh/Phường (2 cấp — KHÔNG có Quận) + phone/email → **Lưu** |
| 3 | Ngành nghề | gõ từng mã VSIC + auto "Thêm ngành nghề" (chạy lại cho mã tiếp) → **Lưu** |
| 4 | Tên hộ kinh doanh | `NAMEFld`/`NAME_FFld`/`SHORT_NAMEFld` → **Kiểm tra trùng tên** (tay) → **Lưu** |
| 5 | Chủ hộ kinh doanh | tick "Cá nhân" + person-block chủ hộ (tên/CCCD/dob/gender/địa chỉ) → **Lưu** |
| 6 | Vốn | `CPT_CHARTER_AMOUNTFld` (VNĐ — không có bảng nguồn vốn như DN/HTX) → **Lưu** |
| 7 | Thuế | đ/c nhận thông báo=trụ sở + phone/email + phương pháp kê khai → **Lưu** |
| 8 | Người nộp | tick "người có thẩm quyền" + person-block → **Lưu** |
| – | `DW_DOCUMENTEdit.aspx` | **trang ký/nộp** — in Giấy đề nghị, đính kèm, ký số (VNPT SmartCA/USB Token) làm tay |

Lưu ý: nếu chủ hộ >1 người → khối 5 chọn radio "Các thành viên hộ gia đình" rồi nhập tay
(script chỉ fill chủ hộ kiểu Cá nhân).

---

## 7. Đọc panel kết quả

- **"N ô đã điền"** — các ô script set được (viền xanh lá).
- **"cần điền tay"** (chữ đỏ) — id ô không tìm thấy / select nhiều nghĩa / cần hành động người.
- **⚠ warnings** — từ file JSON (vd "HTX cần ≥7 thành viên — hiện có N", "thiếu ngày sinh").
- **📎 docs** — giấy tờ cần attach tay kèm tên file.
- **[htx] → tên-khối** — trang vừa nhận dạng được.
- **Nạp JSON mới** — clear session → chọn file khác (dùng khi đổi case).

## 8. Checklist TRƯỚC KHI NỘP (bắt buộc)

- [ ] Mọi khối đã bấm **Lưu** trên cổng (script không lưu).
- [ ] **Kiểm tra trùng tên** đã chạy và pass.
- [ ] Radio **Giới tính** từng người đúng bằng mắt.
- [ ] Phường/xã khớp (ward cascade theo tỉnh — nếu tỉnh đổi sau, chọn lại phường).
- [ ] Đủ file **Văn bản đính kèm**.
- [ ] Ký điện tử (DN) / xác nhận OTP.

## 9. Troubleshooting

| Triệu chứng | Xử lý |
|---|---|
| Bấm bookmarklet không gì xảy ra | Kiểm tra bookmark bar đã bật; trang cổng đã load xong; thử trên tab khác. Một số trang chặn script — F12 xem Console. |
| `JSON thiếu portalForm` | File không phải từ nút "Xuất cổng ĐKKD" — xuất lại. |
| `Không nhận dạng được form` (htx) | Đang đứng trang không phải wizard (trang chủ/danh sách hồ sơ) → mở wizard/khối dữ liệu trước. |
| Fill xong quay lại mất dữ liệu | Quên bấm **Lưu** trên cổng — script không lưu hộ. |
| Nạp file case khác không được | Panel cũ còn → bấm **"Nạp JSON mới"**; hoặc mở tab ẩn danh / clear sessionStorage. |
| Ward/city không khớp | Tên tỉnh trong JSON khác nhãn cổng (34 tỉnh mới) → chọn tay từ dropdown. |
| Gender bị ngược | Đã ghi chú: verify bằng mắt mọi radio giới tính. |

## 10. Khi cổng đổi giao diện

Báo dev ngay — selector map nằm ở `docs/portal-maps/{dn,htx,hkd}.json`, sửa map + bump `?v=` trong
`portal-fill-bookmarklet.txt`. KHÔNG tự sửa script trên máy.
