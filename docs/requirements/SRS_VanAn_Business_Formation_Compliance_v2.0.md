# SRS – Vạn An Business Formation & Compliance
## Nền tảng hỗ trợ đăng ký, khởi tạo vận hành và tuân thủ pháp lý cho HKD/SME/HTX

| Thuộc tính | Giá trị |
|---|---|
| Mã tài liệu | VA-SRS-BFC-001 |
| Phiên bản | 2.0 – Baseline đề xuất |
| Ngày | 09/12/2026 |
| Trạng thái | Draft for Phase 0 Audit – Chưa được phép triển khai production |
| Chủ sở hữu nghiệp vụ | Vạn An Ecosystem |
| Hệ thống lõi | CoreHub / Gateway / ShopERP / Accounting Engine / Metering |
| Định hướng | Modular, API-first, event-driven khi cần; Human-in-the-loop |
| Nguyên tắc | Không xây một hệ thống đăng ký kinh doanh độc lập; không giả định có API nhà nước hoặc quyền điều khiển VNeID |

---

# 0. Quy ước và nguyên tắc đọc tài liệu

## 0.1. Mục đích của phiên bản này

Tài liệu này thay thế cách tiếp cận của SRS v1.0 vốn thiết kế một chuỗi 5 tầng microservices và RPA tương đối độc lập. Phiên bản 2.0 định nghĩa một **năng lực nghiệp vụ tích hợp vào Vạn An Ecosystem** để:

1. Thu nhận nhu cầu thành lập hoặc điều chỉnh hoạt động kinh doanh.
2. Hỗ trợ thu thập, bóc tách và kiểm tra dữ liệu hồ sơ.
3. Hướng dẫn khách hàng lựa chọn mô hình HKD/doanh nghiệp phù hợp.
4. Tạo và quản lý bộ hồ sơ theo biểu mẫu, quy định có hiệu lực.
5. Điều phối chuyên viên và người có thẩm quyền thực hiện xác nhận, ký, nộp hồ sơ.
6. Theo dõi kết quả, quản lý yêu cầu sửa đổi/bổ sung.
7. Sau khi có kết quả hợp lệ, khởi tạo hoặc cập nhật BusinessProfile và Tenant Vạn An.
8. Theo dõi các nghĩa vụ tuân thủ sau đăng ký trong phạm vi dịch vụ Vạn An cung cấp.

## 0.2. Từ khóa yêu cầu

- **MUST**: bắt buộc để nghiệm thu.
- **SHOULD**: nên có; nếu không làm phải ghi nhận lý do.
- **MAY**: tùy chọn hoặc triển khai ở phase sau.
- **HITL**: Human-in-the-loop – con người xác nhận/phê duyệt.
- **External capability**: chức năng phụ thuộc cổng nhà nước, VNeID, nhà cung cấp chữ ký số, hóa đơn hoặc bên thứ ba; chỉ được bật khi đã xác minh điều kiện tích hợp và quyền sử dụng.

## 0.3. Phân biệt trạng thái xác minh

Mỗi tích hợp bên ngoài phải có một trong các trạng thái:

- `VERIFIED_OFFICIAL`: có tài liệu/API chính thức, quyền truy cập và kiểm thử được xác nhận.
- `VERIFIED_MANUAL`: quy trình thủ công/assisted đã được xác minh.
- `PENDING_VERIFICATION`: chưa xác minh; không được tự động kích hoạt production.
- `UNAVAILABLE`: không có phương thức tích hợp được phép hoặc chưa có đối tác.

Không được chuyển `PENDING_VERIFICATION` thành `VERIFIED_OFFICIAL` chỉ dựa trên suy đoán kỹ thuật, thao tác quan sát giao diện hoặc thử nghiệm RPA.

---

# 1. Tầm nhìn sản phẩm và vị trí trong Vạn An

## 1.1. Định vị

**Vạn An Business Formation & Compliance (BFC)** là module nghiệp vụ dùng chung, hỗ trợ khách hàng đi từ ý tưởng kinh doanh đến hồ sơ pháp lý, khởi tạo hoạt động kinh doanh trên Vạn An và duy trì nghĩa vụ tuân thủ.

BFC không phải:
- Một cổng dịch vụ công thay thế cơ quan nhà nước.
- Một tổ chức hành nghề luật hoặc đơn vị tư vấn pháp lý nếu Vạn An chưa đáp ứng điều kiện pháp luật tương ứng.
- Một hệ thống có quyền tự xác thực danh tính thay khách hàng.
- Một hệ thống được phép tự ký hoặc tự nộp mọi hồ sơ.
- Một ERP/POS/kế toán thứ hai.

## 1.2. Giá trị kinh doanh

- Giảm thời gian nhập liệu và chuẩn bị hồ sơ.
- Chuẩn hóa chất lượng hồ sơ và giảm lỗi thao tác.
- Tạo nguồn khách hàng mới cho Tenant Vạn An.
- Tăng tỷ lệ kích hoạt ShopERP, Accounting, hóa đơn điện tử và các dịch vụ liên quan.
- Tạo doanh thu từ phí hỗ trợ hồ sơ và gói tuân thủ định kỳ.
- Hỗ trợ chiến lược phát triển HKD, SME và HTX theo cụm địa phương.

## 1.3. Vòng đời khách hàng

`Prospect → Business Intent → Registration Case → Approved Business → Tenant Activation → Business Operations → Compliance & Amendments`

Một khách hàng có thể:
- Chỉ mua dịch vụ chuẩn bị hồ sơ.
- Sử dụng dịch vụ nộp hồ sơ có hỗ trợ.
- Đăng ký thêm Tenant Vạn An.
- Sử dụng SaaS định kỳ.
- Yêu cầu điều chỉnh đăng ký hoặc dịch vụ tuân thủ sau này.

Không được bắt buộc khách hàng mua ShopERP hoặc các dịch vụ khác mới được sử dụng dịch vụ hồ sơ, trừ khi có gói thương mại được khách hàng lựa chọn rõ ràng.

---

# 2. Phạm vi sản phẩm

## 2.1. Phạm vi trong SRS

### Nhóm A – Registration Intake
- Tiếp nhận yêu cầu thành lập mới.
- Tiếp nhận yêu cầu thay đổi thông tin đăng ký.
- Hỗ trợ HKD và các loại hình doanh nghiệp trong phạm vi được cấu hình.
- Thu thập thông tin người đăng ký, người đại diện, thành viên/cổ đông, địa chỉ, vốn, ngành nghề.
- Quản lý tài liệu đầu vào và sự đồng ý xử lý dữ liệu.

### Nhóm B – Document Intelligence
- OCR/QR parsing đối với tài liệu được phép xử lý.
- Trích xuất thông tin có nguồn gốc.
- Chuẩn hóa dữ liệu.
- Phát hiện thiếu, mâu thuẫn hoặc chất lượng ảnh thấp.
- Cho phép người dùng sửa và xác nhận dữ liệu trích xuất.

### Nhóm C – Legal Rules & Guidance
- Kiểm tra logic hồ sơ theo bộ quy tắc có phiên bản.
- Gợi ý ngành nghề dựa trên mô tả hoạt động.
- Cảnh báo ngành nghề có điều kiện và nghĩa vụ chuyên ngành.
- Kiểm tra dữ liệu tên, địa chỉ, vốn và cơ cấu sở hữu trong phạm vi dữ liệu chính thức được phép truy cập.
- Đánh giá sơ bộ lựa chọn HKD/doanh nghiệp; kết quả là thông tin hỗ trợ, không phải quyết định pháp lý thay khách hàng.

### Nhóm D – Document Assembly
- Quản lý biểu mẫu theo loại thủ tục và phiên bản.
- Sinh tài liệu từ dữ liệu đã xác nhận.
- Quản lý bản nháp, bản đã duyệt và bản đã ký.
- Lưu dấu vết phiên bản và checksum.

### Nhóm E – Submission & Case Tracking
- Tạo checklist nộp hồ sơ.
- Hỗ trợ quy trình nộp thủ công có hướng dẫn.
- Tích hợp API chính thức nếu có và được cấp quyền.
- RPA chỉ là adapter tùy chọn sau khi được xác minh và phê duyệt.
- Theo dõi trạng thái qua nguồn tích hợp được phép hoặc do chuyên viên cập nhật.
- Quản lý yêu cầu sửa đổi/bổ sung và lịch sử nộp.

### Nhóm F – Vạn An Business Activation
- Tạo/cập nhật BusinessProfile trong CoreHub sau khi kết quả được xác minh.
- Đề xuất tạo Tenant hoặc liên kết với Tenant hiện có.
- Khởi tạo cấu hình ShopERP/Accounting theo gói và lựa chọn của khách hàng.
- Ghi nhận nhu cầu dịch vụ chữ ký số, hóa đơn điện tử, kế toán hoặc đối tác.
- Không tự mua, ký hợp đồng hoặc kích hoạt dịch vụ tính phí nếu chưa có xác nhận hợp lệ.

### Nhóm G – Compliance Lifecycle
- Lịch nghĩa vụ và nhắc việc.
- Theo dõi tài liệu sắp hết hạn nếu có dữ liệu đáng tin cậy.
- Quản lý yêu cầu điều chỉnh đăng ký.
- Liên kết các sự kiện kinh doanh với dịch vụ kế toán/thuế của Vạn An trong phạm vi được phép.
- Không tự khai/nộp thuế hoặc đại diện khách hàng nếu chưa có ủy quyền và điều kiện pháp lý phù hợp.

