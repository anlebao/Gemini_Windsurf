# ⚠️ SUPERSEDED — tham khảo chi tiết rủi ro/nghiệp vụ mở rộng, KHÔNG dùng làm spec thực thi
# Đã được thay bởi: `docs/specs/SRS_Breakfast_Combo_MVP_v1.0.md` (2026-12-11 — MVP-first, đơn giản hóa theo chỉ đạo user)

# SRS — Vạn An Ăn Sáng Nhanh
## QR thanh toán theo đơn · Gói suất ăn trả trước · Nhận suất bằng thẻ QR tại ShopERP POS

- **Version:** 1.0 (DRAFT — for review)
- **Date:** 2026-12-11
- **Status:** PROPOSED — chưa duyệt thiết kế kỹ thuật hoặc implementation
- **Scope:** Quán ăn sáng một người bán; khách mua lẻ và khách quen dùng gói trả trước, không bắt buộc cài app.
- **Mẫu bố cục tham khảo:** `docs/specs/SRS_Cafe_Takeaway_Layout_v1.0.md`.
- **Ràng buộc nền tảng:** `.devin/rules/governance.md` và kiến trúc hiện hành tại thời điểm audit.
- **Out of scope:** Ví liên quán, chuyển tiền giữa khách, tự động gia hạn, nhận diện khuôn mặt, rebuild POS/payment/accounting.
- **Evidence status:** Chưa audit code cho tính năng này. Những thành phần trong Phase 0 là đối tượng kiểm chứng, không phải kết luận đã tồn tại hoặc đáp ứng yêu cầu.

---

## 1. Bối cảnh & Mục tiêu

### 1.1. Bài toán

Học sinh, sinh viên và người đi làm thường mua xôi, bánh cuốn, bánh mì, súp cua, mì trộn vào khung giờ ngắn trước giờ học/làm. Người bán thường đồng thời chế biến, đóng gói, thu tiền và trả tiền thừa.

Sản phẩm giải quyết hai hành trình:

1. **Mua lẻ:** QR đúng số tiền theo đơn, xác nhận thanh toán từ nguồn đáng tin cậy.
2. **Khách quen:** trả trước gói suất; mỗi lần nhận hàng dùng thẻ QR móc khóa hoặc tra cứu được phân quyền tại POS, không phải chuyển khoản lại.

**Định vị khách mua:** Trả trước một lần, mỗi sáng quét thẻ là nhận.

**Định vị người bán:** Giảm thao tác thu tiền giờ cao điểm, giữ khách quen và theo dõi nghĩa vụ phục vụ còn lại.

### 1.2. Mục tiêu đo được

Các ngưỡng dưới đây là mục tiêu nghiệm thu đề xuất; phải chốt thiết bị, mạng, dữ liệu và baseline trong Phase 0/pilot, không phải cam kết runtime hiện tại.

| ID | Mục tiêu | Phép đo / đích đề xuất |
|---|---|---|
| O1 | Nhận suất không cần điện thoại khách | Thẻ vật lý hoàn thành toàn bộ luồng nhận suất |
| O2 | Ít thao tác người bán | Sau khi nhận diện thẻ hợp lệ, một thao tác xác nhận cho một suất tiêu chuẩn |
| O3 | Phản hồi nhanh | P95 từ xác nhận đến kết quả server xác nhận ≤ 2 giây trong điều kiện thử nghiệm đã chốt |
| O4 | Giảm thời gian thanh toán/nhận suất | Đo riêng thời gian thao tác trước–sau; ngưỡng cải thiện chốt từ baseline |
| O5 | Không âm suất hoặc trừ lặp | Không vi phạm trong bộ kiểm thử đồng thời, retry và fault injection |
| O6 | Hiệu quả kinh tế | Theo dõi phần đóng góp sau ưu đãi và chi phí vận hành; không chỉ đo tiền thu trước |
| O7 | Tổng giao dịch nhanh | Mục tiêu pilot dưới 60 giây cho món chuẩn bị sẵn, đo cả P50/P95 và tỷ lệ đạt |

Phải tách thời gian xếp hàng, chuẩn bị món, đóng gói, thanh toán và giao hàng. Không quy mọi chậm trễ về thanh toán.

### 1.3. Non-goals

- Không xây POS, customer identity, loyalty, payment gateway hoặc sổ kế toán thứ hai.
- Không buộc khách có smartphone, tài khoản ứng dụng hoặc OTP mỗi lần nhận suất.
- Không mặc định chiết khấu 20–50% để thúc đẩy mua gói.
- Không hứa QR loại bỏ hoàn toàn gian lận hoặc bảo đảm luôn giao dịch dưới một phút.
- Không chốt entity, database, API route hoặc thư viện trước Phase 0.

---

## 2. Personas & Phạm vi MVP

