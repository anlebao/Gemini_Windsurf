# SRS – VẠN AN MICRO EDGE CELL
## Ubuntu Server Bare Metal – Low-Cost Edge Infrastructure

> **⚠️ SUPERSEDED by `SRS_VanAn_MicroEdge_Cell_v3.0.md` (2026-12-06)** — v3.0 supersedes toàn bộ nội dung file này: scale mới (5–10 tenants/50–100 buyers), plug-and-play provisioning, grounded trên S2 lab evidence. File giữ lại để tham chiếu lịch sử — KHÔNG dùng làm spec.

**Version:** 2.0  
**Status:** ~~Proposed – Requires Phase 0 Codebase Audit~~ **SUPERSEDED**
**Target Hardware:** Intel Core i3 / RAM 4GB / SSD 128GB  
**Operating System:** Ubuntu Server Bare Metal  
**Deployment Model:** Single Physical PC / Single Edge Node  
**Target Capacity:** 20–40 Tenants / Approximately 200 Buyers  
**Architecture Principle:** Cloud-Centralized + Lightweight Edge + Offline-First Operations

---

# 1. EXECUTIVE SUMMARY

## 1.1. Mục tiêu

Xây dựng một mô hình Micro Edge Cell có chi phí đầu tư thấp, có thể triển khai tại cửa hàng, cụm cửa hàng hoặc khu vực kinh doanh nhỏ.

Một PC phổ thông có cấu hình:

- Intel Core i3.
- RAM 4GB.
- SSD 128GB.
- Ubuntu Server cài trực tiếp trên phần cứng.
- Không Windows.
- Không Ubuntu Desktop.
- Không Proxmox.
- Không Hypervisor.
- Không chạy nhiều Virtual Machines.

Thiết bị này đóng vai trò Edge Node, đảm nhiệm các nghiệp vụ vận hành tại chỗ và duy trì khả năng hoạt động khi mất kết nối Internet.

Các chức năng nặng, nghiệp vụ dùng chung toàn hệ sinh thái và các dịch vụ cần khả năng mở rộng lớn tiếp tục chạy trên Vạn An Cloud/CoreHub.

## 1.2. Nguyên tắc thiết kế

1. Hardware-first: thiết kế theo giới hạn thực tế của Core i3/4GB/128GB.
2. Cloud-first for global services: không đưa các dịch vụ toàn hệ sinh thái xuống PC.
3. Offline-first for local operations: nghiệp vụ tại cửa hàng có thể tiếp tục khi mất Internet.
4. Minimal services: chỉ chạy những dịch vụ thực sự cần thiết.
5. Preserve existing codebase: không thay đổi database, messaging hoặc giao thức đồng bộ khi chưa có audit.
6. Single-writer-per-Cell: một Cell chỉ có một Edge Node được quyền ghi dữ liệu tại một thời điểm.
7. Recoverable by replacement: PC có thể được thay thế và khôi phục mà không tạo ra hai nguồn dữ liệu cùng ghi.
8. No premature scaling: không xây dựng hạ tầng dành cho hàng nghìn tenants trên một PC 4GB.

## 1.3. Phạm vi dung lượng

| Chỉ tiêu | Mục tiêu thiết kế |
|---|---:|
| Tenants trên một Cell | 20–40 |
| Buyers được phục vụ | Khoảng 200 |
| Buyer truy cập đồng thời trực tiếp vào Edge | Không phải mục tiêu |
| Nhân viên thao tác đồng thời qua LAN | Mục tiêu thử nghiệm 5–15 |
| PC vật lý | 1 |
| Edge OS | Ubuntu Server |
| RAM | 4GB |
| SSD | 128GB |

**Lưu ý:** 200 Buyers là tổng số người mua được phục vụ qua hệ sinh thái, không đồng nghĩa với 200 kết nối đồng thời vào PC Edge. Buyer-facing traffic phải được Cloud xử lý.

---

# 2. SYSTEM ARCHITECTURE

## 2.1. Logical Architecture

```text
                    INTERNET
                        |
                        |
              VAN AN CLOUD / COREHUB
              ---------------------
              API Gateway
              Identity / Tenant Registry
              Central PostgreSQL
              Accounting Engine
              CRM / Loyalty
              Buyer Web / PWA
              AI / Voice / Video
              Central Monitoring
              Configuration Service
              ---------------------
                        |
                   HTTPS / VPN
                        |
                MICRO EDGE NODE
              ---------------------
                Ubuntu Server
                Bare Metal
              ---------------------
                Docker Engine
                Docker Compose
              ---------------------
                Edge Application
                Local Database
                Sync Worker
                Edge Agent
              ---------------------
                        |
                   LOCAL LAN
                        |
              ---------------------
              ShopERP / KhachLink
              POS / Staff Devices
              Local Operations
              ---------------------
```

## 2.2. Physical Architecture

Một PC vật lý chạy một hệ điều hành Ubuntu Server.

Không chia thành các VM.

Không triển khai một hệ thống microservices phân tán trên PC.