## 2.2. Ngoài phạm vi MVP

- Tự động xác thực sinh trắc học hoặc đăng nhập thay người dùng vào VNeID.
- Lưu OTP, mật khẩu, khóa bí mật hoặc dữ liệu sinh trắc học.
- Cam kết tự động nộp hồ sơ 100% trên cổng nhà nước.
- Tư vấn pháp lý chuyên sâu tự động cho mọi tình huống.
- Tự động quyết định hồ sơ đủ điều kiện cấp phép.
- Tự động đặt khắc dấu, mua chữ ký số, đăng ký hóa đơn hoặc phát sinh thanh toán.
- Tự động thành lập HTX trong MVP.
- Xử lý mọi thủ tục đầu tư nước ngoài trong MVP.
- Tự động đồng bộ dữ liệu từ cơ sở dữ liệu nhà nước khi chưa có quyền truy cập chính thức.

## 2.3. Phân kỳ loại hình

| Loại hình | MVP | Giai đoạn sau | Ghi chú |
|---|---:|---:|---|
| Hộ kinh doanh | Có | Mở rộng | Luồng ưu tiên |
| Công ty TNHH một thành viên | Có | Mở rộng | Luồng ưu tiên |
| Công ty TNHH từ hai thành viên | Không | Có | Cần ownership workflow đầy đủ |
| Công ty cổ phần | Không | Có | Cần cổ đông, biểu quyết, nghị quyết |
| Doanh nghiệp tư nhân | Không | Có | Theo quy trình riêng |
| HTX / Liên hiệp HTX | Không | Có | Workflow và bộ hồ sơ riêng theo pháp luật HTX |
| Nhà đầu tư nước ngoài | Không | Có điều kiện | Chuyển chuyên viên xử lý, không tự suy diễn IRC |
| Chi nhánh / VPĐD / địa điểm kinh doanh | Không | Có | Module amendment/establishment riêng |

---

# 3. Người dùng, vai trò và phân quyền

## 3.1. Personas

1. **Applicant**: cá nhân/chủ thể yêu cầu dịch vụ.
2. **Business Owner**: chủ HKD hoặc người có quyền quyết định thành lập doanh nghiệp.
3. **Authorized Representative**: người được ủy quyền hợp lệ.
4. **Legal Operator**: chuyên viên tiếp nhận, rà soát và xử lý hồ sơ.
5. **Reviewer / Approver**: người kiểm tra/phê duyệt nội bộ theo ma trận thẩm quyền.
6. **Service Operator**: nhân sự hỗ trợ khởi tạo Tenant và dịch vụ sau đăng ký.
7. **System Administrator**: quản trị kỹ thuật, cấu hình hệ thống.
8. **Legal Rule Administrator**: quản trị bộ quy tắc, biểu mẫu và nguồn pháp lý; không mặc nhiên có quyền duyệt hồ sơ.
9. **Auditor**: chỉ đọc các hồ sơ được phân quyền.
10. **External Provider**: đối tác chữ ký số, hóa đơn, OCR hoặc dịch vụ liên quan với quyền tối thiểu.

## 3.2. Nguyên tắc phân quyền

- RBAC kết hợp phạm vi dữ liệu theo Tenant/Case.
- Nhân viên chỉ xem hồ sơ được giao hoặc được cấp quyền.
- Người tạo hồ sơ không mặc nhiên là người phê duyệt cuối.
- Quản trị kỹ thuật không mặc nhiên được đọc nội dung CCCD.
- Dữ liệu nhạy cảm phải được masking theo vai trò.
- Mọi thao tác xem, tải xuống, sửa, duyệt, xuất hồ sơ phải được audit.
- Hỗ trợ phân tách nhiệm vụ (Separation of Duties) đối với thao tác có rủi ro cao.

## 3.3. Ma trận quyền tối thiểu

| Hành động | Applicant | Operator | Approver | Admin |
|---|---:|---:|---:|---:|
| Tạo hồ sơ | Có | Có | Không mặc định | Không mặc định |
| Xem hồ sơ của mình | Có | Theo phân công | Theo phân quyền | Không mặc định |
| Sửa dữ liệu nháp | Có | Có | Không | Không |
| Xác nhận dữ liệu của Applicant | Có | Không thay thế | Không | Không |
| Duyệt nội bộ | Không | Không | Có | Không |
| Ký/nộp thay | Chỉ người có thẩm quyền | Chỉ khi ủy quyền hợp lệ và được phép | Theo thẩm quyền | Không |
| Cấu hình rule/template | Không | Không | Không mặc định | Theo quyền chuyên biệt |
| Xem audit | Phần của mình | Theo phân công | Theo phạm vi | Metadata kỹ thuật |

---

# 4. Kiến trúc tổng thể tích hợp Vạn An

## 4.1. Nguyên tắc kiến trúc

1. **Reuse-first**: tái sử dụng Gateway, Identity, CoreHub, Metering, logging, deployment và các năng lực hiện có.
2. **Modular-first**: triển khai BFC như module/domain trong hệ thống hiện tại; chỉ tách service khi có lý do đo được.
3. **No duplicate master data**: không tạo bản sao độc lập của Customer, Tenant, BusinessProfile hoặc Accounting.
4. **API contract first**: mọi tích hợp nội bộ phải có DTO/API contract và version.
5. **Event-driven where useful**: chỉ phát event cho nghiệp vụ bất đồng bộ; không thêm NATS/RabbitMQ nếu chưa chứng minh nhu cầu và hạ tầng.
6. **Graceful degradation**: dịch vụ nhà nước/đối tác lỗi không làm mất hồ sơ hoặc khóa toàn bộ chức năng chuẩn bị hồ sơ.
7. **Human authority preserved**: hệ thống hỗ trợ quy trình, không chiếm quyền quyết định/ký/xác thực của cá nhân hoặc cơ quan nhà nước.

## 4.2. Sơ đồ logic

```text
Client Experience
  ├── Vạn An Web / Mobile
  ├── Conversational Entry / AI Assistant
  └── Operator Workspace
          |
          v
Gateway + Identity + Authorization
          |
          v
CoreHub (System of Record)
  ├── Customer / Identity Reference
  ├── Tenant Registry
  ├── BusinessProfile
  ├── BFC Case & Workflow
  ├── Consent & Authorization Records
  └── Audit / Outbox
          |
          +---------------------------+
          |                           |
          v                           v
BFC Domain Module                Existing Ecosystem
  ├── Intake & IDP               ├── ShopERP
  ├── Legal Rule Engine           ├── Accounting Engine
  ├── Document Assembly           ├── Metering
  ├── Submission Adapter          ├── KhachLink
  ├── Case Tracking               └── Tenant AI
  └── Compliance Tasks
          |
          v
External Adapter Boundary
  ├── Official Government API (only if verified)
  ├── Assisted Submission
  ├── Approved RPA (optional, gated)
  ├── E-signature Provider
  ├── E-invoice Provider
  └── OCR/LLM Provider
```

## 4.3. Vai trò của các hệ thống hiện có

| Thành phần | Trách nhiệm trong BFC | Không được làm |
|---|---|---|
| Gateway | API entry, authentication, rate limit, authorization | Chứa luật nghiệp vụ đăng ký |
| CoreHub | Master data, BusinessProfile, Tenant linkage, case reference, event/outbox | Lưu file CCCD dạng public |
| BFC Domain | Workflow, rule orchestration, hồ sơ, trạng thái, adapter | Tạo hệ Customer/Tenant thứ hai |
| ShopERP | Nhận cấu hình vận hành sau khi Tenant được duyệt | Là nơi lưu hồ sơ pháp lý gốc |
| Accounting Engine | Cấu hình chế độ kế toán và nghiệp vụ theo loại chủ thể sau khi xác minh | Tự kết luận nghĩa vụ pháp lý từ một mã ngành đơn lẻ |
| Metering | Đo và tính phí dịch vụ Vạn An | Tự phát sinh phí khi chưa có order/consent |
| KhachLink | Kênh liên hệ/chăm sóc khách hàng nếu phù hợp | Lưu dữ liệu định danh nhạy cảm không cần thiết |
| Tenant AI | Hỗ trợ hội thoại, hướng dẫn, thu thập nhu cầu | Tự đưa ra kết luận pháp lý hoặc tự phê duyệt |
| Sync Worker | Đồng bộ sự kiện/cấu hình đến Edge khi có nhu cầu | Đồng bộ CCCD/tài liệu pháp lý xuống Edge |

## 4.4. Triển khai vật lý

- Ưu tiên triển khai cùng mô hình hạ tầng Docker Compose/GitHub Actions/GHCR hiện hữu của Vạn An.
- Không tạo thêm VPS hoặc cluster riêng chỉ vì có BFC.
- BFC API/worker có thể chạy trong deployment hiện tại hoặc tách container riêng khi có benchmark.
- PostgreSQL/CoreHub là nguồn dữ liệu chuẩn cho hồ sơ nghiệp vụ.
- Object storage riêng tư dùng cho tài liệu, có encryption và signed URL thời hạn ngắn.
- SQLite Edge của ShopERP không lưu hồ sơ pháp lý gốc hoặc ảnh định danh.
- Không yêu cầu static IP riêng cho từng Tenant.
- Chỉ thêm broker nếu outbox/queue hiện tại không đáp ứng throughput, retry, ordering hoặc isolation đã đo.