| Persona | Nhu cầu | Hành trình |
|---|---|---|
| P1 — Khách mua lẻ | Đúng số tiền, đúng người nhận | Tạo đơn → QR → chuyển khoản → xác nhận |
| P2 — Khách quen | Nhận món nhanh, không mở app | Đưa thẻ → kiểm tra → xác nhận giao |
| P3 — Người bán một mình | Ít chạm, nhìn/nghe là biết kết quả | Một màn hình POS, không popup lồng nhau |
| P4 — Chủ quán | Kiểm soát tiền, suất và ưu đãi | Quản lý gói/thẻ, ngoại lệ, báo cáo |
| P5 — Hỗ trợ Vạn An | Tra soát có kiểm soát | Quyền được cấp rõ ràng, mọi thao tác có audit |

### 2.1. Trong MVP

- QR thanh toán theo đơn và đối soát xác nhận thanh toán.
- Mẫu gói theo suất, bán gói, kích hoạt sau khi xác nhận tiền.
- Gói thuộc một tenant và một điểm phục vụ được công bố; không mặc định liên chi nhánh.
- Thẻ QR vật lý; lựa chọn món hợp lệ; nhận suất qua POS.
- Khóa/cấp lại thẻ, tra cứu có quyền, hoàn lượt trừ nhầm.
- Quy trình hoàn tiền phần chưa dùng, xử lý hết món/quán nghỉ.
- Báo cáo tiền thu, suất cấp/đã dùng/còn lại, nghĩa vụ và đối soát.
- Feature flag theo tenant, pilot có kiểm soát.

### 2.2. Sau MVP, cần phê duyệt riêng

Gói liên quán, chia sẻ/chuyển suất, đặt món trước, tự động chuẩn bị món, hỗ trợ nhận suất offline nhiều thiết bị, thanh toán phụ thu kết hợp phức tạp, ví tiền và tự động gia hạn.

---

## 3. Quy tắc nghiệp vụ

| ID | Quy tắc |
|---|---|
| BR-01 | Gói cấp quyền nhận suất theo điều kiện cụ thể; không mặc định là ví tiền |
| BR-02 | Mỗi lần mua lưu snapshot điều khoản: số suất mua/thưởng, giá thực trả, món/biến thể, phụ thu, phạm vi, hạn dùng, dùng chung, hoàn tiền |
| BR-03 | Sửa mẫu gói không thay đổi quyền lợi gói đã bán |
| BR-04 | Chỉ kích hoạt gói sau khi thanh toán được xác nhận; một lần thanh toán không kích hoạt lặp |
| BR-05 | Quét QR chỉ nhận diện/kiểm tra; chỉ xác nhận giao mới trừ suất |
| BR-06 | Mặc định một lần xác nhận = một suất. Nhiều suất phải hiển thị và xác nhận rõ số lượng |
| BR-07 | Không âm số dư; nhận suất, hoàn lượt và hoàn tiền phải an toàn khi đồng thời |
| BR-08 | Không xóa lịch sử; sửa sai bằng giao dịch bù/đảo có tham chiếu gốc |
| BR-09 | Không dùng ảnh chụp chuyển khoản làm bằng chứng thanh toán tự động |
| BR-10 | Tiền thu trước không đồng nhất doanh thu đã hoàn thành; phải theo dõi nghĩa vụ còn lại |
| BR-11 | Không tự động coi suất hết hạn là lợi nhuận; cách xử lý theo điều khoản và kết luận kế toán/pháp lý đã duyệt |
| BR-12 | Hết món/quán nghỉ không được tự trừ suất; đổi món, gia hạn hoặc hoàn theo chính sách được khách chấp thuận |
| BR-13 | Không thu thập dữ liệu định danh vượt nhu cầu; không yêu cầu ảnh khách làm mặc định |

### 3.1. Ưu đãi và hiệu quả kinh tế

- Không đặt mặc định giảm sâu. Cho phép gói nhỏ 5/10 suất; gói lớn chỉ mở theo quyết định quán.
- Hỗ trợ biểu diễn rõ giá gói, suất thưởng và giá hiệu dụng mỗi suất.
- Ví dụ mua 10 tặng 1 tương đương giảm khoảng 9,1% trên 11 suất có cùng giá niêm yết.
- Nếu có dữ liệu giá vốn đáng tin cậy, hiển thị ước tính phần đóng góp; thiếu dữ liệu phải ghi rõ, không khẳng định có lãi.
- Chính sách hoàn tiền phải chỉ rõ cách phân bổ phần đã dùng, suất thưởng, làm tròn và mức tối đa có thể hoàn; không để kết quả âm hoặc vượt tiền đủ điều kiện hoàn.
- Không tự động tối ưu chiết khấu trong MVP.

---

## 4. Journeys trọng yếu

### J1 — Khách lẻ thanh toán QR

Người bán tạo đơn trên POS → hiển thị QR theo đơn → khách kiểm tra người nhận/số tiền → chuyển khoản → hệ thống xác minh và đối soát → POS báo đúng đơn đã thanh toán → giao/hoàn tất theo quy trình hiện hữu.

