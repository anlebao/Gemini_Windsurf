# 05. Adaptive Industry Experience Architecture

## 1. Logical layers

### Layer 1 – Universal Interaction Foundation
Các năng lực nền tảng dùng chung:
- Identity, authentication, guest continuity và recovery.
- Conversation, participant, message và handoff.
- AI orchestration với tenant context và allowlist.
- Notification, consent và preference.
- Relationship graph / customer relationship context.
- Permission, membership, moderation và audit.
- Interaction event schema và observability.

### Layer 2 – Industry Experience Templates
Các template theo ngành:
- F&B
- Healthcare / Wellness
- Retail / Consumer Goods
- Spa / Beauty
- Hospitality
- Travel
- Education

Template định nghĩa cấu trúc trải nghiệm, workflow và capability cần thiết; không nên fork toàn bộ ứng dụng cho từng ngành.

### Layer 3 – Adaptive Role-Based UI
Cùng một nghiệp vụ có thể hiển thị khác nhau theo vai trò:
- Customer
- Owner
- Staff
- Supplier / CTV / Partner
- Community / Expert

### Layer 4 – Tenant Branding & Configuration
- Logo, màu sắc, nội dung và hình ảnh.
- Catalog/dịch vụ và cấu hình nghiệp vụ.
- Kênh tương tác và giờ hoạt động.
- Quy tắc AI, dữ liệu được phép và handoff.
- Feature flags theo tenant và gói dịch vụ.

## 2. Những quyết định kiến trúc phải xác minh trong codebase

Devin không được mặc định cần xây Conversation Core mới. Cần kiểm tra các thành phần hiện có, bao gồm:
- Generalized `Conversation` với SubjectType/SubjectId.
- `ConversationParticipant` và participant roles.
- `RealtimeMessagingService`, Gateway controller và SignalR fan-out.
- NotificationCenter và metering hooks.
- AI `ConversationSession` / `ConversationMessage` ở vanan-ai.
- Handoff hiện có giữa AI và human conversation.
- Identity guest/deviceId và Account Trust / Recovery.
- Community commerce, missions, jobs, collaborator verification.
- Permission, tenant isolation, audit và moderation.

## 3. AI–Human conversation seam

Nếu human conversation và AI session nằm ở hai bounded context hoặc hai database khác nhau, cần đánh giá hai phương án:

**Bridge (khuyến nghị để đánh giá trước):**
- AI session giữ nguyên nguồn dữ liệu gốc.
- Khi handoff, tạo hoặc mở human conversation và lưu liên kết tham chiếu đến AI session.
- Chuyển context có chọn lọc, có kiểm soát quyền và tenant.
- Handoff phải idempotent, retry-safe và tránh tạo thread trùng.
- Quy định ownership, trạng thái, reopen/close và cách tiếp tục sau khi human xử lý.

**Federated read:**
- Unified Inbox có thể tổng hợp dữ liệu từ nhiều nguồn khi đọc.
- Cần xử lý pagination, sorting, permission, availability và lỗi một nguồn.
- Không sao chép toàn bộ lịch sử chỉ để làm giao diện trông như một database.

## 4. Inbox và Relationship Center không đồng nhất

- **Conversation Inbox:** các thread đang mở hoặc có hoạt động cần xử lý.
- **Relationship Center:** quan hệ dài hạn với khách hàng/đối tác, có thể tồn tại dù không có tin nhắn; có thể tổng hợp booking, order, task và lần tương tác gần nhất.
- Một relationship có thể có nhiều conversation theo chủ đề hoặc nghiệp vụ.

## 5. Identity và continuity

- Không ép guest đăng ký ngay chỉ để bắt đầu tương tác.
- Guest/L0 vẫn có thể khám phá và tương tác trong giới hạn.
- Cần xác định cách khôi phục continuity khi đổi thiết bị hoặc mất local storage.
- L1+ có thể tăng mức tin cậy và quyền truy cập theo chính sách.
- Không dùng deviceId đơn lẻ làm bằng chứng định danh mạnh.

## 6. Proactive interaction

Chỉ triển khai khi có consent, quyền và reachability phù hợp:
1. System-triggered: cập nhật đơn, lịch hẹn, yêu cầu.
2. Relationship-triggered: nhắc lại hoặc chăm sóc theo quan hệ.
3. AI-assisted: gợi ý hành động dựa trên ngữ cảnh được phép.

Cần frequency cap, opt-out, audit, phân biệt transactional/promotional và không gửi vượt quá quyền đại diện của tenant.

## 7. Community boundaries

Không xây mini-Facebook. Community tập trung vào:
- Hỏi đáp địa phương.
- Nhu cầu kinh tế, việc làm, nhiệm vụ.
- Nhà cung cấp và hợp tác.
- HTX và hoạt động cộng đồng.
- Membership, moderation, report/block, privacy và role semantics.

## 8. Interaction analytics

Không mặc định metering đồng nghĩa product analytics. Cần event schema riêng, tối thiểu có:
- eventId, eventType, timestamp
- actorId / guest reference phù hợp
- tenantId, industry, role
- channel, source surface, subject type/id
- correlationId / conversationId / sessionRef
- outcome và action reference
- consent / attribution metadata phù hợp

Theo dõi event có mục đích, hạn chế dữ liệu cá nhân và có chính sách retention.
