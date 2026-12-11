# TASK CARD BC3 — COMBO ĂN SÁNG: PILOT 1 QUÁN (P3)

> Status: 📋 PLAN — chờ BC2 deploy · SRS `docs/specs/SRS_Breakfast_Combo_MVP_v1.0.md` §11 · Plan `docs/AI/plans/breakfast-combo-master-plan.md`
> Phạm vi: 1 quán thật, 5–10 combo đầu, đo lường trước khi mở rộng. KHÔNG mở rộng tenant thứ 2 trong phase này.

---

## 1. CHUẨN BỊ
- Chọn 1 quán có khách quen + món chuẩn hóa (xôi/bánh mì) + đông cao điểm ngắn
- Chủ quán tạo template thật: gói nhỏ (5 hoặc 10 suất), ưu đãi vừa phải đã đối chiếu giá vốn — KHÔNG giảm sâu để che UX
- In thẻ QR mẫu (giấy + ép nhựa hoặc móc khóa)
- Bật feature flag/tenant setting tương ứng

## 2. ĐO LƯỜNG
| Chỉ số | Cách đo | Ghi chú |
|---|---|---|
| Thời gian quét → xác nhận xong | Bấm giờ thực tế n ≥ 20 lượt | Đích: vài giây, không đếm thời gian làm món |
| Tổng thời gian giao dịch | Bấm giờ, so với flow tiền mặt cũ | Mục tiêu pilot < 60s với món sẵn |
| Lỗi quét / trừ nhầm / can thiệp tay | Log redemption + ghi chú người bán | Mỗi lỗi = tìm hiểu nguyên nhân |
| Tỷ lệ dùng lại | Khách mua combo quay lại dùng trong tuần | |
| Phản hồi người bán | Phỏng vấn ngắn: có bớt việc không, điểm khó | |

## 3. RV PRODUCTION (bắt buộc, theo `.devin/rules/runtime-verification.md`)
- L1 API checks → L2 static assets → L3 Playwright runtime → L4 UI flow → L5 manual browser
- **STOP ở lớp lỗi đầu tiên** — không nhảy lớp
- Verify đặc thù: storefront card hiển thị · mua end-to-end · QR tải được · POS quét thật trên điện thoại/tablet của quán · trừ suất đúng · hoàn lượt · khóa thẻ

## 4. GO / NO-GO
- **GO (mở rộng tenant tiếp):** redeem ổn định, người bán muốn tiếp tục, không lỗi integrity
- **NO-GO / điều chỉnh:** chậm do chế biến chứ không do thanh toán · quét lỗi nhiều · người bán thấy phiền hơn tiền mặt → báo cáo + đề xuất trước khi sửa

## 5. ACCEPTANCE
- [ ] ≥ 5 combo bán thật, ≥ 20 lượt redeem thật, 0 vi phạm số dư/trừ lặp
- [ ] RV 5 lớp pass hoặc lỗi đã fix và re-verify
- [ ] Báo cáo KPI + quyết định Go/No-Go ghi vào project_state.md