Sai số tiền, không tìm thấy đơn, tiền đến muộn hoặc chuyển hai lần phải vào luồng ngoại lệ. Không tự suy đoán thanh toán thành công.

### J2 — Mua gói

Chọn gói → công bố điều khoản → ghi nhận đồng ý → thanh toán → xác nhận tiền → kích hoạt đúng một lần → cấp/liên kết thẻ → cung cấp biên nhận và thông tin tra cứu.

Mất kết nối sau thanh toán phải có khả năng khôi phục trạng thái, không yêu cầu khách trả lại tiền lần nữa.

### J3 — Nhận suất bằng thẻ

Mở chế độ nhận suất → quét thẻ → kiểm tra trạng thái/quyền lợi → hiển thị món, số lượng, số dư → người bán xác nhận giao → server ghi nhận giao dịch → POS báo thành công và số dư mới.

Nếu có nhiều gói đủ điều kiện, hiển thị rõ gói được dùng; quy tắc ưu tiên phải được duyệt, không âm thầm trừ một gói bất kỳ.

### J4 — Tra cứu trên POS

Người bán có quyền tìm khách → phân biệt đúng khách bằng thông tin tối thiểu → xác minh theo chính sách → chọn gói → xác nhận như J3. Ghi rõ nguồn thao tác là tra cứu POS và ai thực hiện.

### J5 — Mất thẻ / thẻ bị sao chép

Tiếp nhận báo mất → xác minh quyền cấp lại → khóa mã cũ → cấp mã mới → giữ quyền lợi hợp lệ. QR cũ không dùng được sau khi khóa có hiệu lực.

### J6 — Trừ nhầm / hoàn tiền

Hoàn lượt tham chiếu lần nhận suất gốc, có lý do/quyền hạn; không hoàn vượt số đã trừ. Hoàn tiền phải giữ/khóa phần quyền lợi tương ứng trước khi xử lý để tránh vừa nhận suất vừa hoàn tiền. Phân biệt yêu cầu hoàn, đang xử lý, thành công và thất bại.

---

## 5. Yêu cầu chức năng

### 5.1. Thanh toán và thông báo

| ID | Yêu cầu | Ưu tiên |
|---|---|---|
| PAY-01 | QR chứa thông tin theo đơn; hiển thị người nhận, số tiền, tham chiếu để kiểm tra | MUST |
| PAY-02 | Xác nhận từ nguồn tin cậy; kiểm tra tính xác thực thông báo theo contract nhà cung cấp | MUST |
| PAY-03 | Đối chiếu tenant, tài khoản nhận, số tiền, mã giao dịch và tham chiếu; không chỉ khớp số tiền | MUST |
| PAY-04 | Dedupe sự kiện và giao dịch ngân hàng; retry không ghi nhận tiền/kích hoạt gói hai lần | MUST |
| PAY-05 | Xử lý pending, sai tiền, giao dịch không khớp, tiền đến muộn, chuyển thừa/trùng | MUST |
| PAY-06 | Xác nhận thủ công, nếu cho phép, có quyền riêng/lý do/audit và nhãn khác xác nhận tự động | MUST |
| PAY-07 | POS hiển thị thông báo gắn đúng đơn/số tiền; âm thanh không thay thế trạng thái lưu bền | MUST |
| PAY-08 | Reconnect tải lại trạng thái chuẩn; mất thông báo không làm mất giao dịch | MUST |

### 5.2. Gói và thẻ

| ID | Yêu cầu | Ưu tiên |
|---|---|---|
| PKG-01 | Tạo/ngừng bán mẫu gói; giữ gói đã bán theo snapshot | MUST |
| PKG-02 | Kích hoạt đúng một lần sau thanh toán; xử lý hủy hoặc thất bại | MUST |
| PKG-03 | Theo dõi suất cấp, sử dụng, hoàn lượt, giữ cho hoàn tiền và còn khả dụng | MUST |
| PKG-04 | Công bố hạn dùng, phạm vi, món/biến thể và chính sách đổi/hoàn trước mua | MUST |
| PKG-05 | Tra cứu số dư/lịch sử qua người bán và biên nhận; không bắt khách cài app | MUST |
| CRD-01 | QR là mã opaque khó đoán; không chứa dữ liệu cá nhân hoặc số dư có thể sửa | MUST |
| CRD-02 | Khóa/cấp lại mã; không làm mất lịch sử hay tạo thêm suất | MUST |
| CRD-03 | QR không phải bằng chứng nhận dạng mạnh; chính sách mất/sao chép phải được công bố | MUST |
| CRD-04 | MVP ưu tiên thẻ gắn hồ sơ khách tối thiểu có cơ chế cấp lại; thẻ vô danh cần quyết định riêng | SHOULD |

