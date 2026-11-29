# Vạn An – Adaptive Industry Experience System
## Strategy & UI/UX Reference Pack

**Mục đích:** cung cấp cho Devin một bộ tài liệu định hướng sản phẩm và tham chiếu UI/UX để đánh giá codebase hiện tại, xác định khoảng cách, đề xuất kiến trúc và lộ trình triển khai. Đây không phải chỉ thị để xây mới toàn bộ hệ thống hoặc sao chép nguyên trạng các mockup.

## Nguyên tắc sản phẩm

1. **Interaction-first:** đưa người dùng đến tương tác phù hợp nhanh nhất, thay vì buộc họ đọc nhiều danh mục hoặc đi qua nhiều tầng điều hướng.
2. **Conversation-when-needed:** dùng chat/voice/video khi cần tư vấn, làm rõ yêu cầu, hỗ trợ hoặc kết nối con người; không biến mọi thao tác thành chatbot.
3. **Action-oriented:** những việc rõ ràng như đặt lịch, đặt món, mua hàng, đăng ký, theo dõi đơn, nhận nhiệm vụ phải có hành động trực tiếp.
4. **Adaptive by industry and role:** cùng một nền tảng tương tác, nhưng cấu trúc trải nghiệm thay đổi theo ngành, vai trò và ngữ cảnh.
5. **Tenant isolation:** AI, dữ liệu, lịch sử tương tác và quyền truy cập phải được giới hạn đúng tenant và đúng quyền.
6. **Reuse before rebuild:** Devin phải kiểm tra codebase và dịch vụ hiện có trước khi đề xuất thêm service, database, event bus hoặc Conversation Core mới.

## Cấu trúc bộ tài liệu

- `01_PRODUCT_VISION.md` – vision, nguyên tắc và định vị trải nghiệm.
- `02_FOUNDATION_PATTERNS.md` – 5 mẫu trải nghiệm nền tảng.
- `03_INDUSTRY_TEMPLATES.md` – 35 mẫu trải nghiệm tham chiếu cho 7 ngành.
- `04_ROLE_BASED_EXPERIENCE.md` – 5 nhóm người dùng và nhu cầu giao diện.
- `05_ADAPTIVE_ARCHITECTURE.md` – kiến trúc logic đề xuất và các ranh giới cần kiểm chứng.
- `06_ROADMAP_AND_ACCEPTANCE.md` – lộ trình, KPI, tiêu chí nghiệm thu.
- `images/` – infographic và UI/UX reference boards.

## Hướng dẫn sử dụng hình ảnh

Hình ảnh là **visual direction / concept reference**, không phải pixel-perfect specification. Một số chữ nhỏ trong hình có thể bị biến dạng do quá trình tạo ảnh; không dùng ảnh làm nguồn dữ liệu cho nội dung chữ, số liệu, business rules hoặc yêu cầu pháp lý. Nội dung chuẩn nằm trong các file Markdown.

## Yêu cầu bắt buộc đối với Devin

Trước khi implement:
- Audit codebase thực tế; dẫn chứng bằng đường dẫn file, class, endpoint, schema, test.
- Phân loại từng nhận định: `Verified`, `Assumption`, `Gap`, `Decision Required`.
- Đối chiếu tính năng đã có để tránh duplicate platform/service.
- Không giản lược phạm vi, không thay thế tính năng bằng stub/mock/demo.
- Đưa ra phương án tận dụng hệ thống hiện tại và phương án thay đổi tối thiểu.
- Nêu rõ dependency, migration, backward compatibility, security, tenant isolation, observability và test plan.
- Chỉ implement sau khi có gap matrix và decision gate được duyệt.
