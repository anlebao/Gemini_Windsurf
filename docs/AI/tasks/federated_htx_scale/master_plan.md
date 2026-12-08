# MASTER PLAN — Federated HTX Ecosystem

**Created:** 2026-10-21
**Status:** ACTIVE (G0)
**Tài liệu gốc:** `proposal_refer_commerce.md` v2.1 (văn bản quản trị — đã duyệt định hướng) · `proposal.md` (phụ lục kỹ thuật) · `implementation_roadmap.md` (lộ trình G0→G5)
**Spec liên quan:** `htx_economic_governance_spec.md` (domain kinh tế HTX mới) · `docs/requirements/SRS — Vạn An Membership Infrastruct.md` (member registry — đã deploy)

---

## 1. Mục tiêu

Đưa mô hình HTX Vạn An từ proposal → sản phẩm vận hành có lợi nhuận, theo nguyên tắc: **bán được trước → chứng minh lặp lại → mới scale**. Không đầu tư hạ tầng vượt 2 wave.

## 2. Quyết định đã chốt (không mở lại trừ khi có data phản chứng)

| # | Quyết định |
|---|---|
| D1 | Hướng đi: **lập HTX mới**; HTX có sẵn = tenant thường |
| D2 | Lớp 1 phải có điểm neo giao dịch (1/3 cơ chế); đo tỷ lệ rò rỉ |
| D3 | North-star = "tuần có giao dịch" per cửa hàng |
| D4 | Hạt nhân: thù lao gắn thành quả, không lương |
| D5 | Cell vật lý hoãn; cloud-cell theo ShopInstanceId |
| D6 | Phân phối theo Điều 86 Luật HTX 2023; khách hàng không "chia lãi" |
| D7 | Vạn An = vendor SaaS, không góp vốn liên kết |
| D8 | Reseller/thu hộ chỉ qua payment gateway cấp phép khi scale |
| D9 | V2.0 quản trị + V1 phụ lục kỹ thuật |

## 3. Cấu trúc phase → task card

### Track A — Kỹ thuật (code)

| Wave | Task card | Phạm vi | Trạng thái |
|---|---|---|---|
| A0 | *(không tạo mới — dùng sẵn)* | `scaling_1000_tenants/` P0+P1: pool, memory, rate-limit, disconnect UX, DataProtection→Redis, leader-election | Task cards sẵn |
| A1 | `task_p1_tncn_withholding.md` | Khấu trừ TNCN 10% tại nguồn trong withdrawal (≥2tr/lần) + ghi nhận + report | ✅ DONE (`52fe4746`) |
| A2 | `task_p1_invoice_obligation.md` | Map WalletTransaction → nghĩa vụ chứng từ (ai xuất HĐ cho ai) | ✅ DONE (`7344427c`, RV 99/99) |
| A3 | `task_p1_payment_gateway.md` | Đánh giá + tích hợp payOS/9Pay/VNPay cho Reseller/external | Phase A DONE (`fa91e0f5` — Model D + payOS); Phase B IN PROGRESS |
| A4 | `cee_master_plan.md` → CE-1.1→CE-3.2 (7 cards `task_cee_*.md`) | spec v1.1 APPROVED-SEQUENCED: capital ledger, resolution, classification, patronage+fund, member statement, distribution engine, approval+voucher — branch `feature/htx-cee` | PLANNED |
| A5 | *(P3 — khi có data)* | cloud-cell vùng, regional cluster, JetStream | CHƯA MỞ |

### Track B — Ops/Pháp lý (không phải code)

| Wave | Task card | Deliverable | Trạng thái |
|---|---|---|---|
| B1 | `task_ops_pilot_kit.md` | Hợp đồng SaaS mẫu + hợp đồng hạt nhân (thù lao thành quả) + điều lệ HTX mẫu + checklist văn bản + sale kit | ✅ DONE (`c66e035a` — chờ luật sư sign-off) |
| B2 | *(G1)* | Kế hoạch pilot + bảng metric hàng tuần + kill criteria | CHƯA MỞ |
| B3 | *(G2)* | Playbook HTX (onboarding, đào tạo hạt nhân, chuẩn hóa triển khai) | CHƯA MỞ |
| B4 | `task_ops_doc_templates.md` | Document template subsystem: mẫu versioned + render params → điều lệ/nghị quyết/văn bản HTX | PLANNED — sau B1 sign-off |

### Track C — Kinh doanh (không tạo task card — theo dõi ở roadmap)

- G0: chọn địa bàn + tuyển hạt nhân #1 + bán 3 shop Solo/Pro đầu
- G1: pilot 1 HTX → Gate A
- G2+: theo `implementation_roadmap.md`

## 4. Gate & kill criteria (đồng bộ với proposal §10)

- **Gate A** (sau G1): tuần-có-giao-dịch lặp lại + lợi ích ròng dương + người trả phí thật. Kill: sau N tháng không đạt ngưỡng (chốt số sau pilot).
- **Gate B** (sau G2): HTX tự vận hành không phụ thuộc hạt nhân gốc + tái tạo được ở địa bàn khác + unit economics dương/có lộ trình.
- **Gate C** (sau G3): SLA + phục hồi + chi phí/HTX giảm theo quy mô + sai lệch đối soát ~0.

## 5. Ràng buộc an toàn

1. Không onboard HTX thật khi chưa xong A1+A2 (nghĩa vụ thuế/chứng từ phát sinh ngay giao dịch đầu).
2. Không thu hộ scale khi chưa xong A3 (NĐ 52/2024).
3. Shop Solo/Pro được bán ngay từ G0 — KHÔNG phụ thuộc bất kỳ task card nào.
4. Spec A4 viết dựa trên member registry đã deploy (`/admin/membership`) — mở rộng, không viết lại.

## 6. Sprint hiện tại (G0)

- [ ] A0: P0 theo `scaling_1000_tenants` task cards
- [ ] B1: pilot kit (task_ops_pilot_kit.md)
- [ ] C: bán 3 shop trả tiền đầu + tuyển hạt nhân #1 + chọn địa bàn
- [ ] A1: TNCN withholding (bắt đầu khi có capacity — phải xong trước chi trả CTV thật)