### 5.3. Nhận suất và ngoại lệ

| ID | Yêu cầu | Ưu tiên |
|---|---|---|
| RED-01 | Camera quét liên tục không tự tạo giao dịch | MUST |
| RED-02 | Xác nhận ghi nhận nguyên tử: kiểm tra hiệu lực, quyền hạn, số dư, trừ suất và lưu lịch sử | MUST |
| RED-03 | Retry cùng ý định giữ nguyên idempotency key và trả kết quả cũ; ý định mua thêm có key mới | MUST |
| RED-04 | Hai thiết bị dùng suất cuối: tối đa một giao dịch thành công | MUST |
| RED-05 | Timeout hiển thị chưa rõ kết quả và tra cứu lại; không tự coi thất bại để tạo yêu cầu mới | MUST |
| RED-06 | Chặn thẻ khóa/sai quán, gói hết/hết hạn hoặc món không hợp lệ bằng thông báo rõ | MUST |
| RED-07 | Tra cứu thủ công có quyền và audit; không làm lộ hồ sơ khách ngoài tenant | MUST |
| RED-08 | Hoàn lượt tham chiếu gốc; chống hoàn lặp/vượt số lượng | MUST |
| RED-09 | Giao dịch nhận suất liên kết hồ sơ bán/giao hàng hiện hữu; không tạo sổ bán hàng song song | MUST |
| RED-10 | Mất mạng: không báo thành công hoặc âm thầm trừ local; cho tra cứu lại khi có mạng | MUST |
| RED-11 | Giao hàng thủ công lúc mất mạng, nếu được duyệt, là ngoại lệ có rủi ro/lưu vết riêng; không gọi là đã trừ suất thành công | MUST |

### 5.4. Hoàn tiền và báo cáo

| ID | Yêu cầu | Ưu tiên |
|---|---|---|
| RFD-01 | Tính tiền theo snapshot chính sách, có preview trước xác nhận | MUST |
| RFD-02 | Chặn race nhận suất/hoàn tiền; retry không hoàn hai lần | MUST |
| RFD-03 | Phân biệt yêu cầu hoàn với tiền đã thực hoàn; đối soát được thất bại/treo | MUST |
| RPT-01 | Báo cáo tiền thu trước, tiền hoàn, suất cấp/dùng/hoàn/còn lại theo quán và kỳ | MUST |
| RPT-02 | Theo dõi riêng suất thưởng và ưu đãi; không thổi phồng doanh thu bằng giá niêm yết | MUST |
| RPT-03 | Đối soát số dư đầu kỳ + phát sinh tăng − giảm = cuối kỳ; liệt kê sai lệch | MUST |
| RPT-04 | Truy ngược từ báo cáo đến giao dịch, thanh toán, gói và người thao tác | MUST |

---

## 6. UI/UX và thiết bị

### 6.1. Màn hình nhận suất trên POS

```text
NHẬN SUẤT KHÁCH QUEN                 [Quét thẻ]

Khách: Lan · thông tin phân biệt tối thiểu
Gói: 10 suất bánh mì tiêu chuẩn
Khả dụng: 6 suất · Hạn dùng: ...
Món: Bánh mì tiêu chuẩn
Số lượng: 1

[ XÁC NHẬN GIAO 1 SUẤT ]

Kết quả: Đã ghi nhận · Còn 5 suất
[ Hoàn lượt theo quyền ]              [Khách tiếp]
```

- Nút lớn, một tay thao tác, trạng thái rõ; không dùng màu làm dấu hiệu duy nhất.
- Không bắt nhập tên/số điện thoại mỗi lần nhận bằng thẻ.
- Không popup lồng nhau trong luồng tiêu chuẩn.
- Âm thanh thành công/thất bại khác nhau; có trạng thái thay thế nếu trình duyệt chặn âm.
- Chỉ báo thành công sau xác nhận bền vững; không dùng optimistic success cho trừ suất.
- Camera điện thoại và camera rời là các phương án cần thử nghiệm; không mặc định camera USB tương thích mọi trình duyệt.
- Khi đổi khách hoặc đổi tab phải dừng/khôi phục scanner an toàn, không giữ giao dịch cũ trên nút xác nhận.
- UI dùng UI Platform và design tokens hiện hữu; search khách tuân theo contract tìm kiếm phù hợp đã kiểm chứng, không tự tạo matcher trùng lặp.
- Thay đổi layout phải có E2E tại `6_Testing/e2e-tests/`; chỉ chạy theo governance Playwright sau khi implementation hoàn tất và build đạt.

---

## 7. An toàn, nhất quán và ràng buộc kiến trúc

### 7.1. Bảo mật và dữ liệu

