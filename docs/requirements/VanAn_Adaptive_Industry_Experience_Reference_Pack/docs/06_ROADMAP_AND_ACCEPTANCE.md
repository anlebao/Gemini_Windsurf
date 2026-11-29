# 06. Roadmap, KPI & Acceptance Criteria

## Phase 0 – Assessment & Decision Gate
**Mục tiêu:** xác định chính xác khoảng cách trước khi implement.

Deliverables:
1. Interaction Gap Matrix: `Existing / Partial / Missing / Incorrect / Duplicate`.
2. AI–Human architecture decision: bridge, federation hoặc hybrid; có sequence diagram và failure cases.
3. Cross-tenant threat model cho concierge, inbox aggregation, AI context và handoff.
4. Roadmap có dependency, KPI, effort range và decision gates.

Mỗi dòng trong gap matrix phải có bằng chứng codebase: file path, class, endpoint, schema, test hoặc log. Gắn nhãn `Verified`, `Assumption`, `Gap`, `Decision Required`.

## Phase 1 – Unified Inbox & Relationship Center
- Dùng lại realtime/conversation infrastructure đã có nếu audit xác nhận.
- Inbox theo participant và quyền.
- Thread view và trạng thái xử lý.
- Relationship view tách biệt với inbox.
- Hỗ trợ guest/registered user theo identity tier.
- Test tenant isolation, participant authorization và pagination.

## Phase 2 – Contextual Interaction Entry Points
- Conversation starter trên kết quả tìm kiếm, store/product/service card.
- Chỉ hiển thị khi có ích; không nhồi nút.
- Attribution theo surface/channel.
- Đo tỷ lệ bắt đầu tương tác và tỷ lệ hoàn tất hành động.

## Phase 3 – Cross-tenant AI Concierge & Handoff
- Concierge có thể định tuyến đến tenant phù hợp theo policy.
- AI chỉ truy cập dữ liệu tenant được cấp phép.
- Handoff sang human thread với context có chọn lọc.
- Idempotency, retry, audit và resume behavior.

## Phase 4 – Conversation-to-Action
- Kết nối conversation với booking, order, task, job hoặc support request.
- Action có xác nhận, trạng thái và reference.
- Không để hội thoại là dead-end.

## Phase 5 – Economic Community Interaction
- Bổ sung conversation/group layer cho các luồng community commerce phù hợp.
- Ưu tiên local Q&A, jobs, tasks, supplier collaboration và HTX.
- Membership, moderation, privacy, report/block là điều kiện nền tảng.

## Phase 6 – Proactive, Push, Voice & Video
- Consent và reachability trước.
- PWA Web Push và preference management.
- Voice/video theo nhu cầu và năng lực hạ tầng.
- Video là mở rộng riêng về UI, bandwidth, TURN và QoS; không coi là thay đổi nhỏ của voice.

## KPI đề xuất

### Discovery & interaction
- Conversation Initiation Rate.
- Search-to-Interaction Rate.
- Human Connection Rate.
- First Response Time.

### Resolution & conversion
- Resolution Rate.
- Conversation-to-Transaction Rate.
- Booking/Order/Task Completion Rate.
- Handoff Success Rate.

### Relationship
- Repeat Interaction Rate.
- Meaningful Interactions per Active User.
- Relationship Retention.

### Reliability & trust
- Unauthorized cross-tenant access: mục tiêu bằng 0.
- Duplicate handoff rate.
- Message delivery success.
- Push opt-out / complaint rate.
- AI answer grounding / tenant-scope violation.

Không đặt target số khi chưa có baseline và event instrumentation.

## Acceptance criteria chung

- Không làm mất các luồng nghiệp vụ hiện tại.
- Không tạo service/database trùng nếu capability đã tồn tại.
- Có test unit, integration, authorization, tenant isolation và E2E cho luồng trọng yếu.
- Có migration/rollback và backward compatibility plan.
- Có loading, empty, error, offline/poor-network states.
- Mobile-first, responsive và accessibility cơ bản.
- Các action có trạng thái và phản hồi rõ.
- AI có fallback/handoff, không bịa dữ liệu tenant.
- Không dùng stub/mock để tuyên bố hoàn tất.
- Có telemetry đủ để đo KPI đã cam kết.

## Pilot đề xuất

Đánh giá pilot theo ba kiểu nghiệp vụ khác nhau:
1. **F&B:** giao dịch nhanh, menu, order, hỗ trợ.
2. **Spa:** tư vấn, booking, liệu trình và quan hệ dài hạn.
3. **Du lịch:** khám phá, lập kế hoạch và điều phối nhiều bên.

Chỉ chốt pilot sau khi xác minh tenant hiện có, dữ liệu mẫu, quy trình vận hành và khả năng đo KPI.