## 4.5. Các module nội bộ

| Module | Trách nhiệm |
|---|---|
| `Bfc.Intake` | Tạo hồ sơ, câu hỏi động, checklist |
| `Bfc.DocumentIntelligence` | OCR/QR, extraction, confidence |
| `Bfc.LegalRules` | Rule registry, rule evaluation, legal source |
| `Bfc.BusinessProfile` | Chuẩn hóa dữ liệu chủ thể kinh doanh |
| `Bfc.DocumentAssembly` | Template, render, version, checksum |
| `Bfc.Workflow` | State machine, task assignment, approval |
| `Bfc.Submission` | Official API / assisted / RPA adapter |
| `Bfc.Compliance` | Nghĩa vụ, lịch nhắc, amendment |
| `Bfc.Provisioning` | Tạo liên kết BusinessProfile–Tenant và khởi tạo dịch vụ |
| `Bfc.Audit` | Audit trail và evidence index |

Tên namespace/project chỉ là đề xuất; Phase 0 phải kiểm tra convention và codebase trước khi tạo project mới.

---

# 5. Quy trình nghiệp vụ chuẩn

## 5.1. Luồng tổng thể

```text
START
  |
  v
Customer creates request
  |
  v
Select procedure + business type
  |
  v
Collect data, documents, consent
  |
  v
IDP extraction + customer correction
  |
  v
Legal rule evaluation
  |
  +---- Missing / conflict / risk ----> Human review task
  |                                      |
  |<-------------------------------------+
  |
  v
Generate draft documents
  |
  v
Applicant reviews and confirms
  |
  v
Internal review / approval
  |
  v
Submission readiness check
  |
  +---- External channel unavailable --> Assisted submission
  |
  v
Authorized person signs / submits
  |
  v
Track receipt and government response
  |
  +---- Amendment requested --> Correction workflow
  |
  v
Approved result verified
  |
  v
Create / update BusinessProfile
  |
  v
Customer confirms Vạn An service package
  |
  v
Provision Tenant / ShopERP / Accounting
  |
  v
Compliance calendar + close case
```

## 5.2. Quy trình thành lập mới

- Applicant chọn HKD hoặc loại hình doanh nghiệp được hỗ trợ.
- Hệ thống hỏi theo từng bước; không bắt buộc tải mọi tài liệu nếu thủ tục không yêu cầu.
- Hệ thống hiển thị lý do cần từng dữ liệu/tài liệu.
- OCR chỉ tạo dữ liệu gợi ý; Applicant phải kiểm tra và xác nhận.
- Rule Engine đánh giá thiếu dữ liệu, mâu thuẫn và các điều kiện cần chuyên viên.
- Sinh hồ sơ dựa trên template đúng loại thủ tục và phiên bản.
- Applicant xem và xác nhận nội dung cuối.
- Operator rà soát; Approver duyệt theo ma trận.
- Submission Adapter hướng dẫn nộp hoặc tích hợp phương thức đã xác minh.
- Kết quả được tải lên/nhận về, xác minh và lưu cùng nguồn.
- BusinessProfile được tạo hoặc cập nhật.
- Provisioning chỉ chạy sau khi có kết quả hợp lệ và xác nhận gói dịch vụ.

## 5.3. Quy trình điều chỉnh đăng ký

- Chọn BusinessProfile hiện có.
- Tạo RegistrationCase mới, liên kết case trước.
- Chụp snapshot dữ liệu pháp lý hiện tại.
- Applicant chọn nội dung thay đổi.
- Hệ thống tạo diff giữa dữ liệu hiện tại và dữ liệu đề xuất.
- Rule Engine xác định checklist và phụ thuộc cần rà soát.
- Sinh bộ hồ sơ theo loại thay đổi.
- Duyệt, ký, nộp và theo dõi như luồng thành lập.
- Khi được chấp thuận, tạo BusinessProfile version mới; không ghi đè lịch sử.
- Phát event cập nhật các hệ thống Vạn An có liên quan.

## 5.4. Quy trình hồ sơ bị yêu cầu sửa đổi/bổ sung

- Ghi nhận phản hồi gốc và nguồn nhận.
- Lưu file thông báo nguyên trạng.
- AI có thể tóm tắt và đề xuất trường cần sửa.
- Rule Engine kiểm tra các thay đổi được đề xuất.
- Operator xác nhận nội dung sửa.
- Applicant xác nhận lại nếu nội dung ảnh hưởng đến thông tin đã cam kết.
- Tạo document version mới và submission attempt mới.
- Không sửa hoặc xóa bộ hồ sơ đã nộp trước đó.

## 5.5. Quy trình khởi tạo Tenant

Chỉ thực hiện khi:
1. Kết quả đăng ký đã được xác minh.
2. BusinessProfile hợp lệ.
3. Có mapping với Customer/Owner.
4. Khách hàng chọn gói/dịch vụ.
5. Có consent/order hợp lệ.
6. Không có lỗi trùng mã số doanh nghiệp/mã số thuế hoặc Tenant mapping.

Provisioning phải idempotent: retry không tạo Tenant trùng.

---

# 6. Yêu cầu chức năng

## 6.1. Intake & Case Management

**FR-001** – Tạo RegistrationCase với mã định danh duy nhất.

**FR-002** – Hỗ trợ loại thủ tục cấu hình được: thành lập mới, điều chỉnh, bổ sung thông tin, chấm dứt hoặc thủ tục khác khi được triển khai.

**FR-003** – Hỗ trợ loại chủ thể theo feature flag và legal workflow: HKD, TNHH 1TV, TNHH 2TV, cổ phần, DNTN, HTX.

**FR-004** – Câu hỏi intake phải thay đổi theo loại chủ thể và thủ tục; không hiển thị form chung quá dài.

**FR-005** – Lưu draft tự động, cho phép tiếp tục từ thiết bị khác sau khi xác thực.

**FR-006** – Mỗi trường dữ liệu phải có nguồn: applicant input, OCR, operator input, external verified hoặc derived.

**FR-007** – Cho phép Applicant xem dữ liệu trích xuất và xác nhận/sửa.

**FR-008** – Hiển thị checklist thiếu dữ liệu và lý do cần bổ sung.

**FR-009** – Tách phí dịch vụ, phí nhà nước và phí đối tác; không gộp thành một khoản không minh bạch.

**FR-010** – Cho phép hủy yêu cầu theo chính sách; lưu lý do và xử lý hoàn phí nếu có.

## 6.2. Document Intelligence

**FR-020** – Hỗ trợ JPG, PNG, HEIC, PDF trong giới hạn dung lượng cấu hình.

**FR-021** – Quét malware, kiểm tra MIME thực, giới hạn trang/kích thước và từ chối file không an toàn.

**FR-022** – OCR/QR chỉ xử lý loại giấy tờ đã được cho phép trong cấu hình.

**FR-023** – Mỗi field extraction lưu confidence, nguồn trang/vùng ảnh, model/version và thời điểm xử lý.

**FR-024** – Không dùng tiêu chí “100% chính xác” làm bảo đảm tuyệt đối; dữ liệu trọng yếu phải có xác nhận.

**FR-025** – Không tự suy ra dữ liệu bị che, mờ hoặc thiếu; đánh dấu `NEEDS_REVIEW`.

**FR-026** – Cho phép xóa/thay file đầu vào theo quyền và chính sách retention, đồng thời ghi audit.

**FR-027** – Dữ liệu CCCD/định danh không được gửi sang nhà cung cấp AI bên ngoài nếu chưa được phê duyệt về căn cứ xử lý, hợp đồng, vùng xử lý, retention và biện pháp bảo vệ.

## 6.3. Business Profile & Data Validation

**FR-030** – Quản lý BusinessProfile độc lập với RegistrationCase.

**FR-031** – BusinessProfile có phiên bản và trạng thái xác minh.

**FR-032** – Chuẩn hóa địa chỉ theo danh mục địa giới hành chính có version/effective date.

**FR-033** – Hỗ trợ lưu địa chỉ nguyên văn và địa chỉ chuẩn hóa; không xóa dữ liệu gốc.

**FR-034** – Kiểm tra định dạng mã số định danh, mã số doanh nghiệp/mã số thuế theo rule phù hợp; không coi kiểm tra định dạng là xác minh từ cơ sở dữ liệu nhà nước.

**FR-035** – Tên dự kiến chỉ được đánh dấu `OFFICIALLY_CHECKED` khi đã đối chiếu nguồn chính thức có quyền truy cập; nếu không, hiển thị `NOT_VERIFIED`.

**FR-036** – Kiểm tra địa chỉ không được tự kết luận căn hộ/chung cư bị cấm kinh doanh chỉ từ chuỗi địa chỉ hoặc bản đồ; cần nguồn và căn cứ phù hợp, trường hợp không chắc chắn chuyển review.

**FR-037** – Quản lý người đại diện, chủ sở hữu, thành viên, cổ đông và vai trò theo loại hình.

**FR-038** – UBO Engine hỗ trợ tiêu chí sở hữu trực tiếp/gián tiếp và quyền kiểm soát theo quy định có hiệu lực; lưu đường đi sở hữu và căn cứ.