Các thành phần cần thiết được triển khai theo dạng container hoặc systemd service tùy kết quả Phase 0.

## 2.3. Cloud–Edge Responsibility Boundary

### Edge chịu trách nhiệm

- Local POS operations.
- Tiếp nhận và lưu đơn hàng tại cửa hàng.
- Lưu trạng thái nghiệp vụ được phép hoạt động offline.
- Local staff operations.
- Local data access.
- Durable Outbox.
- Đồng bộ dữ liệu với Cloud.
- Local health monitoring.
- Duy trì nghiệp vụ đã được xác định là offline-capable.

### Cloud chịu trách nhiệm

- Global Tenant Registry.
- Identity và Authorization.
- Buyer-facing web/PWA.
- Public Internet traffic.
- Central PostgreSQL.
- Central Accounting.
- Voucher Sequence.
- CRM/Loyalty toàn hệ sinh thái.
- AI Assistant.
- Voice/Video/Livestream.
- Marketplace.
- Central Monitoring.
- Fleet Management.
- Backup Management.
- Configuration Distribution.

Không được đưa các dịch vụ Cloud-only xuống PC chỉ để làm cho Edge trở thành một hệ thống độc lập hoàn toàn.

---

# 3. PHASE 0 – MANDATORY CODEBASE & ARCHITECTURE AUDIT

## 3.1. Mục tiêu

Trước khi viết code hoặc thay đổi hạ tầng, Devin phải kiểm tra toàn bộ codebase hiện tại để xác định:

- Những gì đã tồn tại.
- Những gì đang hoạt động.
- Những gì chưa hoàn thiện.
- Những gì không phù hợp với cấu hình Core i3/4GB/128GB.
- Những gì cần thay đổi.
- Những gì tuyệt đối không được thay đổi.

Phase 0 là điều kiện bắt buộc để phê duyệt kiến trúc Micro Edge.

**Không được bắt đầu Phase 1 nếu chưa có kết quả Phase 0 và quyết định phê duyệt.**

## 3.2. Audit Scope

### A. Existing Architecture Discovery

Kiểm tra:

- Solution structure.
- Project structure.
- Deployment topology.
- Docker Compose files.
- Docker images.
- Existing VPS services.
- Gateway.
- CoreHub.
- ShopERP.
- KhachLink.
- Sync Worker.
- Database services.
- Message broker.
- Background workers.
- Monitoring.
- Authentication.
- Tenant isolation.

Phải xác định chính xác những thành phần đang chạy tại Cloud và những thành phần có thể chuyển xuống Edge.

### B. Database Audit

Kiểm tra toàn bộ luồng lưu trữ:

- ShopERP database.
- KhachLink database.
- SQLite WAL.
- PostgreSQL.
- Database migrations.
- Transaction boundaries.
- Connection pooling.
- Data ownership.
- Tenant isolation.
- Offline write behavior.
- Sync behavior.
- Conflict resolution.

Phải trả lời rõ:

1. ShopERP hiện đang dùng SQLite hay PostgreSQL?
2. KhachLink đang sử dụng SQLite WAL như thế nào?
3. Có bao nhiêu database thực tế trên một cửa hàng?
4. Có thể dùng một database dùng chung cho nhiều tenants không?
5. Có yêu cầu bắt buộc phải chạy PostgreSQL cục bộ không?
6. SQLite hiện tại có đáp ứng được tải ghi dự kiến không?
7. Những phần nào đang phụ thuộc vào PostgreSQL trên Cloud?
8. Có transaction nào cần đồng bộ giữa nhiều database không?

**Decision Gate – Database**

Ưu tiên giữ nguyên SQLite WAL nếu codebase hiện tại hỗ trợ tốt và kiểm thử chứng minh đáp ứng yêu cầu.

Chỉ đề xuất PostgreSQL local nếu Devin chứng minh được:

- Có yêu cầu nghiệp vụ hoặc kỹ thuật không thể đáp ứng bằng SQLite hiện tại.
- RAM và SSD vẫn đáp ứng giới hạn phần cứng.
- Có benchmark trên đúng phần cứng.
- Có phương án migration và rollback.
- Không phá vỡ kiến trúc ShopERP/KhachLink đang vận hành.

Không được tự ý thay database engine trong Phase 0.

### C. Resource Consumption Audit

Đo hoặc ước lượng có căn cứ:

- RAM idle.
- RAM peak.
- CPU idle.
- CPU peak.
- Disk footprint.
- Docker overhead.
- Database footprint.
- Application footprint.
- Background worker footprint.
- Log growth.
- WAL growth.
- Startup time.
- Recovery time.

Phân loại:

- Mandatory.
- Optional.
- Cloud-only.
- Remove from Micro Edge.
- Requires redesign.

Không chấp nhận các nhận định kiểu "nhẹ", "nhanh", "không đáng kể" nếu không có số liệu hoặc bằng chứng.

### D. Dependency Audit

Xác định các dependency:

- Redis.
- NATS.
- RabbitMQ.
- PostgreSQL.
- SignalR.
- External API.
- Local filesystem.
- Shared storage.
- Background jobs.
- Scheduled jobs.

Với mỗi dependency, phải trả lời:

- Có bắt buộc chạy tại Edge không?
- Có thể chuyển sang Cloud không?
- Có thể thay bằng cơ chế nhẹ hơn không?
- Khi mất Internet thì hành vi là gì?
- Nếu dependency không hoạt động thì nghiệp vụ nào bị ảnh hưởng?

Không đưa NATS, Redis hoặc message broker khác xuống Edge nếu không có yêu cầu được chứng minh.

### E. Offline and Sync Audit

Kiểm tra:

- Order creation.
- Payment recording.
- Order update.
- Cancellation.
- Refund.
- Customer information.
- Local event creation.
- Outbox persistence.
- Sync retries.
- Idempotency.
- Duplicate delivery.
- Conflict resolution.
- Cloud acknowledgment.
- Recovery after WAN outage.

Phải xác định chính xác giao dịch nào được phép tiếp tục khi offline và giao dịch nào phải chờ Cloud.

### F. Accounting Audit

Kiểm tra:

- Order-to-accounting flow.
- Accounting posting.
- JournalPostingRetryWorker.
- Idempotency key.
- Voucher Sequence.
- Posting retry.
- Reconciliation.
- Duplicate posting prevention.
- Failure handling.

Nguyên tắc:

- Không chuyển Central Accounting xuống PC 4GB.
- Không cấp số chứng từ kế toán trung tâm khi Edge đang offline.
- Không đánh đồng local receipt với accounting voucher.
- Không để giao dịch được xác nhận tại Edge biến mất chỉ vì Cloud tạm thời không hoạt động.

### G. Security Audit

Kiểm tra:

- Device identity.
- Device enrollment.
- Authentication.
- Authorization.
- Tenant isolation.
- TLS.
- VPN/WireGuard nếu đang sử dụng.
- Secret management.
- Token expiration.
- Token rotation.
- Device revocation.
- Local firewall.
- Backup encryption.

### H. Backup and Recovery Audit

Kiểm tra:

- Database backup.
- SQLite backup consistency hoặc PostgreSQL backup/PITR nếu đang sử dụng.
- WAL handling.
- Backup schedule.
- Offsite storage.
- Restore procedure.
- Edge replacement.
- Recovery after SSD failure.
- Recovery after power loss.

Không được xem dữ liệu chỉ nằm trên SSD của PC là đã có backup.

## 3.3. Required Phase 0 Deliverables

Devin phải xuất các tài liệu:

| ID | Deliverable |
|---|---|
| P0-01 | Current Architecture Map |
| P0-02 | Existing Service Inventory |
| P0-03 | Database and Data Ownership Audit |
| P0-04 | RAM/CPU/Disk Consumption Report |
| P0-05 | Dependency and Service Placement Matrix |
| P0-06 | Offline/Sync/Outbox Audit |
| P0-07 | Accounting Boundary Audit |
| P0-08 | Security Audit |
| P0-09 | Backup/Restore Audit |
| P0-10 | Micro Edge Gap Analysis |
| P0-11 | Proposed Target Architecture |
| P0-12 | Migration and Rollback Plan |
| P0-13 | Hardware Benchmark Plan |
| P0-14 | Revised SRS v2.1 |

## 3.4. Phase 0 Gap Classification

Mọi phát hiện phải phân loại:

- EXISTING – Đã có và đang hoạt động.
- EXISTING-BUT-UNVERIFIED – Có code nhưng chưa chứng minh hoạt động.
- PARTIAL – Có một phần.
- MISSING – Chưa có.
- DEFECTIVE – Có nhưng sai hoặc không an toàn.
- REMOVE – Không cần thiết cho Micro Edge.
- CLOUD-ONLY – Phải giữ ở Cloud.
- EDGE-REQUIRED – Phải chạy tại Edge.

Mỗi kết luận phải có bằng chứng:

- File path.
- Class/method/configuration.
- Database schema/migration.
- Docker Compose service.
- Test evidence.
- Runtime evidence nếu có.

Không được kết luận chỉ dựa trên tên class hoặc tên module.

## 3.5. Phase 0 Restrictions

Trong Phase 0:

- Không sửa code.
- Không xóa module.
- Không thay đổi database.
- Không thay đổi deployment production.
- Không thay đổi API contract.
- Không migrate dữ liệu.
- Không thay đổi cấu hình VPS đang hoạt động.
- Không tạo một kiến trúc mới song song để thay thế kiến trúc cũ.

Chỉ audit, benchmark nếu được cấp môi trường riêng, lập báo cáo và đề xuất.

## 3.6. Phase 0 Acceptance Criteria

Phase 0 chỉ được chấp nhận khi:

1. Có sơ đồ kiến trúc hiện tại.
2. Có inventory các service thực tế.
3. Xác định được database và quyền sở hữu dữ liệu.
4. Xác định được RAM/CPU/disk requirements.
5. Xác định được các dependency cần loại khỏi Edge.
6. Xác định được luồng offline và sync.
7. Xác định được rủi ro mất dữ liệu và duplicate posting.
8. Có target architecture phù hợp 4GB RAM.
9. Có migration/rollback plan.
10. Có benchmark plan chạy trên đúng phần cứng.
11. Có revised SRS v2.1.
12. Được chủ dự án phê duyệt.

---

# 4. HARDWARE REQUIREMENTS

## 4.1. Minimum Target Hardware

| Component | Requirement |
|---|---|
| CPU | Intel Core i3, x86-64 |
| RAM | 4GB |
| Storage | SSD 128GB |
| Network | Ethernet LAN |
| OS | Ubuntu Server |
| Power | UPS recommended |
| BIOS | Auto power-on after power failure preferred |

Core i3 là tên một dòng CPU, không phải một cấu hình hiệu năng thống nhất. Phase 0 phải ghi nhận model, generation, số core/thread và benchmark thực tế.

Không cam kết khả năng tải chỉ dựa trên nhãn Core i3.

## 4.2. Operating System

Yêu cầu:

- Ubuntu Server LTS.
- 64-bit.
- Minimal installation.
- Không Desktop Environment.
- Không GNOME.
- Không GUI package không cần thiết.
- SSH quản trị từ xa.
- Automatic security updates theo chính sách được kiểm soát.
- Firewall enabled.
- Time synchronization enabled.

Chọn phiên bản Ubuntu LTS tương thích với runtime, Docker Engine và các package đang dùng. Không nâng cấp phiên bản OS production khi chưa kiểm tra tương thích.

## 4.3. Storage Budget

SSD 128GB là dung lượng danh nghĩa. Phải đo dung lượng thực tế sau khi cài OS.

Ngân sách mục tiêu:

| Area | Budget |
|---|---:|
| Ubuntu + system packages | 12GB |
| Docker images + containers | 15GB |
| Application/configuration | 5GB |
| Database | 30GB |
| WAL / temporary data | 10GB |
| Logs | 5GB |
| Backup/recovery staging | 15GB |
| Free reserve | Phần còn lại |

Đây là ngân sách tham chiếu, phải điều chỉnh theo database engine và dữ liệu thực tế.

Không lưu backup duy nhất trên cùng SSD.

## 4.4. Disk Protection

Phải có cảnh báo:

- 70%: Warning.
- 80%: Critical.
- 90%: Emergency.

Khi dung lượng gần đầy:

- Không tự động xóa dữ liệu nghiệp vụ chưa đồng bộ.
- Không xóa Outbox chưa được Cloud xác nhận.
- Không xóa database/WAL tùy tiện.
- Không tiếp tục nhận giao dịch nếu không còn khả năng lưu bền vững.
- Ghi nhận cảnh báo và chuyển trạng thái hệ thống sang degraded mode phù hợp.

---

# 5. UBUNTU SERVER BARE METAL DEPLOYMENT

## 5.1. Installation

Cài Ubuntu Server trực tiếp trên PC.

Không sử dụng:

- Windows.
- WSL.
- Hyper-V.
- Proxmox.
- VMware.
- VirtualBox.
- Nested virtualization.

## 5.2. Runtime

Docker Engine và Docker Compose có thể được sử dụng nếu phù hợp với deployment hiện tại.

Không mặc định mọi module đều phải containerize.

Devin phải kiểm tra:

- Container memory overhead.
- Container restart behavior.
- Persistent volume.
- Health check.
- Startup dependency.
- Log rotation.
- Resource limits.

## 5.3. Service Placement

Target service inventory:

| Service | Placement |
|---|---|
| Ubuntu OS | Edge |
| Docker Engine | Edge, nếu cần |
| Edge Application | Edge |
| Local Database | Edge |
| Sync Worker | Edge |
| Edge Agent | Edge |
| API Gateway | Cloud, trừ khi có yêu cầu LAN được chứng minh |
| Central PostgreSQL | Cloud |
| Accounting Engine | Cloud |
| CRM/Loyalty global | Cloud |
| AI services | Cloud |
| Buyer Web/PWA | Cloud |
| Voice/Video/Livestream | Cloud |
| Monitoring Dashboard | Cloud |

Không tạo local service chỉ để mô phỏng kiến trúc Cloud.

## 5.4. Startup and Recovery

Khi PC khởi động:

1. Ubuntu khởi động.
2. Network và storage được kiểm tra.
3. Local database khởi động.
4. Edge Application khởi động.
5. Sync Worker khởi động.
6. Edge Agent gửi heartbeat khi có kết nối.
7. Local operations sẵn sàng.

Không bắt buộc phải có Internet mới cho phép Edge khởi động.

Không phụ thuộc Cloud để giải mã hoặc lấy khóa bắt buộc cho mỗi lần boot nếu điều đó khiến PC không thể khởi động offline.

Cơ chế bảo vệ khóa cục bộ phải được thiết kế riêng, có kiểm soát truy cập và quy trình thu hồi thiết bị.