- Tenant lấy từ ngữ cảnh được xác thực; không tin TenantId do client tự gửi.
- Kiểm tra tenant/điểm phục vụ/quyền hạn trên mọi đọc, ghi, quét, hoàn và xuất báo cáo.
- QR bị lộ có thể bị dùng trái phép; không tuyên bố QR tĩnh chống sao chép.
- Không log raw bearer token/QR credential; dùng định danh che/mã tham chiếu phù hợp.
- Rate limit tra cứu/quét theo actor và tenant; không cho đoán mã để liệt kê khách.
- Không yêu cầu OTP cho mỗi lần nhận; tăng xác minh ở thao tác cấp lại/hoàn tiền theo rủi ro.
- Thu thập dữ liệu tối thiểu, có chính sách lưu giữ/xóa dữ liệu cá nhân không phá nghĩa vụ lưu chứng từ.

### 7.2. Nhất quán và triển khai

- Phải chốt một authoritative writer cho quyền nhận suất. Không để Gateway và ShopERP cùng tự quyết số dư độc lập.
- Nếu payment, order và gói nằm khác database/process, phải thiết kế xử lý pending, retry, reconciliation và lỗi từng chặng; không giả định distributed transaction.
- Tái sử dụng outbox/inbox/dedup nếu audit chứng minh phù hợp.
- Tôn trọng Gateway Order Creator + Routed Async Delivery; không chuyển ownership Orders hoặc tự truy vấn Products trái kiến trúc hiện hành.
- Domain thuần, entity chỉ ở `1_Shared/Domain.cs`, single-identity theo governance. Nhu cầu entity mới là đề xuất cần Gate 5, không phải quyền sửa Domain mặc định.
- `AccountingEntry` append-only; không sửa/xóa để xử lý hoàn lượt hoặc hoàn tiền.
- Phiếu chứng từ mới, nếu thật sự cần, phải qua VoucherTypeRegistry và posting strategy theo governance; không copy form chứng từ riêng.
- Không thêm service/project/framework mới khi chưa chứng minh thành phần hiện hữu không đáp ứng.
- Feature flag chặn tạo giao dịch mới nhưng không được làm mất quyền tra cứu, đối soát hoặc xử lý nghĩa vụ gói đã bán.

---

## 8. Phase 0 — Audit Code & Chốt Phương Án Tái Sử Dụng

### 8.1. Mục tiêu và giới hạn

**Mục tiêu:** tìm phương án đáp ứng SRS với mức tái sử dụng phù hợp cao nhất, thay đổi nhỏ nhất và không làm sai semantics thanh toán/quyền lợi/kế toán.

**Mode:** ANALYZE, chỉ đọc code và kiểm chứng trong môi trường test phù hợp; không sửa production code, Domain, schema hoặc cấu hình bảo mật. Không thao tác dữ liệu production.

Không coi tên class, tài liệu cũ, route tồn tại hoặc build pass là bằng chứng tính năng chạy đúng. Phải trace luồng thực và đối chiếu test.

### 8.2. Inventory bắt buộc

Tất cả hàng dưới đây khởi đầu **UNVERIFIED**.

| Nhóm | Cần tìm và kiểm chứng | Câu hỏi tái sử dụng |
|---|---|---|
| POS / order | Luồng tạo đơn, thanh toán, hoàn tất, trả hàng; tenant/routing | Gắn nhận suất vào đơn hiện có ở đâu, tránh tạo doanh thu lần hai? |
| QR / ngân hàng | QR generator, payment reference, callback/polling, đối soát | Có xác minh tiền thật, dedup và xử lý tiền đến muộn không? |
| Gói / voucher / loyalty | Gói dịch vụ, membership, prepaid, coupon và số dư | Là quyền nhận suất hay chỉ khuyến mại? Có atomic redeem và refund không? |
| Customer / identity | Hồ sơ khách, guest, merge, tra cứu, cấp lại | Khách không app được quản lý ra sao; merge có làm lặp quyền lợi không? |
| Scanner / thiết bị | Camera component, JS interop, barcode/QR, keyboard scanner | Có tái dùng an toàn trên thiết bị POS thực tế không? |
| Realtime / audio | SignalR/NATS, reconnect, notification, âm thanh | Có khôi phục trạng thái từ nguồn chuẩn khi mất sự kiện không? |
| Persistence / concurrency | Transaction, concurrency token, unique constraints, outbox/inbox | Chống hai thiết bị dùng suất cuối, retry và lỗi đa chặng bằng gì? |
| Accounting / voucher | Thu trước, giao hàng, hoàn tiền, posting strategy, hóa đơn | Có xử lý đúng nghĩa vụ và tránh ghi doanh thu/tiền hai lần không? |
| UI Platform | POS components, forms, alerts, scanner wrapper, table/search | Compose vào POS hiện hữu thay vì tạo màn hình song song thế nào? |
| Authorization / audit | Tenant scope, role, permission, audit trail | Có bao phủ tra cứu, redeem, cấp lại, hoàn và báo cáo không? |
| Tests / observability | Unit, integration, E2E, metrics, correlation | Có fixtures và contract tests nào tái sử dụng được? |