**FR-039** – Khi dữ liệu sở hữu không đủ hoặc cấu trúc phức tạp, kết quả phải là `INDETERMINATE` và chuyển review, không tự phỏng đoán.

## 6.4. Legal Rules & Guidance

**FR-040** – Rule có mã, mô tả, nguồn pháp lý, điều/khoản, ngày ban hành, ngày hiệu lực, ngày hết hiệu lực, phạm vi áp dụng và version.

**FR-041** – Rule Engine phải hỗ trợ `PASS`, `FAIL`, `WARNING`, `NEEDS_HUMAN_REVIEW`, `NOT_APPLICABLE`, `INDETERMINATE`.

**FR-042** – Không hard-code một ngưỡng doanh thu/vốn thành quy định pháp luật nếu đó chỉ là ngưỡng quản trị nội bộ.

**FR-043** – Phân biệt ngành nghề đăng ký với điều kiện/giấy phép cần có trước khi hoạt động.

**FR-044** – Gợi ý mã ngành từ mô tả tự nhiên phải hiển thị mức độ phù hợp, mô tả, căn cứ và lựa chọn thay thế; Applicant/Operator xác nhận.

**FR-045** – Cảnh báo ngành nghề có điều kiện phải gắn với hoạt động thực tế, điều kiện chuyên ngành và thời điểm phải đáp ứng.

**FR-046** – Hỗ trợ so sánh HKD và doanh nghiệp bằng bảng giả định; không tự động quyết định thay khách hàng.

**FR-047** – Mọi kết quả tư vấn AI phải ghi rõ đây là gợi ý tự động, thời điểm và bộ rule được sử dụng.

**FR-048** – Có quy trình cập nhật rule khi văn bản pháp luật thay đổi; rule mới không được áp dụng hồi tố ngoài quy định.

## 6.5. Document Assembly

**FR-050** – Template được quản lý theo loại chủ thể, thủ tục, cơ quan tiếp nhận, phiên bản và thời gian hiệu lực.

**FR-051** – Template phải có người duyệt trước khi publish.

**FR-052** – Sinh tài liệu chỉ từ dữ liệu đã xác nhận hoặc field được đánh dấu rõ là chưa xác nhận.

**FR-053** – Mỗi tài liệu có document ID, version, checksum, template version và generated timestamp.

**FR-054** – Lưu bản preview, bản final, bản ký và bản đã nộp như các artifact riêng.

**FR-055** – Định dạng file, dung lượng và cách ký tuân theo yêu cầu thực tế của từng kênh tiếp nhận; không mặc định mọi tài liệu đều phải PDF/A.

**FR-056** – Không cho sửa trực tiếp file final đã nộp; mọi thay đổi tạo version mới.

**FR-057** – Hỗ trợ checklist tài liệu theo từng thủ tục, tránh tạo tài liệu không cần thiết.

## 6.6. Workflow, Approval & Submission

**FR-060** – Workflow dùng state machine có transition được kiểm soát.

**FR-061** – Mỗi transition ghi actor, timestamp, reason, evidence và correlation ID.

**FR-062** – Hỗ trợ phân công Operator, reviewer và approver.

**FR-063** – Submission Adapter hỗ trợ:
- `OFFICIAL_API` khi có API và quyền chính thức.
- `ASSISTED_MANUAL` làm phương thức fallback mặc định.
- `RPA_APPROVED` chỉ bật sau đánh giá pháp lý, bảo mật, điều khoản sử dụng và kiểm thử.

**FR-064** – RPA không được lưu hoặc tự sử dụng mật khẩu, OTP, tài khoản cá nhân/VNeID hay vượt cơ chế bảo vệ.

**FR-065** – Trước khi nộp phải có Submission Readiness Check và xác nhận của người có thẩm quyền.

**FR-066** – Mỗi lần nộp là một `SubmissionAttempt` riêng, có payload/document snapshot, kênh, thời gian, người thực hiện và kết quả.

**FR-067** – Hỗ trợ retry có kiểm soát; không retry mù khi chưa xác định lần nộp trước có thành công hay không.

**FR-068** – Theo dõi trạng thái từ nguồn chính thức nếu có; nếu không, Operator cập nhật và đính kèm bằng chứng.

**FR-069** – Không tuyên bố theo dõi real-time nếu nguồn bên ngoài chỉ hỗ trợ polling hoặc cập nhật thủ công.

**FR-070** – Phân tích thông báo sửa đổi bằng AI chỉ tạo đề xuất; Operator xác nhận trước khi cập nhật hồ sơ.

## 6.7. Consent, Authorization & Signature

**FR-080** – Lưu consent theo mục đích, nội dung, phiên bản thông báo, actor, timestamp và phương thức xác nhận.

**FR-081** – Lưu văn bản ủy quyền và phạm vi ủy quyền, thời hạn, người ủy quyền/người được ủy quyền.

**FR-082** – Không coi việc đăng nhập tài khoản Vạn An là sự đồng ý mặc nhiên cho mọi xử lý dữ liệu hoặc giao dịch pháp lý.

**FR-083** – Không tích hợp điều khiển VNeID nếu không có API/cơ chế chính thức và quyền tương ứng.

**FR-084** – Chữ ký số được thực hiện bởi chủ thể có thẩm quyền thông qua nhà cung cấp hợp lệ và quy trình được chấp thuận.

**FR-085** – Lưu bằng chứng chữ ký/kết quả xác minh, không lưu private key hoặc bí mật xác thực của khách hàng.

## 6.8. Post-Registration & Provisioning

**FR-090** – Khi kết quả được xác minh, cho phép tạo BusinessProfile hoặc cập nhật version mới.

**FR-091** – Kiểm tra trùng mã số doanh nghiệp/mã số thuế và mapping trước khi tạo.

**FR-092** – Tạo Tenant chỉ khi khách hàng lựa chọn gói và có order/consent hợp lệ.

**FR-093** – Provisioning phải idempotent và có trạng thái từng bước.

**FR-094** – Khởi tạo cấu hình ShopERP theo template ngành nghề/loại hình, nhưng cho phép người vận hành xác nhận.

**FR-095** – Cấu hình Accounting Engine theo loại chủ thể, kỳ áp dụng và chế độ kế toán đã xác minh.

**FR-096** – Không tự động bật hóa đơn điện tử, mua chữ ký số, đặt khắc dấu hoặc tạo thanh toán nếu chưa có chấp thuận và quy trình đối tác hợp lệ.

**FR-097** – Nếu provisioning thất bại, hồ sơ pháp lý vẫn giữ trạng thái đã được chấp thuận; có thể retry provisioning độc lập.

**FR-098** – Phát event cho các module liên quan sau khi BusinessProfile version được commit.

## 6.9. Compliance Lifecycle

**FR-100** – Tạo ComplianceTask từ rule có nguồn và ngày hiệu lực.

**FR-101** – Mỗi task có due date, owner, trạng thái, mức độ ưu tiên, nguồn và hướng dẫn.

**FR-102** – Nhắc việc qua kênh đã được khách hàng đồng ý; có giới hạn tần suất và opt-out.

**FR-103** – Không tạo lịch nghĩa vụ dựa trên phỏng đoán; task chưa xác minh phải được đánh dấu `REVIEW_REQUIRED`.

**FR-104** – Cho phép khởi tạo RegistrationCase điều chỉnh từ BusinessProfile.

**FR-105** – Hỗ trợ lịch sử nghĩa vụ và bằng chứng hoàn thành.

---

# 7. State machine và xử lý lỗi

## 7.1. Trạng thái RegistrationCase

Các trạng thái tối thiểu:

- `DRAFT`
- `INTAKE_IN_PROGRESS`
- `DOCUMENTS_UPLOADED`
- `EXTRACTION_IN_PROGRESS`
- `NEEDS_APPLICANT_CONFIRMATION`
- `VALIDATION_IN_PROGRESS`
- `NEEDS_INFORMATION`
- `PENDING_LEGAL_REVIEW`
- `DOCUMENTS_GENERATED`
- `PENDING_APPLICANT_APPROVAL`
- `PENDING_INTERNAL_APPROVAL`
- `READY_FOR_SUBMISSION`
- `SUBMISSION_IN_PROGRESS`
- `SUBMITTED`
- `GOVERNMENT_PROCESSING`
- `AMENDMENT_REQUIRED`
- `APPROVED`
- `REJECTED`
- `CANCELLED`
- `ON_HOLD`
- `CLOSED`

## 7.2. Nguyên tắc transition

- Không cho client tự gửi trạng thái tùy ý.
- Mọi transition được kiểm tra tại server.
- Mỗi transition phải có actor và reason.
- Không chuyển `APPROVED` chỉ vì file được upload; phải có bước xác minh kết quả.
- `CLOSED` không xóa dữ liệu; chỉ kết thúc workflow.
- `CANCELLED` không đồng nghĩa xóa hồ sơ.
- Trạng thái tích hợp bên ngoài được lưu riêng với trạng thái nghiệp vụ nội bộ.

## 7.3. Retry và idempotency

Các thao tác bắt buộc có idempotency:
- Tạo BusinessProfile.
- Provision Tenant.
- Tạo order dịch vụ.
- Gửi yêu cầu đến nhà cung cấp.
- Ghi nhận SubmissionAttempt.
- Phát và xử lý domain event.

Sử dụng `idempotency_key`, unique constraint và outbox/inbox phù hợp. Không dựa riêng vào kiểm tra ở UI.