---

# 6. EDGE APPLICATION REQUIREMENTS

## 6.1. Local Operations

Edge phải hỗ trợ các nghiệp vụ được xác định là local-capable:

- POS.
- Tạo đơn.
- Cập nhật đơn.
- Ghi nhận thanh toán theo phương thức được phép.
- In hoặc hiển thị local receipt.
- Tra cứu đơn hàng cục bộ.
- Nhân viên thao tác qua LAN.
- Lưu dữ liệu khi mất Internet.

Phải phân loại nghiệp vụ:

- Offline-Allowed.
- Online-Required.
- Deferred-Until-Online.

Không được mặc định tất cả chức năng của ShopERP đều offline-capable.

## 6.2. Multi-Tenant Isolation

Một Edge Node có thể phục vụ 20–40 tenants.

Mỗi record nghiệp vụ phải được phân vùng và kiểm soát tenant theo thiết kế dữ liệu.

Yêu cầu:

- Tenant identity được xác thực.
- Không tin TenantId do client tự khai báo.
- Server-side tenant authorization.
- Không truy cập chéo tenant.
- Không dùng shared admin credentials.
- Có test xác nhận tenant isolation.

Không mặc định mỗi tenant phải có một database hoặc một container riêng.

Thiết kế shared database hoặc database-per-tenant phải được quyết định qua Phase 0 và benchmark.

## 6.3. Local Performance

Mục tiêu thử nghiệm ban đầu:

- POS local request p95 ≤ 500ms trong workload được thống nhất.
- Không mất giao dịch đã được xác nhận lưu bền vững.
- Không duplicate order.
- Không cross-tenant access.
- Không tạo hai Edge writer cho cùng một Cell.

Đây là mục tiêu nghiệm thu, không phải cam kết hiệu năng trước benchmark.

---

# 7. DATA SYNCHRONIZATION ARCHITECTURE

## 7.1. Core Principle

Edge chịu trách nhiệm lưu bền vững giao dịch local đã được chấp nhận.

Cloud chịu trách nhiệm hợp nhất dữ liệu và thực hiện các nghiệp vụ trung tâm.

Đồng bộ theo business event/API có version, không đồng bộ toàn bộ database một cách tùy tiện.

## 7.2. Transactional Outbox

Nếu database hiện tại hỗ trợ transactional outbox phù hợp, phải tận dụng.

Nếu chưa có, phải thiết kế bổ sung.

Yêu cầu:

1. Business transaction được lưu.
2. Outbox event được lưu nguyên tử với business transaction.
3. Sync Worker đọc các event chưa đồng bộ.
4. Gửi event tới Cloud.
5. Cloud kiểm tra idempotency.
6. Cloud xử lý và commit.
7. Cloud trả durable acknowledgment.
8. Edge đánh dấu event đã được xác nhận.

Không được đánh dấu event hoàn tất chỉ vì HTTP request đã gửi thành công.

## 7.3. Idempotency

Mỗi event phải có định danh duy nhất ổn định.

Cloud phải đảm bảo:

- Retry không tạo duplicate order.
- Retry không tạo duplicate payment.
- Retry không tạo duplicate accounting posting.
- Retry không cấp voucher sequence lần thứ hai.
- Mất response sau khi Cloud commit không làm phát sinh giao dịch mới khi Edge retry.

## 7.4. Sync Retry

Yêu cầu:

- Exponential backoff.
- Jitter.
- Retry có giới hạn tốc độ.
- Không retry vô hạn trong vòng lặp nóng.
- Có Dead Letter hoặc trạng thái cần can thiệp.
- Có dashboard theo dõi Outbox backlog.
- Có cảnh báo event tồn đọng quá thời gian quy định.

Không xóa event chưa được Cloud xác nhận.

## 7.5. Conflict Resolution

Phải xác định quyền sở hữu dữ liệu theo loại nghiệp vụ.

Không sử dụng Last-Write-Wins chung cho tất cả dữ liệu.

Mỗi business entity phải có quy tắc:

- Edge-owned.
- Cloud-owned.
- Shared with explicit versioning.
- Immutable event.

Không tự động ghi đè dữ liệu đã phát sinh giao dịch.

---

# 8. ACCOUNTING AND FINANCIAL BOUNDARY

## 8.1. Central Accounting

Accounting Engine tiếp tục chạy trên Cloud/CoreHub.

Không chạy Central Accounting Engine trên PC 4GB.

## 8.2. Local Transaction

Edge có thể lưu:

- Order.
- Payment record.
- Local receipt.
- Pending accounting event.

Khi mất Internet, Edge vẫn có thể lưu các giao dịch được chính sách cho phép.

## 8.3. Voucher Sequence

Không cấp số chứng từ kế toán trung tâm khi Edge offline.

Local receipt number và central accounting voucher number là hai loại định danh khác nhau.

## 8.4. Reconciliation

Cloud phải có cơ chế đối soát:

- Edge accepted orders.
- Cloud received orders.
- Payments.
- Accounting postings.
- Failed events.
- Pending events.
- Duplicate events.

