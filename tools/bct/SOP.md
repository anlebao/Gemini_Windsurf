# SOP — Dịch vụ hồ sơ TMĐT (concierge) cho tenant Vạn An

> Nguồn quy trình: `.devin/skills/thong-bao-website-bct/SKILL.md` (đã verify thực tế dhigh.net — Sở CT Nghệ An, 17/12/2026).
> Contract kỹ thuật: `docs/AI/tasks/bct_compliance/task_bct_concierge_mvp.md`.

## NGUYÊN TẮC (không được phá)

- Tenant tự đăng nhập VNeID/dichvucong/online.gov.vn — ops KHÔNG nhận mật khẩu/OTP.
- Tenant tự bấm "Lưu & Gửi duyệt" — ops chỉ được bấm "Lưu nháp" khi tenant đồng ý.
- Không lưu ảnh CCCD/ĐKDN trong repo hay cloud form; file PDF hồ sơ để trong `tools/bct/out/` (đã gitignore).
- Nội dung chính sách phải tenant duyệt — không tự đặt cam kết (SLA, hoàn tiền) tenant chưa đồng ý.

## BIẾN MÔI TRƯỜNG

| Biến | Dùng cho |
|---|---|
| `BCT_ADMIN_TOKEN` | SystemAdmin JWT cho generate-pages (upsert legal pages) |
| `--base` | `https://app2-demo.timlathay.com` (demo) / `https://app2.khachvip.online` (prod) |
| `--api` | `https://api2-demo.timlathay.com` / `https://api2.khachvip.online` |

## QUY TRÌNH 8 BƯỚC

### 1. Tài khoản (tenant tự làm, ops hướng dẫn)
- dichvucong.moit.gov.vn (VNeID) → hồ sơ đủ ô → đăng ký dịch vụ "Thủ tục thông báo, đăng ký TMĐT" → chờ "Đã duyệt" → đăng nhập online.gov.vn.
- Lỗi thường gặp + cách xử lý: `.devin/skills/thong-bao-website-bct/references/dien-form-online-gov-vn.md` mục Tài khoản.

### 2. Intake
- Thu `tmdt-profile.json` (mẫu: `.devin/skills/thong-bao-website-bct/assets/tmdt-profile.ca-nhan.sample.json`).
- Validate: `python3 ../../.devin/skills/thong-bao-website-bct/scripts/validate_profile.py tmdt-profile.json`
- Tenant tự nhập trên ShopERP → "Hồ sơ TMĐT" (khi G2 xong); tới đó ops chỉ kiểm lại.

### 3. Generate legal pages → storefront
```
node generate-pages.mjs --tenant <guid> --slug <slug> --profile tmdt-profile.json \
  --api https://api2-demo.timlathay.com --token $BCT_ADMIN_TOKEN
# review trước bằng: --dry-run --out out/<slug>
```
Verify: mở `https://<host>/store/<slug>/legal/privacy` — thấy nội dung.

### 4. Audit storefront
```
node audit-site.cjs --base https://app2-demo.timlathay.com --slug <slug> --checkout /checkout
```
Sửa hết FAIL trước khi tiếp (thiếu trang → generate lại; footer thiếu field → sửa profile).

### 5. Capture 8 PDF
```
node capture-pages.cjs --base https://app2-demo.timlathay.com --slug <slug> --out out/<slug>
```
Mở vài file: đủ trang, không cắt, có thông tin người bán. Nội dung web/PDF/form phải khớp.

### 6. Điền form (họp online với tenant)
- online.gov.vn → "Nền tảng TMĐT kinh doanh trực tiếp có đặt hàng trực tuyến" → Tạo hồ sơ mới.
- Nội dung từng ô + mẹo: `references/dien-form-online-gov-vn.md`. 7 ô chính sách: render từ `assets/templates/tom-tat-7-muc-ke-khai.txt`.
- Lưu nháp sớm. Hosting lạ → "Khác" + tên. Để tenant tự gửi.

### 7. Khi bị "Cần bổ sung thông tin"
- Đọc kỹ yêu cầu → sửa web (bước 3) → audit (4) → capture lại PDF (5) → thay file trong hồ sơ → soạn sẵn phản hồi cho tenant.

### 8. Sau "Đã xác nhận"
- Lấy mã nhúng trong hồ sơ → admin nhập `MoitBadgeHtml` + `MoitPublicUrl` → badge tự hiện ở footer.
- Mở bán lại nếu shop đang khóa checkout.
- Đổi thông tin đã khai → "Chỉnh sửa hồ sơ" trong 20 ngày làm việc.

## TRACKER

Theo dõi mỗi tenant: trạng thái (NotStarted→Confirmed), ngày nộp, lần bổ sung, thời hạn. DossierStatus trong hệ thống cập nhật qua admin endpoint (G1).
