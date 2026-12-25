# QC Test Plan — Spine vận hành VIP (A+C+D+B)

> **Mục tiêu:** verify toàn bộ luồng Priority theo `docs/guides/priority-user-guide.md` trên demo host trước khi pilot khách thật.
> **Phê duyệt:** 2026-12-25 — phương án (a): 1 giao dịch Tingee production thật 50k (vé VIP tuần) làm production validation transaction.
> **Môi trường:** demo host `vanan-demo` (192.168.1.146) · entry `https://priority-demo.timlathay.com` · staff/owner ShopERP qua `https://diemthuong2-demo.timlathay.com`
> **Kỷ luật evidence (T4):** PASS không evidence = chưa test. Mọi dòng PASS bắt buộc kèm screenshot/log excerpt/DB row cụ thể.

---

## 0. Thuật ngữ & vai trò test

| Vai trò | Dùng gì | Ghi chú |
|---|---|---|
| Khách A (có tài khoản) | Browser profile riêng / điện thoại thật | Đã login OTP trước, đã opt-in Priority |
| Khách B (chưa có tài khoản) | Browser incognito / điện thoại thật thứ 2 | Test magic QR onboarding |
| Nhân viên VIP | Browser desktop, tab ShopERP | Được owner cờ VIP trước |
| Nhân viên thường | Browser desktop, tab khác | KHÔNG được cờ VIP — test phân luồng cứng |
| Owner | Browser desktop | Quản lý + flag nhân viên |
| Quan sát hệ thống | 2 pane SSH tail logs | `docker logs -f demo-gateway-1` + `demo-shoperp-1` (lọc bớt SQL noise bằng grep -v) |

**SSH:** `ssh -i ~/.ssh/vanan_demo_key vanan@192.168.1.146`

**Đọc DB kiểm chứng:**
- PG orders: `sudo docker exec demo-postgres-1 psql -U <user> -d <db> -c "SELECT \"Id\",\"PrioritySessionId\",\"PriorityServiceFee\",\"Status\" FROM \"Orders\" ORDER BY \"CreatedAt\" DESC LIMIT 5;"` (điền user/db thật từ `.env.gateway` trên host — không copy secret ra ngoài)
- SQLite tenant: exec vào `demo-shoperp-1`, file DB tenant trong volume — check `PriorityBootstrapTokens` (ConsumedAt) và `VipStaffAssignments`

---

## 1. B1 — API smoke (5 phút, chạy đầu tiên)

Mục tiêu: loại 80% lỗi deploy/config trước khi tốn công test tay. **Nếu bất kỳ probe nào fail → STOP, fix trước, không đi tiếp.**

| # | Probe | Expect | Kết quả | Evidence |
|---|---|---|---|---|
| 1.1 | `curl -sI https://priority-demo.timlathay.com/` | 302 → `https://priority-demo.timlathay.com/priority` | ☐ | |
| 1.2 | `curl -s https://priority-demo.timlathay.com/priority` | 200 | ☐ | |
| 1.3 | `curl -s "https://priority-demo.timlathay.com/api/v1/priority/membership/plans?tenantId=<TENANT>"` | 200 + 3 gói (vé tuần 50k / tháng 300k / năm 1.9tr) | ☐ | |
| 1.4 | `curl -s "https://priority-demo.timlathay.com/api/v1/priority/me?tenantId=<TENANT>"` (no token) | 401 | ☐ | |
| 1.5 | `curl -s -X POST .../api/v1/priority/bootstrap/consume -d '{"tenantId":"<TENANT>","token":"probe"}'` | 400 `token_invalid` (KHÔNG phải 502) | ☐ | |
| 1.6 | `curl -s https://diemthuong2-demo.timlathay.com/` | 200 — không bị ảnh hưởng bởi config priority-demo | ☐ | |

`<TENANT>` = tenant demo thật — lấy từ owner account hoặc DB trước khi chạy.

---

## 2. B2 — Chuẩn bị test data (bắt buộc trước khi test luồng)