## 7.4. Failure handling

| Lỗi | Hành vi |
|---|---|
| OCR timeout | Giữ file, retry có giới hạn hoặc chuyển nhập tay |
| LLM unavailable | Dùng rule tĩnh/checklist; không chặn toàn bộ hồ sơ |
| Legal rule chưa cập nhật | Đánh dấu review; không tự kết luận hợp lệ |
| Government portal unavailable | Chuyển Assisted Submission / chờ xử lý |
| RPA selector mismatch | Dừng worker, quarantine job, cảnh báo |
| E-sign provider unavailable | Giữ hồ sơ ở trạng thái chờ ký |
| Provisioning failure | Retry riêng, không làm mất kết quả đăng ký |
| Duplicate callback/event | Idempotent, không tạo tác động lặp |
| File corruption | Giữ audit, yêu cầu tải lại |
| Data conflict | Không tự ghi đè; tạo task xác minh |

---

# 8. Mô hình dữ liệu

## 8.1. Nguyên tắc

- CoreHub giữ định danh Customer, Tenant và BusinessProfile chuẩn.
- BFC giữ RegistrationCase, workflow, document metadata, consent, submission và compliance task.
- Tài liệu nhị phân lưu ở private object storage; database lưu metadata và reference.
- Không lưu dữ liệu CCCD trùng lặp ở nhiều module.
- Dữ liệu pháp lý phải có version và provenance.
- Không dùng một JSON blob duy nhất làm nguồn dữ liệu chuẩn cho toàn bộ hồ sơ.

## 8.2. Entity đề xuất

| Entity | Trường/ý nghĩa chính |
|---|---|
| `BusinessProfile` | business_id, legal_name, entity_type, tax_id, registration_no, status, current_version |
| `BusinessProfileVersion` | business_id, version, effective_from, source_case_id, snapshot |
| `RegistrationCase` | case_id, case_type, entity_type, applicant_id, business_id, status |
| `CaseParty` | case_id, party_id, role, authority_scope |
| `PartyProfile` | party_id, identity_reference, contact_reference, masked attributes |
| `OwnershipInterest` | owner_party_id, owned_entity_id, percentage, voting_rights, valid_from/to |
| `ControlRight` | party_id, controlled_entity_id, control_type, evidence_ref |
| `AddressRecord` | raw_address, normalized_address, admin_code_version, verification_status |
| `BusinessActivity` | code, description, is_primary, rule_version, review_status |
| `LegalDocument` | document_id, case_id, doc_type, version, storage_ref, checksum |
| `DocumentExtraction` | document_id, field, value, confidence, source_region, model_version |
| `ConsentRecord` | subject, purpose, notice_version, method, timestamp, evidence |
| `AuthorizationRecord` | grantor, grantee, scope, valid_from/to, document_ref |
| `LegalRule` | rule_id, version, source, effective_from/to, rule_status |
| `RuleEvaluation` | case_id, rule_id/version, result, evidence, evaluated_at |
| `WorkflowTask` | task_id, case_id, task_type, assignee, due_at, status |
| `ApprovalRecord` | case_id, approver, decision, reason, timestamp |
| `SubmissionAttempt` | attempt_id, case_id, channel, external_ref, submitted_by, status |
| `GovernmentResponse` | attempt_id, response_type, source, received_at, artifact_ref |
| `ComplianceTask` | business_id, obligation_code, due_date, status, source_rule |
| `ProvisioningJob` | business_id, tenant_id, package_id, step, status, idempotency_key |
| `AuditEvent` | actor, action, object, timestamp, correlation_id, evidence_ref |

## 8.3. Quan hệ cốt lõi

```text
Customer
  └── Applicant / Party
        └── RegistrationCase
              ├── CaseParty
              ├── LegalDocument
              │     └── DocumentExtraction
              ├── RuleEvaluation
              ├── WorkflowTask
              ├── ApprovalRecord
              ├── SubmissionAttempt
              │     └── GovernmentResponse
              └── BusinessProfile (after verified approval)
                    ├── BusinessProfileVersion
                    ├── OwnershipInterest
                    ├── ComplianceTask
                    └── Tenant linkage (CoreHub)
```

## 8.4. JSON minh họa – không phải schema cuối

```json
{
  "caseId": "uuid",
  "caseType": "NEW_HOUSEHOLD_BUSINESS",
  "entityType": "HOUSEHOLD_BUSINESS",
  "status": "NEEDS_APPLICANT_CONFIRMATION",
  "applicant": {
    "customerId": "corehub-customer-id",
    "partyId": "party-id"
  },
  "business": {
    "businessProfileId": null,
    "proposedLegalName": "Tên dự kiến",
    "activities": [],
    "address": {
      "raw": "Địa chỉ do khách hàng nhập",
      "normalized": null,
      "verificationStatus": "NOT_VERIFIED"
    }
  },
  "documents": [
    {
      "documentId": "document-id",
      "type": "IDENTITY_DOCUMENT",
      "version": 1,
      "extractionStatus": "COMPLETED",
      "applicantConfirmed": false
    }
  ],
  "legalEvaluation": {
    "ruleSetVersion": "VN-REG-2026-XX",
    "overallStatus": "NEEDS_HUMAN_REVIEW",
    "items": []
  },
  "submission": {
    "channel": "ASSISTED_MANUAL",
    "attempts": []
  },
  "provisioning": {
    "requested": false,
    "tenantId": null,
    "status": "NOT_STARTED"
  }
}
```

---

# 9. API và Event Contract

## 9.1. API nội bộ đề xuất

API phải tuân theo chuẩn Gateway hiện hữu; đường dẫn dưới đây là logical contract, không phải yêu cầu tạo endpoint trùng nếu codebase đã có API tương đương.

| Method | Logical endpoint | Mục đích |
|---|---|---|
| POST | `/bfc/cases` | Tạo hồ sơ |
| GET | `/bfc/cases/{id}` | Xem hồ sơ |
| PATCH | `/bfc/cases/{id}/draft` | Cập nhật draft |
| POST | `/bfc/cases/{id}/documents` | Upload tài liệu |
| POST | `/bfc/documents/{id}/extract` | Yêu cầu extraction |
| POST | `/bfc/cases/{id}/confirm-data` | Applicant xác nhận dữ liệu |
| POST | `/bfc/cases/{id}/evaluate` | Chạy rule evaluation |
| POST | `/bfc/cases/{id}/generate-documents` | Sinh tài liệu |
| POST | `/bfc/cases/{id}/submit-for-review` | Gửi duyệt |
| POST | `/bfc/cases/{id}/approvals` | Ghi quyết định duyệt |
| POST | `/bfc/cases/{id}/submission-attempts` | Ghi lần nộp |
| POST | `/bfc/cases/{id}/responses` | Ghi nhận phản hồi |
| POST | `/bfc/cases/{id}/verify-result` | Xác minh kết quả |
| POST | `/bfc/businesses/{id}/provision` | Khởi tạo Tenant/dịch vụ |
| GET | `/bfc/businesses/{id}/compliance-tasks` | Danh sách nghĩa vụ |

## 9.2. Domain events đề xuất

- `BfcCaseCreated`
- `BfcApplicantDataConfirmed`
- `BfcValidationCompleted`
- `BfcLegalReviewRequired`
- `BfcDocumentsGenerated`
- `BfcCaseApprovedInternally`
- `BfcSubmissionRecorded`
- `BfcAmendmentRequested`
- `BfcRegistrationVerified`
- `BusinessProfileCreated`
- `BusinessProfileVersionChanged`
- `TenantProvisioningRequested`
- `TenantProvisioningCompleted`
- `ComplianceTaskCreated`

## 9.3. Quy tắc event

- Dùng transactional outbox nếu event phải nhất quán với transaction dữ liệu.
- Consumer phải idempotent.
- Event có `eventId`, `occurredAt`, `aggregateId`, `aggregateVersion`, `correlationId`, `schemaVersion`.
- Không đưa CCCD, ảnh giấy tờ hoặc dữ liệu nhạy cảm vào event payload.
- Event chỉ mang ID/reference tối thiểu; consumer lấy dữ liệu theo quyền.
- Không giả định event broker cụ thể trước khi audit hạ tầng hiện có.

---

# 10. Bảo mật, quyền riêng tư và tuân thủ dữ liệu

## 10.1. Nguyên tắc

- Data minimization: chỉ thu thập dữ liệu cần thiết cho thủ tục và dịch vụ đã chọn.
- Purpose limitation: mỗi mục đích xử lý phải được xác định.
- Least privilege: quyền tối thiểu.
- Tenant isolation: không truy cập chéo hồ sơ.
- Encryption in transit và at rest.
- Evidence-based consent.
- Retention theo loại dữ liệu và nghĩa vụ; không dùng một mốc xóa 30 ngày cho mọi dữ liệu.
- Không dùng dữ liệu khách hàng để huấn luyện mô hình nếu chưa có căn cứ và chấp thuận phù hợp.

## 10.2. Kiểm soát bắt buộc

**SEC-001** – TLS cho mọi kết nối mạng; cấu hình cipher/protocol theo baseline bảo mật Vạn An.

**SEC-002** – Object storage private; không public bucket.

**SEC-003** – Signed URL ngắn hạn, scope đúng file và quyền.

**SEC-004** – Mã hóa dữ liệu nhạy cảm; quản lý key tách khỏi database.