### 8.3. Phương pháp kiểm chứng

1. Xác nhận branch/commit, working tree và các luồng đang được triển khai, không dựa riêng tài liệu.
2. Trace UI → API → service → persistence → event → notification cho mua lẻ, mua gói, nhận suất và hoàn.
3. Với mỗi ứng viên: đọc implementation, DI/registration, call sites, EF config/migration liên quan và test.
4. Chạy targeted tests sẵn có; ghi command, môi trường, kết quả và phần chưa kiểm chứng. Bổ sung test mới thuộc phase implementation sau phê duyệt.
5. Kiểm tra failure paths: callback lặp, timeout sau commit, concurrent redeem/refund, sai tenant, mất thẻ, reconnect.
6. Đối chiếu yêu cầu SRS và lập gap matrix. Chỉ ghi VERIFIED khi có evidence phù hợp; test thiếu không suy thành PASS.
7. Đề xuất reuse trực tiếp, mở rộng nhỏ hoặc phần mới tối thiểu; trình duyệt trước code.

### 8.4. Reuse matrix bắt buộc

| Requirement ID | Component / symbol / path:line | Hành vi đã chứng minh | Test / command / kết quả | Phân loại | Gap / rủi ro | Thay đổi nhỏ nhất |
|---|---|---|---|---|---|---|
| PAY-xx / RED-xx / ... | Điền sau audit | Không ghi suy đoán như sự thật | Kèm commit và evidence | Reuse / Extend / New / Blocked | Nêu cụ thể | Kèm phạm vi tác động |

Quy tắc lựa chọn:

1. Reuse trực tiếp khi semantics, tenant scope và consistency phù hợp.
2. Mở rộng contract/component hiện có nếu không phá caller và vẫn đúng trách nhiệm.
3. Chỉ thêm module/entity/abstraction khi có gap đã chứng minh và phương án nhỏ hơn không phù hợp.
4. Không tái dùng coupon/loyalty làm prepaid chỉ vì có trường số lượng; phải chứng minh quyền lợi, đồng thời, reversal và nghĩa vụ tài chính.
5. Không ép sửa rộng nền tảng để đạt tỷ lệ reuse hình thức. Ưu tiên an toàn, đúng nghiệp vụ, rồi chi phí thay đổi.

### 8.5. Deliverables và exit gate P0

- Inventory và reuse/gap matrix phủ tất cả MUST requirements.
- Sơ đồ luồng hiện tại và luồng mở rộng đề xuất, chỉ rõ owner/writer từng dữ liệu.
- Evidence ledger: commit, path/symbol/line, test result; đánh dấu chưa kiểm chứng.
- Quyết định payment provider/confirmation contract, scanner và cơ chế nhận suất không app.
- Đánh giá Domain/schema/migration, accounting/tax và quyền hạn; liệt kê approval cần thiết.
- Danh sách file dự kiến thay đổi, test plan, failure recovery, feature flag và rollback.
- So sánh reuse trực tiếp / mở rộng / thêm mới ở các điểm có lựa chọn; nêu lý do phương án được chọn.
- Không báo một tỷ lệ reuse chung không có mẫu số. Báo số requirement đã phủ bằng Reuse/Extend/New/Blocked và giải thích phần trọng yếu.

**P0 PASS khi:** mọi MUST đã được map; không còn điểm chưa rõ về authoritative writer, xác nhận tiền, chống dùng trùng và ghi nhận kế toán; các rủi ro còn lại có owner/biện pháp; Product Owner và Tech Lead duyệt thiết kế cùng phạm vi Domain nếu có.

**P0 BLOCKED khi:** chưa có nguồn xác nhận tiền đáng tin cậy, chưa xác định owner quyền lợi hoặc giải pháp phá kiến trúc/tenant isolation. Báo blocker và phương án thu hẹp pilot, không tự triển khai workaround.

---

## 9. Acceptance Criteria & Verification