| # | Việc | Cách | Verify | Done |
|---|---|---|---|---|
| 2.1 | Owner login ShopERP demo OK | browser | vào được dashboard | ☐ |
| 2.2 | **Flag ≥1 nhân viên VIP** | `/admin/users` → toggle VIP cho nhân viên test | sqlite `VipStaffAssignments` có row active | ☐ |
| 2.3 | Nhân viên VIP có ca trực (Shift) đang mở | POS/shift management | đúng ca hiện tại | ☐ |
| 2.4 | Tenant bật `Priority_Enabled` | `/settings/shop-features` | toggle ON | ☐ |
| 2.5 | Cấu hình phụ thu VIP — pilot chốt: **FixedPerVisit 20.000đ/lượt** (owner đổi 25/12, v2) | `/settings/priority` | config version active đúng | ☐ |
| 2.6 | Khách A: tài khoản test đã opt-in Priority đầy đủ consent | KhachLink → profile | trạng thái opt-in ON | ☐ |
| 2.7 | In QR tại bàn mẫu: encode `https://priority-demo.timlathay.com/priority/checkin/<TENANT>` | generator bất kỳ + in giấy | quét thử bằng điện thoại ra đúng link | ☐ |
| 2.8 | (Optional) ghi NFC tag mẫu bằng NFC Tools — chưa lock tag | điện thoại Android/iPhone | chạm là popup mở đúng URL | ☐ |

---

## 3. B3 — P1 spine happy path: khách quen (A+C+D)

> Setup: 2 browser (khách A + nhân viên VIP) mở sẵn cạnh nhau; 2 pane logs SSH chạy; đồng hồ bấm giờ.

| # | Bước | Expected theo guide | Evidence bắt buộc | Kết quả |
|---|---|---|---|---|
| 3.1 | Khách A quét QR tại bàn (đã login) | Check-in **tự động, 0 chạm** — không cần bấm gì thêm | screen record/ảnh | ☐ |
| 3.2 | Đo thời gian đến alert inbox nhân viên | **≤3 giây** kể từ check-in thành công | timestamp logs + đồng hồ bấm | ☐ |
| 3.3 | Inbox hiển thị phiên mới | Display name đúng consent, **không lộ CustomerId**, tier badge | screenshot inbox | ☐ |
| 3.4 | Nhân viên bấm **"Tạo order"** trên thẻ phiên | POS mở `/pos?prioritySession=...`, customer gắn sẵn, **badge VIP hiển thị** | screenshot POS | ☐ |
| 3.5 | Chọn 1-2 món → xác nhận | Order chạy bếp ngay, không cần khách approve | screenshot | ☐ |
| 3.6 | **Verify DB (T4)** — PG Orders | Row order có `PrioritySessionId` đúng phiên + `PriorityServiceFee` = 20.000 (FixedPerVisit — 1 lượt/phiên) | psql output | ☐ |
| 3.7 | Inbox hiển thị order của phiên | Trạng thái realtime (Chờ xác nhận → Đang pha chế…) + tổng tiền | screenshot | ☐ |
| 3.8 | Khách A mở OrderTracking trên app | Thấy order + dòng **"Phí dịch vụ ưu tiên" 20k** tách riêng | screenshot app | ☐ |
| 3.9 | Cập nhật trạng thái order bên POS/bếp | Inbox đổi trạng thái theo realtime | screenshot trước/sau | ☐ |
| 3.10 | Thanh toán order (khách trả app HOẶC tiền mặt quầy) | Hoàn tất, tổng tiền = món + phụ thu đúng | screenshot hóa đơn | ☐ |
| 3.11 | Mark Served / checkout | Phiên đóng `EndReason=StaffCompleted` | sqlite session row | ☐ |

---

## 4. B4 — P0 money path: magic QR + giao dịch Tingee thật (PR-B)

> ⚠️ **PRODUCTION VALIDATION TRANSACTION — 50.000đ thật.** Chỉ chạy 1 lần, có kiểm soát. Ghi nhận mã giao dịch Tingee vào report.
> Setup: owner tạo sẵn; khách B incognito chưa từng có tài khoản.