**SEC-005** – Mask số định danh trên UI/log.

**SEC-006** – Không ghi nội dung CCCD, token, OTP, secret hoặc file URL có quyền truy cập vào log.

**SEC-007** – Audit việc xem/tải/xuất dữ liệu nhạy cảm.

**SEC-008** – Phân quyền theo case assignment và Tenant scope.

**SEC-009** – Có quy trình revoke quyền nhân viên/đối tác khi kết thúc nhiệm vụ.

**SEC-010** – Backup được mã hóa; retention và xóa backup theo chính sách đã công bố.

**SEC-011** – Có incident response cho lộ lọt dữ liệu, truy cập trái phép và gửi nhầm tài liệu.

**SEC-012** – Kiểm soát nhà cung cấp xử lý dữ liệu: hợp đồng, vị trí xử lý, subprocessor, retention, xóa dữ liệu và thông báo sự cố.

## 10.3. Retention

Không áp dụng mặc định “xóa ảnh CCCD sau 30 ngày kể từ ngày cấp phép”. Cần lập ma trận retention theo:
- Bản gốc do khách hàng cung cấp.
- Dữ liệu trích xuất.
- Hồ sơ đã nộp.
- Kết quả cấp phép.
- Consent/ủy quyền.
- Audit.
- Dữ liệu kế toán/thanh toán.
- Bản sao lưu.

Mỗi loại phải có:
- Mục đích.
- Căn cứ xử lý.
- Thời hạn lưu.
- Người chịu trách nhiệm.
- Quy trình xóa/ẩn danh.
- Ngoại lệ legal hold.
- Xử lý trên backup và bên xử lý thuê ngoài.

## 10.4. AI privacy boundary

- Không gửi tài liệu định danh nguyên bản ra ngoài nếu chưa qua privacy/security approval.
- Ưu tiên OCR/local processing hoặc redaction trước khi gọi LLM.
- LLM chỉ nhận dữ liệu tối thiểu cần thiết.
- Không để model tự gọi hành động ký, nộp, thanh toán hoặc tạo Tenant.
- Mọi nội dung AI sinh phải được phân biệt với dữ liệu nguồn.
- Prompt injection từ file/tài liệu phải được xem là dữ liệu không đáng tin, không phải chỉ thị hệ thống.

---

# 11. Yêu cầu phi chức năng

## 11.1. Hiệu năng

Các chỉ tiêu dưới đây là mục tiêu nghiệm thu sau benchmark, không phải giả định đã đạt:

| Mã | Chỉ tiêu đề xuất |
|---|---|
| NFR-P01 | 95% API đọc/ghi metadata nội bộ dưới 800ms ở tải mục tiêu, không tính dịch vụ ngoài |
| NFR-P02 | Upload hỗ trợ file lớn theo streaming/resumable nếu cần; không giữ toàn bộ file trong RAM |
| NFR-P03 | OCR/LLM xử lý bất đồng bộ; UI có trạng thái và khả năng tiếp tục |
| NFR-P04 | Document generation mục tiêu dưới 10 giây cho bộ hồ sơ thông thường trên cấu hình benchmark |
| NFR-P05 | Queue có concurrency limit, retry policy và dead-letter/quarantine |
| NFR-P06 | Không yêu cầu 20 browser RPA đồng thời trong MVP |
| NFR-P07 | Hiệu năng phải được đo trên cấu hình VPS hiện hữu trước khi đề xuất tăng tài nguyên |

## 11.2. Availability & Recovery

- BFC không được làm ảnh hưởng luồng bán hàng ShopERP/Gateway.
- Worker lỗi không làm mất case hoặc file đã lưu.
- Có retry/backoff và dead-letter handling.
- Có backup/restore test.
- Có runbook cho lỗi object storage, database, OCR, provider và external portal.
- RTO/RPO phải được xác định cùng baseline vận hành hiện tại, không tự đặt con số vượt khả năng hạ tầng.

## 11.3. Maintainability

- Rule/template/version được quản lý dữ liệu, không hard-code rải rác.
- Có migration và rollback plan.
- Không dùng `EnsureCreated` cho production database.
- Có unit/integration/E2E test.
- Không tạo stub/mock trong đường chạy production mà không được đánh dấu rõ.
- Feature flag cho từng loại thủ tục và adapter.
- API/event có schema version.
- Có structured logging, metrics và correlation ID.

## 11.4. Observability

Dashboard tối thiểu:
- Số hồ sơ theo trạng thái.
- Hồ sơ quá SLA nội bộ.
- Tỷ lệ thiếu tài liệu.
- Tỷ lệ OCR cần sửa.
- Tỷ lệ hồ sơ phải review.
- Tỷ lệ hồ sơ bị yêu cầu bổ sung.
- Thời gian xử lý nội bộ theo từng bước.
- Lỗi adapter và provider.
- Provisioning success/failure.
- Chi phí OCR/LLM trên mỗi hồ sơ.
- Số lần truy cập/tải dữ liệu nhạy cảm.

Không đo thời gian xử lý của cơ quan nhà nước như SLA của Vạn An.

---

# 12. AI, OCR và Rule Engine – ranh giới trách nhiệm

## 12.1. AI được phép

- Nhận dạng tài liệu và gợi ý loại tài liệu.
- Trích xuất trường dữ liệu.
- Phát hiện dữ liệu thiếu/mâu thuẫn.
- Gợi ý ngành nghề từ mô tả.
- Tóm tắt hướng dẫn và thông báo.
- Đề xuất câu hỏi tiếp theo.
- Tạo bản nháp nội dung giải thích.

## 12.2. AI không được tự quyết

- Kết luận hồ sơ chắc chắn hợp lệ.
- Kết luận cuối cùng về UBO trong trường hợp chưa đủ bằng chứng.
- Tự chọn loại hình doanh nghiệp thay khách hàng.
- Tự xác nhận danh tính.
- Tự ký, nộp hoặc đại diện pháp lý.
- Tự sửa dữ liệu đã được Applicant xác nhận.
- Tự phát sinh thanh toán/đơn hàng.
- Tự tạo Tenant nếu thiếu điều kiện provisioning.

## 12.3. Rule Engine

Rule Engine là nơi thực thi quy tắc xác định được, có version và có thể kiểm thử. Mỗi rule result phải trả:
- Rule ID/version.
- Result.
- Input fields/reference.
- Source/legal citation.
- Explanation.
- Required action.
- Whether human review is required.

AI không được ghi đè kết quả Rule Engine.

---

# 13. Thương mại, đơn hàng và Metering

## 13.1. Sản phẩm dịch vụ

- Gói hỗ trợ đăng ký HKD.
- Gói hỗ trợ thành lập công ty.
- Gói điều chỉnh thông tin.
- Gói rà soát hồ sơ.
- Gói tuân thủ định kỳ.
- Gói khởi tạo vận hành Vạn An.
- Gói SaaS riêng cho Tenant.

Danh mục và giá do hệ thống thương mại hiện có quản lý hoặc tích hợp; BFC không tạo một billing engine riêng.

## 13.2. Nguyên tắc tính phí

- Phân biệt phí dịch vụ Vạn An, phí nhà nước và phí đối tác.
- Báo giá trước khi khách hàng xác nhận.
- Ghi rõ phần nào hoàn/không hoàn và điều kiện.
- Không tự động thu phí khi chỉ mới tạo hồ sơ.
- Metering ghi nhận usage; Order/Payment là căn cứ giao dịch.
- Không dùng điểm loyalty hoặc credit dịch vụ thay tiền nếu chưa có chính sách sản phẩm/pháp lý tương ứng.

## 13.3. Chỉ số kinh doanh

- Lead-to-case conversion.
- Case-to-paid conversion.
- Cost per completed case.
- Gross margin theo loại thủ tục.
- Tỷ lệ chuyển đổi sang Tenant Vạn An.
- Tỷ lệ Tenant active sau 30 ngày.
- Recurring revenue từ Compliance/SaaS.
- Tỷ lệ hồ sơ phải làm lại do lỗi nội bộ.

---

# 14. Legal Rule Registry – yêu cầu quản trị pháp luật

## 14.1. Mỗi nguồn pháp lý phải lưu

- Số hiệu và tên văn bản.
- Cơ quan ban hành.
- Ngày ban hành.
- Ngày hiệu lực.
- Ngày hết hiệu lực nếu có.
- Văn bản sửa đổi/thay thế.
- Điều/khoản áp dụng.
- URL nguồn chính thức.
- Ngày kiểm tra gần nhất.
- Người xác minh.
- Trạng thái: draft, verified, superseded, revoked.

## 14.2. Không hard-code quy định trong prompt

Ví dụ:
- Ngưỡng doanh thu thuế.
- Điều kiện hóa đơn.
- Thời hạn góp vốn.
- Tiêu chí UBO.
- Danh mục ngành nghề có điều kiện.
- Biểu mẫu và phụ lục.

Các quy định phải là dữ liệu có version hoặc rule code được quản lý, có test cases và ngày hiệu lực.

## 14.3. Baseline pháp lý cần xác minh khi triển khai

Danh sách dưới đây là điểm khởi đầu, không thay thế legal review tại ngày triển khai:

1. Luật Doanh nghiệp 2020 và Luật sửa đổi 76/2025/QH15.
2. Nghị định 168/2025/NĐ-CP về đăng ký doanh nghiệp.
3. Nghị định 296/2026/NĐ-CP sửa đổi, bổ sung Nghị định 168/2025/NĐ-CP.
4. Thông tư 68/2025/TT-BTC về biểu mẫu đăng ký doanh nghiệp và HKD; kiểm tra văn bản hợp nhất/sửa đổi đang có hiệu lực tại ngày phát hành.
5. Luật Hợp tác xã 2023 và văn bản hướng dẫn; Nghị định 295/2026/NĐ-CP về đăng ký tổ hợp tác, HTX, liên hiệp HTX khi triển khai workflow HTX.
6. Luật Bảo vệ dữ liệu cá nhân 91/2025/QH15 và văn bản hướng dẫn/triển khai có hiệu lực.
7. Quy định về giao dịch điện tử, chữ ký số, định danh và xác thực điện tử có liên quan.
8. Quy định thuế, hóa đơn điện tử và kế toán áp dụng cho từng loại chủ thể; trong đó rà soát Nghị định 68/2026/NĐ-CP, Nghị định 141/2026/NĐ-CP, Thông tư 152/2025/TT-BTC, Thông tư 99/2025/TT-BTC và văn bản sửa đổi/hướng dẫn hiện hành.
9. Quy định ngành nghề đầu tư kinh doanh có điều kiện và điều kiện chuyên ngành.
10. Quy định đầu tư/tiếp cận thị trường đối với nhà đầu tư nước ngoài.

**Điều kiện release:** Legal owner phải xác minh hiệu lực, điều khoản, biểu mẫu và quy trình thực tế. Không phát hành rule chỉ dựa trên tên văn bản hoặc kết quả tìm kiếm tóm tắt.

---

# 15. Acceptance Criteria

## 15.1. MVP – Functional

**AC-001** – Applicant tạo được hồ sơ HKD hoặc TNHH một thành viên theo luồng được bật.

**AC-002** – Hồ sơ có thể lưu nháp, thoát và tiếp tục mà không mất dữ liệu.

**AC-003** – Tài liệu upload được kiểm tra loại file, dung lượng, malware và lưu private.

**AC-004** – Kết quả OCR có confidence và cho phép Applicant xác nhận/sửa.

**AC-005** – Hệ thống phân biệt dữ liệu chưa xác minh với dữ liệu đã xác minh.

**AC-006** – Rule Engine trả kết quả có rule version, nguồn và hành động tiếp theo.

**AC-007** – Template được version hóa; tài liệu sinh ra truy ngược được về dữ liệu và template.

**AC-008** – Hồ sơ có thể hoàn thành bằng Assisted Submission khi không có API/RPA.

**AC-009** – Mọi lần nộp và phản hồi được lưu thành bản ghi riêng.

**AC-010** – Không thể chuyển hồ sơ sang `APPROVED` nếu thiếu bằng chứng kết quả đã xác minh.

**AC-011** – Tạo BusinessProfile không làm trùng dữ liệu chủ thể đã tồn tại.

**AC-012** – Provision Tenant idempotent; chạy lại không tạo Tenant trùng.

**AC-013** – Không phát sinh order hoặc phí đối tác khi chưa có xác nhận hợp lệ.

## 15.2. Security

**AC-020** – User A không thể đọc/tải tài liệu của Case thuộc User B nếu không có quyền.

**AC-021** – Nhân viên không được phân công không thể truy cập hồ sơ ngoài phạm vi.

**AC-022** – Log không chứa số CCCD đầy đủ, OTP, secret hoặc signed URL còn hiệu lực.

**AC-023** – Audit ghi nhận xem/tải/sửa/duyệt/nộp.

**AC-024** – File lưu trữ không thể truy cập công khai.

**AC-025** – Có kiểm thử restore backup và quy trình xử lý yêu cầu dữ liệu.

## 15.3. Reliability

**AC-030** – Worker chết giữa chừng không làm mất case/document đã commit.

**AC-031** – Event phát lại không gây tạo trùng BusinessProfile/Tenant/order.

**AC-032** – External provider lỗi không làm mất hồ sơ và có thể tiếp tục bằng quy trình fallback.

**AC-033** – Có dead-letter/quarantine và công cụ retry có kiểm soát.

## 15.4. Không đặt KPI sai

Không dùng các tiêu chí sau làm điều kiện nghiệm thu MVP:
- OCR 100% chính xác.
- Cơ quan nhà nước xử lý dưới một thời gian cố định.
- RPA nộp hồ sơ dưới 3 phút trong mọi trường hợp.
- VNeID phản hồi real-time nếu không có API chính thức.
- 20 phiên RPA đồng thời khi chưa có nhu cầu/benchmark.

Các chỉ tiêu hiệu năng phải đo trên dữ liệu test đại diện và cấu hình hạ tầng thực tế.

---

# 16. Test Strategy

## 16.1. Unit tests

- Rule version/effective date.
- Ownership graph và control rights.
- Address normalization.
- State transition.
- Idempotency.
- Document version/checksum.
- Consent scope.
- Provisioning state.

## 16.2. Integration tests

- Gateway authentication/authorization.
- CoreHub BusinessProfile/Tenant.
- Object storage private access.
- OCR provider adapter.
- LLM adapter với dữ liệu đã giảm thiểu.
- Document generator.
- Metering/order integration.
- Accounting/ShopERP provisioning.

## 16.3. E2E tests

1. Tạo hồ sơ HKD, upload tài liệu, xác nhận extraction.
2. Tạo hồ sơ TNHH 1TV và sinh bộ hồ sơ.
3. Hồ sơ thiếu dữ liệu được chuyển đúng trạng thái.
4. Hồ sơ có rule cần review không thể tự submit.
5. Assisted Submission hoàn tất với bằng chứng.
6. Hồ sơ bị yêu cầu bổ sung tạo version mới.
7. Kết quả xác minh tạo BusinessProfile.
8. Khách hàng chọn gói và Tenant được provision.
9. Retry provisioning không tạo Tenant trùng.
10. User khác không thể truy cập tài liệu.
11. External provider outage vẫn giữ được workflow.
12. Thay đổi legal rule không làm thay đổi kết quả case lịch sử đã lưu.

## 16.4. Regression protection

- Chạy build toàn solution.
- Chạy guard-check hiện hữu.
- Chạy unit/integration/E2E liên quan.
- Kiểm tra migration và rollback.
- Không sửa Gateway/CoreHub/ShopERP ngoài phạm vi đã được duyệt.
- Không deploy production chỉ dựa trên build pass.

---

# 17. Roadmap triển khai

## Phase 0 – Audit & Feasibility (bắt buộc trước code)

Đầu ra:
- `CODEBASE_GAP_ANALYSIS.md`
- `LEGAL_FEASIBILITY_MATRIX.md`
- `INTEGRATION_ARCHITECTURE.md`
- `DATA_PROTECTION_ASSESSMENT.md`
- `MVP_SCOPE_AND_ESTIMATE.md`

Công việc:
- Audit codebase hiện hữu.
- Tìm module Customer/Tenant/BusinessProfile/Accounting/Metering.
- Xác định API và event đã có.
- Kiểm tra hạ tầng và tài nguyên hiện tại.
- Xác minh biểu mẫu, cơ quan tiếp nhận, phương thức nộp.
- Xác minh API/điều kiện tích hợp của nhà nước, VNeID, chữ ký số.
- Chốt data classification, retention và provider boundary.
- Không code feature trong Phase 0 trừ prototype được phê duyệt riêng.

**Exit gate:** Có xác nhận của Product Owner, Technical Owner và Legal Reviewer.

## Phase 1 – Registration Assistant MVP

Phạm vi:
- HKD.
- TNHH một thành viên.
- Intake có hướng dẫn.
- Upload và OCR có xác nhận.
- Legal Rule Registry cơ bản.
- Document Assembly.
- Operator Workspace.
- Assisted Submission.
- Case tracking.

Không có:
- RPA production.
- Tự động VNeID.
- HTX.
- Nhà đầu tư nước ngoài.
- Tự động đặt dịch vụ đối tác.

**Exit gate:** Có thể xử lý hồ sơ thực tế bằng quy trình có người kiểm soát; audit đầy đủ.

## Phase 2 – CoreHub Business Activation

- BusinessProfile versioning.
- Mapping Customer/Owner.
- Tenant provisioning.
- ShopERP template.
- Accounting configuration.
- Metering/order integration.
- Compliance task cơ bản.

**Exit gate:** Hồ sơ được duyệt có thể chuyển thành Tenant Vạn An mà không tạo dữ liệu trùng.

## Phase 3 – Submission Automation (chỉ khi đủ điều kiện)

- Tích hợp API chính thức nếu được cấp.
- RPA adapter nếu được phép và qua security/legal review.
- Callback/polling theo khả năng kênh.
- Monitoring, circuit breaker, kill switch.
- Assisted Submission luôn là fallback.

**Exit gate:** Có bằng chứng quyền tích hợp, kiểm thử sandbox/production được phép và runbook.

## Phase 4 – Compliance & HTX Expansion

- Amendment workflows mở rộng.
- Compliance calendar nâng cao.
- TNHH nhiều thành viên, cổ phần.
- HTX theo Nghị định 295/2026 và văn bản hướng dẫn đã xác minh.
- Workflow đầu tư nước ngoài theo chuyên viên.
- Báo cáo và phân tích vận hành.