| ID | Tình huống | Kết quả bắt buộc |
|---|---|---|
| AC-01 | QR đúng đơn, thanh toán hợp lệ | Ghi nhận đúng một lần; POS hiển thị đúng đơn và số tiền |
| AC-02 | Callback lặp hoặc sai chữ ký | Không nhân đôi; thông báo giả không xác nhận tiền |
| AC-03 | Sai tiền, không khớp, đến sau hủy | Vào ngoại lệ; không kích hoạt gói ngoài quy tắc đã duyệt |
| AC-04 | Thanh toán gói thành công rồi mất kết nối | Khôi phục đúng một gói, không yêu cầu thanh toán lại |
| AC-05 | Quét liên tục cùng thẻ | Không tự trừ; một ý định xác nhận chỉ tạo một lần nhận |
| AC-06 | Hai thiết bị dùng suất cuối | Một thành công, một bị từ chối; số dư không âm |
| AC-07 | Timeout sau khi server commit rồi retry | Trả lại giao dịch cũ; không trừ thêm |
| AC-08 | Nhận suất đồng thời hoàn tiền | Không chi tiêu/hoàn chồng phần quyền lợi |
| AC-09 | Khóa/cấp lại thẻ | Mã cũ bị từ chối, mã mới giữ đúng số dư |
| AC-10 | Sai tenant, thiếu quyền, đoán mã | Không truy cập hoặc làm lộ dữ liệu; có audit thích hợp |
| AC-11 | Hoàn lượt hai lần | Không hoàn vượt giao dịch gốc; lịch sử truy vết đầy đủ |
| AC-12 | Mất mạng / mất thông báo realtime | Không báo thành công giả; reconnect lấy lại trạng thái chuẩn |
| AC-13 | Sửa mẫu gói hoặc giá món | Gói đã bán giữ nguyên điều khoản snapshot |
| AC-14 | Đối soát bán gói → giao suất → hoàn | Tiền, suất, nghĩa vụ và chứng từ khớp; không double posting |
| AC-15 | Khách không điện thoại | Mua gói và nhận suất được qua quán/thẻ; không bắt cài app |
| AC-16 | Luồng trên thiết bị pilot | Scanner, âm thanh, layout, camera permission đạt ma trận thiết bị đã duyệt |
| AC-17 | Tắt feature flag sau bán gói | Không bán/nhận mới ngoài chính sách; vẫn xử lý quyền lợi và đối soát tồn đọng |

### 9.1. Test layers

- **Unit:** điều khoản, phân bổ ưu đãi/hoàn tiền, idempotency, phân quyền, trạng thái.
- **Integration:** database thật tương ứng, atomicity, concurrency, unique constraints, callback, event retry và reconciliation.
- **UI/component:** trạng thái đang xử lý/thành công/chưa rõ kết quả, chống bấm lặp và đổi khách.
- **E2E:** luồng chính/ngoại lệ trên UI sau build; theo isolation governance, không dùng Playwright diện rộng làm driver phát triển.
- **Runtime:** sau deploy bắt buộc theo `.devin/rules/runtime-verification.md`; dừng ở lớp lỗi đầu tiên.
- Không dùng unit test in-memory làm bằng chứng duy nhất cho transaction/concurrency trên provider thực tế.

---

## 10. Phases triển khai và cổng phê duyệt

| Phase | Mục tiêu | Điều kiện hoàn tất |
|---|---|---|
| P0 — Audit & reuse | Kiểm chứng code, xác định gap và giải pháp nhỏ nhất | Đạt gate §8.5; được duyệt mới code |
| P1 — Thiết kế chi tiết & test-first | Contract, ownership, trạng thái, quyền, migration nếu cần; viết test lỗi trước | Duyệt Domain/accounting nếu liên quan; tests thể hiện yêu cầu |
| P2 — QR mua lẻ | Tích hợp xác nhận tiền/đối soát, UI báo đúng đơn | PAY và AC liên quan đạt; không regression POS |
| P3 — Gói & nhận suất | Bán/kích hoạt, thẻ, redeem nguyên tử, tra cứu, cấp lại | Concurrency/idempotency/tenant tests đạt |
| P4 — Hoàn & vận hành | Hoàn lượt, hoàn tiền, báo cáo, reconciliation, recovery | Đối soát end-to-end và xử lý ngoại lệ đạt |
| P5 — Pilot & RV | Một quán, thiết bị thật, nhóm khách quen giới hạn | RV đạt, có baseline và báo cáo hiệu quả |
| P6 — Mở rộng có điều kiện | Điều chỉnh UX và rollout tenant tiếp theo | Product Owner duyệt trên số liệu pilot |

P1/P2/P3 có thể được sắp lại theo dependency thực tế từ audit; không được bỏ các safety gates để demo sớm. Không bán gói thật trước khi có quy trình hoàn/tra soát và hỗ trợ khách.

Validation trước push theo governance hiện hành: guard-check và build project bị tác động; CI là full gate. Không yêu cầu full suite local cho thay đổi tài liệu. Không tự push/deploy khi chưa được yêu cầu.

---

## 11. Pilot, KPI & Go/No-Go

### 11.1. Thiết kế pilot

- Một quán có lượng khách quen rõ, món tiêu chuẩn, cao điểm đủ quan sát.
- Đo baseline trước khi bật tính năng; so sánh khung giờ và cơ cấu món tương đồng.
- Tách nhóm mua lẻ QR và nhóm dùng gói; ghi nhận thời gian làm quen.
- Thử gói nhỏ, ưu đãi vừa phải đã đối chiếu chi phí; không lấy giảm giá sâu để che UX kém.
- Chốt trước quy mô mẫu/thời gian quan sát và ngưỡng quyết định theo khả năng quán; không kết luận từ vài giao dịch demo.

### 11.2. KPI