| # | Bước | Expected | Evidence | Kết quả |
|---|---|---|---|---|
| 4.1 | Nhân viên mở panel onboarding tại quầy → chọn gói **vé VIP tuần 50k** | Sinh magic QR/link — **không yêu cầu nhập SĐT hay tài khoản có sẵn** | screenshot panel | ☐ |
| 4.2 | Khách B quét magic QR | Mở `/priority/magic/{token}` — consume thành công, **auto-login không OTP** | video/ảnh | ☐ |
| 4.3 | Kiểm localStorage khách B | `customer_token` có giá trị thật (key giống login thường) | devtools screenshot | ☐ |
| 4.4 | Màn notice consent hiển thị | Nội dung đồng ý chia sẻ rõ ràng — khách xác nhận 1 chạm | screenshot | ☐ |
| 4.5 | Verify consent server-side | Opt-in đã granted các purpose bắt buộc (Presence/ProfileSharing/Personalization) | logs + API `/api/v1/priority/me` | ☐ |
| 4.6 | Redirect thanh toán Tingee | URL checkout Tingee hợp lệ, đúng số tiền 50.000đ | screenshot URL/màn Tingee | ☐ |
| 4.7 | **Thanh toán thật 50k** | Success trên Tingee | mã giao dịch: __________ | ☐ |
| 4.8 | Webhook Tingee → subscription active | Logs gateway nhận webhook, signature verify pass, không exception | log excerpt có timestamp | ☐ |
| 4.9 | Khách được redirect về **check-in deep link** sau thanh toán | Đúng `/priority/checkin/<TENANT>` — KHÔNG về trang chủ chung | screenshot | ☐ |
| 4.10 | Check-in thành công ngay sau đó | Phiên mở, inbox alert như spine thường | screenshot inbox | ☐ |
| 4.11 | **Verify subscription active** | `/api/v1/priority/me` trả membership active, đúng gói vé tuần, hạn 7 ngày | API response | ☐ |
| 4.12 | Verify customer mới trong DB | Customer row tồn tại, KHÔNG marked Verified (OTP upgrade sau) — theo thiết kế | DB check | ☐ |

---

## 5. B5 — Negative cases (phần QC kiếm tiền)

| # | Case | Expected | Evidence | Kết quả |
|---|---|---|---|---|
| 5.1 | **Quét lại magic token đã consume** (hoặc máy khác quét cùng mã) | 400 `token_invalid` — single-use enforce | curl/app response + `ConsumedAt` trong sqlite | ☐ |
| 5.2 | Token hết hạn TTL | Message lỗi thân thiện, không crash trắng màn hình | screenshot | ☐ |
| 5.3 | **Staff thường (chưa cờ VIP) mở `/priority/inbox`** | Thấy deny-state rõ ràng — KHÔNG thấy data khách, không nhận alert khi khách check-in | screenshot + đối chiếu logs fan-out | ☐ |
| 5.4 | Owner **bỏ cờ VIP giữa chừng** khi nhân viên đang phục vụ | Phiên mới không fan-out cho nhân viên đó nữa (behavior đúng theo thiết kế cứng) | logs | ☐ |
| 5.5 | Khách **tắt Priority Mode giữa phiên đang mở có order** | Phiên đóng ngay (AC-04); ghi nhận behavior của order đã link: fee vẫn tính đúng vì đã snapshot lúc tạo — document actual nếu khác | sqlite + psql | ☐ |
| 5.6 | Nhân viên **hết ca trực** → khách mới check-in | KHÔNG alert đến nhân viên hết ca (AC-07) — nếu không còn ai trong ca thì không ai nhận (đúng thiết kế) | logs fan-out | ☐ |
| 5.7 | Khách mạng yếu: WASM chưa load xong đã thao tác | Không crash; trạng thái loading rõ ràng | throttle devtools Fast 3G | ☐ |
| 5.8 | Check-in khi tenant `Priority_Enabled` OFF | Flow khách hoàn toàn bình thường, không thấy priority đâu | screenshot | ☐ |
| 5.9 | returnUrl attack: sửa returnUrl thành `https://evil.com` | Bị sanitize, quay về default — chống open-redirect (đã có unit test nhưng verify 1 lần tay) | devtools network | ☐ |