---

# 18. Rủi ro và biện pháp giảm thiểu

| Rủi ro | Mức độ | Biện pháp |
|---|---|---|
| Cổng nhà nước không có API/đổi giao diện | Cao | Assisted Submission; adapter; kill switch |
| Hiểu sai quy định pháp luật | Cao | Legal Rule Registry; legal sign-off |
| Rò rỉ CCCD/hồ sơ | Rất cao | Encryption, RBAC, masking, audit, retention |
| AI trích xuất sai | Cao | Confidence, applicant confirmation, review |
| RPA nộp sai hồ sơ | Cao | Không bật mặc định; pre-submit approval |
| Tạo Tenant trùng | Trung bình | Idempotency, unique mapping |
| Legal rule lỗi thời | Cao | Effective date, source, owner, review cadence |
| Nhà cung cấp AI/OCR ngừng hoạt động | Trung bình | Adapter, fallback, manual entry |
| Chi phí xử lý AI vượt doanh thu | Trung bình | Metering cost per case, quotas |
| Phạm vi MVP phình to | Cao | Feature flags, phase gates |
| HTX bị áp dụng sai quy trình doanh nghiệp | Cao | Workflow và rule set HTX riêng |

---

# 19. Definition of Done và Release Gate

Một feature chỉ được coi là hoàn thành khi:
- Có acceptance criteria.
- Có unit/integration test phù hợp.
- Có authorization test.
- Có audit event.
- Có migration an toàn nếu thay đổi database.
- Có logging/metrics.
- Có xử lý lỗi và retry.
- Có cập nhật tài liệu/API contract.
- Có regression test.
- Build và guard-check đạt.
- Không có stub giả lập trong đường chạy production.
- Được Product Owner/Technical Owner phê duyệt.

Production release cần thêm:
- Legal review đối với rule/template.
- Security review đối với dữ liệu định danh.
- Backup/restore và rollback plan.
- Feature flag và kill switch.
- Runbook và người chịu trách nhiệm vận hành.

---

# 20. Chỉ thị dành cho Devin – Phase 0 Audit

## 20.1. Mục tiêu

Đánh giá mức độ phù hợp của SRS này với codebase Vạn An tại thời điểm audit. Không mặc định rằng bất kỳ module/API nào tồn tại chỉ vì tài liệu đề cập.

## 20.2. Quy tắc bắt buộc

1. Bắt đầu bằng `git status`, branch, commit hiện tại và cấu trúc solution.
2. Đọc project rules, `.rulewindsurf`, `project_state.md`, guard-check và tài liệu kiến trúc hiện hành.
3. Không sửa code, không tạo migration, không deploy.
4. Không tạo project/service mới trong Phase 0.
5. Không đề xuất thay thế module đang chạy nếu chưa có bằng chứng.
6. Mọi kết luận phải gắn file path, symbol/API hoặc bằng chứng cụ thể.
7. Phân loại mỗi yêu cầu:
   - `EXISTS – REUSE`
   - `EXISTS – MODIFY`
   - `MISSING – BUILD`
   - `CONFLICT – RESOLVE`
   - `NOT_APPLICABLE`
   - `BLOCKED – EXTERNAL VERIFICATION`
8. Phân biệt fact trong codebase, giả định, khuyến nghị và câu hỏi cần xác minh.
9. Không tuyên bố API nhà nước/VNeID tồn tại nếu không có tài liệu chính thức và bằng chứng truy cập.
10. Không sửa hệ thống production hoặc dữ liệu thật.

## 20.3. Phạm vi audit

- Gateway authentication/authorization.
- CoreHub Customer/Tenant/BusinessProfile.
- PostgreSQL schema và migration conventions.
- Object storage/file upload.
- Background worker/queue/outbox.
- ShopERP provisioning.
- Accounting Engine.
- Metering/order/payment.
- Notification.
- Audit/logging/observability.
- AI/OCR provider boundary.
- Deployment Docker Compose/GitHub Actions/GHCR.
- Test framework, Playwright E2E, guard-check.
- Privacy/security controls.

## 20.4. Đầu ra bắt buộc

### A. `CODEBASE_GAP_ANALYSIS.md`
- Module hiện có.
- File/class/API liên quan.
- Có thể reuse thế nào.
- Thay đổi tối thiểu.
- Module thiếu.
- Xung đột hoặc rủi ro regression.
- Không đề xuất tạo module trùng.

### B. `LEGAL_FEASIBILITY_MATRIX.md`
Mỗi nghiệp vụ phải có:
- Căn cứ pháp lý.
- Điều/khoản.
- Cơ quan tiếp nhận.
- Biểu mẫu.
- Kênh thực hiện.
- Phương thức tích hợp đã xác minh.
- Yêu cầu người ký/xác thực.
- Điểm HITL.
- Trạng thái xác minh và nguồn.

### C. `INTEGRATION_ARCHITECTURE.md`
- Context diagram.
- Component diagram.
- Sequence diagram.
- API/event reuse.
- Data ownership.
- Failure/retry.
- Deployment impact.
- Ước tính tài nguyên dựa trên benchmark.

### D. `DATA_PROTECTION_ASSESSMENT.md`
- Data inventory.
- Purpose/legal basis cần Legal xác minh.
- Data flow.
- External processors.
- Retention matrix.
- Access control.
- Threat model.
- Incident response gaps.

### E. `MVP_SCOPE_AND_ESTIMATE.md`
- MVP tối thiểu.
- Những gì loại khỏi MVP.
- Dependency.
- Estimate theo task.
- Rủi ro và critical path.
- Exit criteria.

## 20.5. Cách trình bày kết quả

Không chỉ viết “cần tích hợp CoreHub”. Phải chỉ ra:
- CoreHub project nào.
- Entity/service/API nào đang tồn tại.
- Có thể dùng trực tiếp hay cần mở rộng.
- Migration nào có thể cần.
- Tác động đến module khác.
- Test nào chứng minh không phá chức năng hiện hữu.

Kết thúc Phase 0 bằng một khuyến nghị rõ ràng:
- `GO`
- `GO WITH CONDITIONS`
- `NO-GO`

Không được tự chuyển sang Phase 1 khi chưa có phê duyệt.

---

# 21. Nguồn tham chiếu pháp lý và kỹ thuật

Các nguồn dưới đây là điểm khởi đầu để Legal Reviewer xác minh. Không thay thế việc đọc toàn văn, văn bản sửa đổi, văn bản hợp nhất và tình trạng hiệu lực tại ngày triển khai.

1. Nghị định 168/2025/NĐ-CP – đăng ký doanh nghiệp: https://vanban.chinhphu.vn/
2. Nghị định 296/2026/NĐ-CP – sửa đổi Nghị định 168/2025/NĐ-CP: https://quangnam.dms.gov.vn/documents/20182/22561/_VB_1785745908001_VB_Ngh%E1%BB%8B-%C4%91%E1%BB%8Bnh-296-2026-N%C4%90-CP%2BSDBS%2BND%2B168.2025%2BDANG%2KY%2BDOANH%2BNGHIEP.pdf
3. Thông tư 68/2025/TT-BTC – biểu mẫu đăng ký doanh nghiệp/HKD: https://dangkykinhdoanh.gov.vn/vn/pages/ChiTietVanBan.aspx?vID=27044
4. Luật Bảo vệ dữ liệu cá nhân 91/2025/QH15: https://vanban.chinhphu.vn/
5. Nghị định 295/2026/NĐ-CP – đăng ký tổ hợp tác, HTX, liên hiệp HTX: cần Legal Reviewer lấy toàn văn và xác minh.
6. Nghị định 141/2026/NĐ-CP – chính sách thuế HKD/doanh nghiệp: https://xaydungchinhsach.chinhphu.vn/nghi-dinh-so-141-2026-nd-cp-quy-dinh-moi-ve-chinh-sach-thue-doi-voi-ho-kinh-doanh-doanh-nghiep-119260430091642895.htm
7. Thông tư 152/2025/TT-BTC – kế toán HKD/cá nhân kinh doanh: cần kiểm tra văn bản hiện hành và hướng dẫn liên quan.
8. Thông tư 99/2025/TT-BTC – chế độ kế toán doanh nghiệp: cần kiểm tra phạm vi và hiệu lực áp dụng.
9. Cổng thông tin quốc gia về đăng ký doanh nghiệp: https://dangkykinhdoanh.gov.vn/

---

# 22. Quyết định đề xuất

**Đề xuất phê duyệt SRS v2.0 làm baseline cho Phase 0 Audit, chưa phê duyệt triển khai production.**

Thứ tự ưu tiên:
1. Phase 0 Audit.
2. MVP Registration Assistant cho HKD và TNHH 1TV.
3. Assisted Submission và Case Tracking.
4. CoreHub BusinessProfile + Tenant Provisioning.
5. Compliance Lifecycle.
6. Submission automation khi có đủ điều kiện chính thức.
7. Mở rộng HTX và loại hình doanh nghiệp khác.

**Nguyên tắc xuyên suốt:** BFC phải làm Vạn An mạnh hơn bằng cách tái sử dụng CoreHub và các năng lực hiện có; không tạo thêm một hệ thống song song, không làm tăng rủi ro cho ShopERP/Gateway đang vận hành, và không tự động hóa vượt quá quyền hạn pháp lý được xác minh.