Giao dịch đã được Edge xác nhận không được biến mất âm thầm.

---

# 9. CELL AND EDGE DEVICE MANAGEMENT

## 9.1. Logical Entities

Phải phân biệt:

- Cell: đơn vị phân vùng vận hành logic.
- Site: địa điểm vật lý.
- EdgeBox: thiết bị PC.
- Tenant: đơn vị kinh doanh/pháp nhân theo mô hình Vạn An.
- ShopInstance: cửa hàng hoặc instance vận hành.
- CellAssignment: quan hệ gán tenant/site/device vào Cell.

Không mặc định một MST tương ứng một physical Cell.

Không dùng một trường Tenant.CellId để đại diện đồng thời cho MST, site và EdgeBox.

## 9.2. Single Writer

Một Cell chỉ có một EdgeBox được quyền ghi dữ liệu chính thức tại một thời điểm.

Khi thay PC:

1. Thu hồi hoặc vô hiệu hóa quyền ghi của PC cũ.
2. Tăng generation/epoch.
3. Xác nhận trạng thái dữ liệu.
4. Enroll PC mới.
5. Khôi phục dữ liệu.
6. Cho phép PC mới ghi.
7. Theo dõi đồng bộ sau thay thế.

PC cũ khi kết nối trở lại không được tự động tiếp tục ghi.

## 9.3. Device Enrollment

Mỗi PC có device identity riêng.

Yêu cầu:

- Unique device identity.
- One-time enrollment.
- Device authorization.
- Token rotation.
- Token revocation.
- Device status.
- Device-to-Cell assignment.
- Audit log.

Không sử dụng một fleet-wide shared secret cho tất cả Edge Nodes.

---

# 10. SECURITY REQUIREMENTS

## 10.1. Network

- Firewall enabled.
- Chỉ mở các port cần thiết.
- Không expose database trực tiếp ra Internet.
- Không expose SSH công khai nếu không có cơ chế bảo vệ phù hợp.
- Ưu tiên outbound connection từ Edge tới Cloud.
- TLS cho các kết nối API.
- WireGuard/VPN nếu kiến trúc và vận hành yêu cầu.

## 10.2. Secrets

- Không hardcode secret trong source code.
- Không dùng chung credential giữa các EdgeBox.
- Có khả năng thu hồi credential.
- Có quy trình rotate.
- Không yêu cầu truy cập Cloud mỗi lần boot để lấy khóa bắt buộc.

## 10.3. Tenant Security

- Tenant isolation tại backend.
- Authorization server-side.
- Audit log.
- Không tin dữ liệu tenant từ trình duyệt.
- Không để một tenant đọc dữ liệu của tenant khác qua API hoặc database query.

---

# 11. BACKUP AND DISASTER RECOVERY

## 11.1. Backup Principle

SSD của Edge không phải nơi lưu backup duy nhất.

Phải có bản backup mã hóa ngoài thiết bị, ưu tiên Cloud.

## 11.2. Backup Scope

- Local database.
- Configuration.
- Device metadata cần thiết.
- Business data chưa đồng bộ.
- Outbox.
- Application configuration.
- Recovery metadata.

Không backup tùy tiện các secret không cần thiết.

## 11.3. SQLite Backup

Nếu sử dụng SQLite WAL:

- Dùng cơ chế backup nhất quán.
- Không copy file database đang hoạt động một cách tùy tiện.
- Xử lý WAL/SHM đúng cách.
- Kiểm tra integrity.
- Có restore test.

## 11.4. PostgreSQL Backup

Nếu Phase 0 chứng minh cần PostgreSQL local:

- Base backup.
- WAL archive nếu yêu cầu RPO.
- Backup integrity check.
- Offsite retention.
- Restore test.

Không mặc định chỉ cần copy thư mục PostgreSQL.

## 11.5. Recovery

Phải có quy trình:

- PC failure.
- SSD failure.
- Power loss.
- Database corruption.
- WAN outage.
- Cloud outage.
- Device replacement.
- Stale device reconnect.

RPO/RTO chính thức phải được chốt sau Phase 0 và thử nghiệm.

---

# 12. MONITORING AND FLEET MANAGEMENT

Không triển khai Prometheus/Grafana stack đầy đủ trên PC 4GB.

Dùng Edge Agent nhẹ để gửi metric tới Cloud.

## 12.1. Required Metrics

- CPU usage.
- RAM usage.
- Disk usage.
- Database health.
- Application health.
- Container health nếu sử dụng Docker.
- Last successful sync.
- Outbox backlog.
- Oldest unsynced event age.
- Backup status.
- Device heartbeat.
- Network status.
- System uptime.

## 12.2. Alerts

- Device offline.
- RAM pressure.
- Disk 70/80/90%.
- Database unhealthy.
- Application unhealthy.
- Outbox backlog increasing.
- Sync failure.
- Backup overdue.
- Device generation mismatch.
- Unauthorized device activity.

---

# 13. PHASED IMPLEMENTATION ROADMAP