---

## 6. B6 — Thiết bị thật (vật lý, không thay thế được)

| # | Case | Expected | Kết quả |
|---|---|---|---|
| 6.1 | QR in giấy quét bằng camera điện thoại thật (iPhone) | Mở đúng deep link, vào flow | ☐ |
| 6.2 | QR in giấy quét bằng Android | Như trên | ☐ |
| 6.3 | QR trong điều kiện ánh sáng quán thật (tối/loá) | Vẫn quét được — nếu không thì ghi nhận cần cải thiện in ấn | ☐ |
| 6.4 | (Nếu có tag) NFC chạm iPhone màn hình khóa | Popup hiện, mở đúng URL | ☐ |
| 6.5 | NFC chạm Android | Như trên | ☐ |

---

## 7. Output sau đợt test (5 deliverable — bắt buộc đủ)

1. **Test Execution Report** — copy bảng checklist này sang report, mỗi dòng PASS/FAIL kèm evidence link. File: `docs/AI/reports/priority-vip-qc-report-<date>.md`
2. **Bug reports** — format: repro theo guide · expected-vs-actual · phân biệt rõ **code bug hay guide bug** · evidence · severity P0/P1/P2
3. **Go/No-Go assessment** — 1 trang: sẵn sàng pilot chưa + điều kiện vận hành bắt buộc + known issues có workaround
4. **Regression candidates** — danh sách case đáng automate (Playwright/test suite sau), KHÔNG viết automation trong đợt này
5. **Patch `docs/guides/priority-user-guide.md`** — mọi hành vi thật quan sát được khác guide phải cập nhật ngay; guide sau QC khớp 100% thực tế

---

## 8. Khai báo giao dịch production

| Trường | Giá trị |
|---|---|
| Mã giao dịch Tingee | *(điền sau bước 4.7)* |
| Số tiền | 50.000đ |
| Gói | vip-ticket-week |
| Tài khoản khách test | *(điền — customer B tạo qua magic link)* |
| Người thực hiện / thời điểm | *(điền)* |
| Xử lý sau test | Subscription giữ nguyên 7 ngày (không refund — là chi phí validation pilot đã duyệt) |

---

## 9. Go/No-Go criteria (chốt trước — không xô lệch lúc kết luận)

- **GO:** tất cả P0 pass + spine B3/B4 pass end-to-end + không bug P0 nào chưa fix
- **GO có điều kiện:** P0 pass nhưng có bug P1/P2 có workaround ghi rõ cho nhân viên — liệt kê điều kiện cụ thể
- **NO-GO:** bất kỳ fail nào ở: money path (4.6-4.11) · single-use token (5.1) · consent enforcement · phân luồng cứng (5.3) · fee áp sai (3.6)

---

## 10. Lưu ý vận hành trong lúc test

- **Dev-token window** (nếu cần auth nhanh cho API test): inline env theo secrets protocol — verify endpoint 404 sau khi xong + log vào task card
- Logs SQL noise nhiều — lọc: `docker logs -f demo-gateway-1 2>&1 | grep -viE 'SELECT|FROM|WHERE|ORDER|LIMIT|DbCommand|OutboxMessages'`
- Nếu phát hiện behavior đúng-thiết-kế-nhưng-gây-bối-rối (vd: inbox rỗng khi chưa flag ai) → không tính bug, nhưng phải ghi vào patch guide (deliverable 5)
- Không fix bug trong lúc test — ghi nhận, hoàn thành ma trận, triage sau. Ngoại lệ: bug chặn toàn bộ spine thì dừng, fix, chạy lại từ đầu phần bị ảnh hưởng
