# Demo Credentials — HTX (member-as-User)

> Convention doc — **KHÔNG ghi password thật ở đây**. Password member luôn được provision
> mặc định `Demo@2026` và member **bắt buộc đổi ngay lần đăng nhập đầu** (middleware gate).
> Sau khi member đổi, password thật chỉ member biết — officer reset về `Demo@2026` khi cần.

## HTX demo tenant

`3c0b2535-7366-40ea-9e46-6c68bfac5180` (HTX Nông nghiệp demo — PG `VanAnDbContext`).

## Officer accounts (Owner role trên HTX tenant)

Maker-checker (#220) cần ≥2 officer. Tạo bằng quy trình user tenant chuẩn
(admin Users màn hoặc seed script) — role `Owner` trên tenant HTX → policy `HtxMembershipOfficer`.

| Username (convention) | Vai trò | Ghi chú |
|---|---|---|
| `htx-officer-1` | Owner — Chủ tịch HTX | maker |
| `htx-officer-2` | Owner — Kế toán/thư ký | checker |

## Member accounts (HtxMember role — provision bởi officer)

Cấp qua **ShopERP → /admin/membership → tab "Sổ đăng ký thành viên" → nút "Cấp TK"**
(hoặc `POST /api/membership/members/{id}/account`). Username mặc định `mem-{membernumber-lowercase}`.

| Username | Member | Loại | Member sees |
|---|---|---|---|
| `mem-htx-2026-0001` | HTX-2026-0001 | Official | full money story waterfall |
| `mem-htx-2026-0002` | HTX-2026-0002 | Official | full waterfall |
| `mem-htx-2026-0005` | HTX-2026-0005 | LinkedNonCapital | không thấy pool phân phối (Đ86.3a) |

## Cách member đăng nhập

| Surface | Identity | Dùng khi |
|---|---|---|
| `hoptacxa.timlathay.com` (canonical) | SĐT/email + OTP (Brevo) | member thường — đầy đủ money story, action center, GroupOffer |
| ShopERP `/htx/me` | username + password | member kiêm vận hành (kế toán/thư ký) hoặc member không có contact OTP |

## Mint / reset thủ công (ops)

- Provision: officer bấm "Cấp TK" hoặc `POST /api/membership/members/{id}/account` với JWT Owner + `tenant_id` claim của HTX.
- Reset: nút "Reset MK" hoặc `POST .../account/reprovision` — revoke JWT cũ (TokenVersion bump), pass về `Demo@2026`.
- KHÔNG tạo `DemoUser` tay bằng SQL — phải qua `MemberRegistryService.ProvisionUserAccountAsync` (atomic: user + UserTenant + MemberUserId + unique username check).