| Nhóm | Chỉ số |
|---|---|
| Tốc độ | P50/P95 thời gian thao tác, tổng thời gian chờ và nhận hàng; tỷ lệ dưới 60 giây với món sẵn |
| Năng suất | Khách/suất phục vụ mỗi khung cao điểm; công việc phát sinh cho người bán |
| Độ tin cậy | Quét lỗi, giao dịch treo, callback chậm, trừ/hoàn sai, can thiệp thủ công |
| Giữ chân | Tỷ lệ mua lại gói, sử dụng thực tế, lý do bỏ dùng |
| Kinh tế | Tiền thu, chi phí ưu đãi, phần đóng góp, nghĩa vụ chưa phục vụ, chi phí thiết bị/dịch vụ |
| Khả năng kinh doanh | Mức sẵn sàng trả phí của quán, chi phí hỗ trợ, thời gian đào tạo |

**Go:** cải thiện thực tế có ý nghĩa, không vi phạm integrity, kinh tế chấp nhận được và người bán muốn tiếp tục.

**No-Go/điều chỉnh:** chậm chủ yếu do chế biến, công nghệ làm tăng thao tác, phải giảm giá sâu mới có người dùng, hoặc ngoại lệ không xử lý an toàn. Chốt ngưỡng định lượng trước pilot; không thay ngưỡng sau khi nhìn kết quả.

---

## 12. Rủi ro & Quyết định còn mở

### 12.1. Rủi ro chính

| Rủi ro | Kiểm soát |
|---|---|
| Giảm giá làm mất biên lợi nhuận | Gói nhỏ, ưu đãi dựa chi phí; báo giá hiệu dụng và phần đóng góp |
| QR bị sao chép | Công bố giới hạn, khóa/cấp lại, nhận diện tối thiểu, không gọi QR là xác thực mạnh |
| Trừ trùng / double spend | Idempotency, atomicity và concurrency tests trên provider thật |
| Tiền vào nhưng gói chưa hoạt động | Pending/retry/reconciliation và hỗ trợ tra soát |
| Nhầm tiền thu trước với lợi nhuận | Tách tiền, suất, nghĩa vụ; duyệt accounting trước pilot |
| Quán đóng cửa / khách đổi lịch | Điều khoản hoàn/gia hạn rõ; quy trình xử lý gói còn dư |
| Thiết bị khó quét, camera bị chiếm | Thử thiết bị thực tế, phương án tra cứu có quyền, thông báo dễ hiểu |
| Mất mạng làm phát sinh giao dịch mơ hồ | Không success giả; khôi phục theo key và trạng thái chuẩn |
| Tái dùng sai module loyalty/voucher | Audit semantics và failure paths, không chỉ so tên/trường |

### 12.2. Decision register trước implementation/pilot

| ID | Quyết định cần chốt | Thời điểm / người duyệt |
|---|---|---|
| D1 | Component nào Reuse/Extend/New; authoritative writer và data ownership | Cuối P0 / Tech Lead |
| D2 | Nhà cung cấp xác nhận tiền, chi phí, contract và failure handling | Cuối P0 / Product Owner + Tech Lead |
| D3 | Phạm vi điểm bán, món hợp lệ, phụ thu và quy tắc nhiều gói | Trước P1 / Product Owner |
| D4 | Thẻ gắn khách hay vô danh; xác minh cấp lại/tra cứu | Trước P1 / Product Owner + Security |
| D5 | Hạn dùng, suất thưởng, phân bổ hoàn tiền, gia hạn/quán nghỉ | Trước P1 / Product Owner + Accounting |
| D6 | Accounting/hóa đơn/thuế áp dụng; thời điểm ghi nhận và xử lý hoàn | Trước thiết kế posting / Accounting + Tech Lead |
| D7 | Thiết bị/trình duyệt, ngưỡng hiệu năng và offline policy | Trước test nghiệm thu / Tech Lead + quán pilot |
| D8 | Pricing Vạn An, ngưỡng KPI và điều kiện Go/No-Go | Trước pilot / Product Owner |

## 13. Definition of Done

- [ ] SRS và quyết định nghiệp vụ được duyệt.
- [ ] P0 có evidence code/test và reuse matrix, không còn blocker integrity/ownership.
- [ ] Phạm vi Domain/schema/accounting được duyệt riêng nếu cần.
- [ ] MUST requirements và acceptance criteria có traceability tới test.
- [ ] Không tạo hệ thống song song cho POS, identity, payment hoặc accounting.
- [ ] Guard-check, build vùng ảnh hưởng và CI đạt theo governance.
- [ ] E2E/thiết bị và runtime verification đạt trước mở bán thật.
- [ ] Có quy trình hỗ trợ, hoàn/tra soát, feature flag và rollback bảo toàn nghĩa vụ.
- [ ] Pilot có báo cáo hiệu quả và quyết định rollout dựa trên số liệu.