## Phase 0 – Audit and Architecture Approval

**Status: Mandatory – No implementation**

Deliverables: P0-01 đến P0-14.

Gate: Owner approval of revised SRS v2.1.

## Phase 1 – Ubuntu Micro Edge Foundation

Scope:

- Ubuntu Server bare metal installation.
- Network configuration.
- SSH administration.
- Firewall.
- Time synchronization.
- Storage layout.
- Docker Engine/Compose nếu được phê duyệt.
- Service startup.
- Health check.
- Edge Agent tối giản.

Acceptance:

- Boot không cần Internet.
- Service tự khởi động.
- Không cài GUI.
- Không có VM.
- Không có dịch vụ ngoài phạm vi.
- RAM/CPU baseline được đo.

## Phase 2 – Local Business Operations

Scope:

- Edge Application.
- Local database theo quyết định Phase 0.
- POS/local operations.
- Tenant isolation.
- Local receipt.
- Durable local transaction.

Acceptance:

- Local POS hoạt động qua LAN.
- Không phụ thuộc Internet cho nghiệp vụ offline-approved.
- Không mất giao dịch đã được xác nhận.
- Không cross-tenant access.
- Performance đạt mục tiêu thử nghiệm.

## Phase 3 – Cloud Synchronization

Scope:

- Transactional Outbox.
- Sync Worker.
- HTTPS API.
- Idempotency.
- Retry.
- Durable ACK.
- Conflict handling.
- Sync monitoring.

Acceptance:

- WAN outage không làm mất local transaction.
- WAN recovery tự đồng bộ.
- Duplicate delivery không tạo duplicate business transaction.
- Mất ACK sau Cloud commit không tạo duplicate accounting posting.

## Phase 4 – Security, Backup and Recovery

Scope:

- Device enrollment.
- Device identity.
- Token rotation/revocation.
- Encrypted offsite backup.
- Restore procedure.
- Edge replacement.
- Single-writer fencing.
- Security tests.

Acceptance:

- Có thể thay PC và khôi phục.
- PC cũ không thể tiếp tục ghi sau khi bị fencing.
- Backup được restore thành công.
- Có audit log.

## Phase 5 – Pilot and Capacity Validation

Pilot:

- Một PC Core i3/4GB/128GB.
- Một Edge Cell.
- 20–40 tenants trong dữ liệu thử nghiệm.
- Khoảng 200 buyer records/traffic được phục vụ qua Cloud.
- 5–15 staff sessions trong workload thử nghiệm.

Test:

- Normal operation.
- Peak local operation.
- WAN outage 1 giờ.
- WAN outage 4 giờ.
- Cloud API unavailable.
- Power interruption.
- Process crash.
- Database restart.
- Disk threshold.
- Duplicate event delivery.
- ACK loss.
- PC replacement.
- Stale PC reconnect.
- Backup restoration.

Acceptance phải dựa trên số đo thực tế.

## Phase 6 – Controlled Rollout

Chỉ mở rộng khi:

- Pilot đạt acceptance criteria.
- Có monitoring.
- Có backup/restore.
- Có quy trình thay thế PC.
- Có hướng dẫn vận hành.
- Có capacity report.
- Có rollback plan.

Không triển khai hàng loạt dựa trên kết quả build thành công đơn thuần.

---

# 14. NON-FUNCTIONAL REQUIREMENTS

## 14.1. Resource Budget

Mục tiêu thiết kế ban đầu:

| Resource | Target |
|---|---|
| OS + system services | Ổn định, tối giản |
| Application | Có memory limit phù hợp |
| Database | Có giới hạn tài nguyên |
| Sync Worker | Không chiếm tài nguyên khi idle |
| Agent | Lightweight |
| Free RAM | Duy trì headroom đủ cho peak |
| Disk | Duy trì reserve space |

Không chấp nhận cấu hình mà tổng memory limit của các container vượt quá khả năng vật lý một cách thiếu kiểm soát.

Không dựa vào swap như giải pháp mở rộng RAM.

## 14.2. Performance

Các chỉ số phải đo:

- POS p50/p95/p99.
- Order throughput.
- CPU peak.
- RAM peak.
- Disk I/O.
- Database latency.
- Concurrent staff sessions.
- Sync throughput.
- Outbox drain time.
- Recovery time.

Mục tiêu ban đầu:

- Local POS p95 ≤ 500ms trong workload đã thống nhất.
- Không mất giao dịch local đã xác nhận.
- Không duplicate posting.
- Không cross-tenant access.
- Không split-brain writer.

## 14.3. Reliability

- Process restart không làm mất dữ liệu.
- OS reboot không làm mất dữ liệu đã commit.
- WAN outage không làm mất local transaction.
- Cloud outage không làm mất local transaction.
- Sync retry không gây duplicate.
- Disk full phải có kiểm soát.
- Backup phải có khả năng restore thực tế.

---

# 15. EXPLICIT OUT OF SCOPE

Các thành phần sau không nằm trong Micro Edge PC 4GB:

- Proxmox VE.
- Multiple VMs.
- Kubernetes/k3s.
- Local AI inference.
- Local Voice/Video server.
- Local Livestream server.
- Local Marketplace.
- Local Central Accounting.
- Local CRM/Loyalty global engine.
- Full Prometheus/Grafana stack.
- Elasticsearch.
- Redis nếu không có dependency bắt buộc.
- NATS Leaf nếu không có yêu cầu được chứng minh.
- Public buyer traffic trực tiếp vào PC.
- Database replication toàn bộ Cloud–Edge.

Các chức năng này tiếp tục nằm trên Cloud hoặc hạ tầng khác phù hợp.

---

# 16. FINAL ACCEPTANCE GATES

Không được coi Micro Edge hoàn thành chỉ vì Ubuntu cài đặt thành công hoặc Docker Compose chạy thành công.

Phải đồng thời đạt:

1. Phase 0 được phê duyệt.
2. Đúng kiến trúc Ubuntu Server bare metal.
3. Không có Proxmox/VM.
4. RAM/CPU/disk được đo trên phần cứng thật.
5. Local business operations hoạt động.
6. Tenant isolation được kiểm thử.
7. Outbox và idempotency hoạt động.
8. Accounting không duplicate.
9. WAN outage và recovery được kiểm thử.
10. Backup và restore thành công.
11. Single-writer fencing hoạt động.
12. PC replacement được kiểm thử.
13. Không có dữ liệu local bị mất âm thầm.
14. Có monitoring và cảnh báo.
15. Có rollback và operational runbook.

---

# APPENDIX A – DEVIN EXECUTION INSTRUCTIONS

## Mandatory Phase 0 Prompt

**Do not implement this SRS yet.**

Your first task is to conduct a comprehensive, evidence-based audit of the existing Vạn An codebase and deployment architecture against the proposed Micro Edge Cell v2.0.

The target hardware is:

- Intel Core i3.
- 4GB RAM.
- 128GB SSD.
- Ubuntu Server bare metal.
- No Windows.
- No Ubuntu Desktop.
- No Proxmox.
- No virtual machines.

### Non-negotiable instructions

1. Do not modify source code during Phase 0.
2. Do not change production infrastructure.
3. Do not migrate databases.
4. Do not remove existing services.
5. Do not replace SQLite with PostgreSQL or vice versa without evidence and approval.
6. Do not assume that a class or module is operational merely because it exists.
7. Do not simplify requirements to make the implementation appear feasible.
8. Preserve existing working functionality.
9. Identify all architectural contradictions.
10. Every significant finding must include exact file paths, classes, methods, configuration references, or runtime evidence.

### Required investigation

Audit the complete codebase and existing deployment for:

- ShopERP.
- KhachLink.
- CoreHub.
- API Gateway.
- Sync Worker.
- SQLite WAL.
- PostgreSQL.
- NATS.
- Redis.
- Background workers.
- Accounting Engine.
- JournalPostingRetryWorker.
- Tenant isolation.
- Offline operations.
- Transactional Outbox.
- Idempotency.
- Device identity.
- Backup/restore.
- Docker deployment.
- Resource consumption.

### Critical questions

A. Can the existing Edge application run on a single Ubuntu Server PC with 4GB RAM?

B. Which services must actually run on the Edge PC?

C. Which services must remain Cloud-only?

D. Can the existing SQLite WAL implementation support the target workload without architectural changes?

E. Is local PostgreSQL actually required? Prove why or why not.

F. Can 20–40 tenants share one Edge Node safely?

G. Can approximately 200 buyers be served through Cloud without imposing public traffic on the Edge PC?

H. Does the existing synchronization mechanism guarantee durable delivery, idempotency, and recovery after lost acknowledgments?

I. What is the actual minimum RAM and disk footprint?

J. What changes are necessary to support safe Edge replacement and single-writer fencing?

### Required output

Create a Phase 0 report containing:

1. Current architecture diagram.
2. Service inventory and placement.
3. Database/data ownership matrix.
4. CPU/RAM/disk evidence.
5. Dependency audit.
6. Offline and sync audit.
7. Accounting boundary audit.
8. Security audit.
9. Backup/restore audit.
10. Gap classification.
11. Proposed Micro Edge target architecture.
12. Migration and rollback plan.
13. Hardware benchmark plan.
14. Revised SRS v2.1.

For every requirement, classify it as:

- EXISTING.
- EXISTING-BUT-UNVERIFIED.
- PARTIAL.
- MISSING.
- DEFECTIVE.
- REMOVE.
- CLOUD-ONLY.
- EDGE-REQUIRED.

### Final instruction

Stop after Phase 0.

Do not start implementation until the owner reviews and approves the Phase 0 report and revised SRS v2.1.

The objective is not merely to make the system start on a low-spec PC. The objective is to prove that the existing Vạn An architecture can operate safely, preserve data integrity, support offline operations, and recover correctly on a Core i3 / 4GB RAM / 128GB SSD Ubuntu Server bare-metal device.