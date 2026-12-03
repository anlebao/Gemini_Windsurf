# MASTER PLAN: Parking Camera Provider (Tier 3 — box + IP camera)

> **Created:** 2026-12-03
> **Last Updated:** 2026-12-03 (Tier 3 — hạ ưu tiên sau Guard Offline-First)
> **Tier 2 (BrowserDirect) + Tier 1 (kiosk):** xem `docs/AI/plans/guard-offline-first-master-plan.md`
> **SRS:** `docs/specs/SRS_Parking_Camera_Provider_v1.0.md` (Tier 3)
> **Nguồn:** directive user 2026-12-03 — *"bảo vệ không phải chụp hình bằng điện thoại… tích hợp camera… provider giống e-invoice để shop owner có nhiều lựa chọn"*
> **Workflow:** `newfeaturebuild.md` (ANALYZE → IMPLEMENT)
> **Domain modification:** YES — `ParkingCamera` + `CameraTransport` (Gate 5, cần duyệt)
> **Architecture change:** YES — thêm provider registry thứ 3 + tách `ProviderAttribute` dùng chung
> **Approval:** PENDING — user duyệt SRS + plan trước khi code Sprint A

---

## Release Status

| Release | Sprints | Nội dung | Trạng thái |
|---|---|---|---|
| **R-A** | A0–A6 | Provider contract + ONVIF + HTTP snapshot + entity + API + UI + mock RV | 📝 PLANNED |
| **R-B** | B1 | Edge agent LAN + transport `EdgeAgent` + capture-on-issue + fallback + telemetry (gộp B1–B3) | 📝 PLANNED — cần duyệt csproj |
| **R-C** | C1–C2 | Imou Cloud + Ezviz Cloud | 📝 BACKLOG |
| **R-D** | D1–D2 | ANPR + barrier + 4-eyes override | 📝 BACKLOG — chỉ khi KPI chứng minh |

**Release strategy:**
- Feature flag `Parking:CameraProviderEnabled` default **false**.
- Mỗi release deploy độc lập; flag off = không thay đổi hành vi hiện tại.
- Không release nào được làm fail `Issue` khi camera lỗi (INV-CAM-05).

---

## 1. Problem Statement

### 1.1 Hiện trạng (evidence)

| # | Vấn đề | Evidence |
|---|---|---|
| P1 | Ảnh biển bắt buộc ở API | `GuardController.cs:168-169` |
| P2 | Ảnh biển bắt buộc ở Domain | `1_Shared/Domain.cs:6153-6154` |
| P3 | Guard thao tác 4–6 nút/lượt | `Scan.razor:45-53` |
| P4 | Camera điện thoại phụ thuộc tay người | `guard-camera.js:95-118` |
| P5 | Không có cấu hình camera/tenant | 0 kết quả `ParkingCamera` |
| P6 | Không có provider abstraction cho camera | chỉ có e-invoice/POS |
| P7 | Ảnh khuôn mặt khách đang được khuyến khích | `Scan.razor:86-97` |

### 1.2 Hệ quả

- Bảo vệ **rời mắt khỏi cổng** để chụp ảnh → đúng lúc rủi ro mất xe cao nhất.
- 30–60s/lượt → ùn xe giờ cao điểm (100–300 xe/ngày, 1–2 cổng).
- Dữ liệu khuôn mặt khách lưu không cần thiết → rủi ro tuân thủ NĐ 13/2023.
- Không có cách dùng camera cố định dù shop đã/sẽ mua.

### 1.3 Mục tiêu

Xem SRS §1.2 (G1–G6). Tóm tắt: **1 thao tác/lượt · ≤10s · ≥90% ảnh tự động · 0% chặn cổng · ≥2 provider**.

---

## 2. Solution

### 2.1 Nguyên tắc

1. **Camera là sensor, không phải tool** — guard không cầm thiết bị.
2. **Provider theo giao thức** — ONVIF/HTTP snapshot phủ 90% camera rẻ.
3. **Tách Provider × Transport** — tránh 6 hãng × 3 topology.
4. **Degrade, không chặn** — camera lỗi vẫn cấp vé.
5. **Bring your own camera** — không bán hardware.

### 2.2 Kiến trúc

```
                    ┌────────────────────────────────────┐
ShopERP (Owner UI) ─┤  Gateway /api/parking/cameras      │
                    │    ├─ CameraProviderRegistry        │
                    │    ├─ CameraProviderFactory         │
                    │    ├─ ParkingCamera (PG)            │
                    │    └─ CameraCaptureService          │
                    └───────────────┬────────────────────┘
                                    │
              ┌─────────────────────┼─────────────────────┐
        EdgeAgent (B)          VendorCloud (C)       GatewayDirect (A/RV)
         LAN shop               Imou/Ezviz            mock / VPC internal
              │                     │                     │
        ONVIF / CGI / ISAPI    Cloud REST             mock HTTP
```

### 2.3 Vì sao không gộp Provider và Transport

| Nếu gộp | Nếu tách |
|---|---|
| `TapoEdgeProvider`, `TapoCloudProvider`, `HikEdgeProvider`… | `onvif` + `http-snapshot` + `edge-agent` |
| 6 hãng × 3 topology = 18 class | 2 provider + 1 transport = 3 class |
| Thêm hãng = thêm 3 class | Thêm hãng = 0 class (nếu theo ONVIF) |

### 2.4 Vì sao Sprint A chưa chụp được LAN

Gateway/ShopERP chạy trên VPS cloud; camera shop nằm sau NAT (`192.168.x.x`). Trình duyệt HTTPS không fetch được `http://` (mixed content). Do đó:

- **Sprint A** = contract + provider + UI + entity, kiểm chứng bằng **mock camera trên VPC internal** (`10.x`, hợp lệ RFC1918) + unit test.
- **Sprint B** = edge agent trong LAN → mới chụp được camera thật.
- **Sprint C** = vendor cloud → shop không cần edge box.

Đây là giới hạn topology, không phải thiếu sót thiết kế. Ghi rõ để tránh kỳ vọng sai (SRS R3).

---

## 3. Scope

### 3.1 In scope — Sprint A

| Card | Nội dung |
|---|---|
| A0 | Tách `ProviderAttribute` ra `Services/Providers` dùng chung (retrofit TDD, không đổi hành vi) |
| A1 | `ICameraProvider` + `CameraCapabilities` + registry + factory + DI |
| A2 | `OnvifCameraProvider` (GetCapabilities → GetProfiles → GetSnapshotUri → GET JPEG) |
| A3 | `HttpSnapshotCameraProvider` (template + preset Hikvision/Dahua/Reolink) |
| A4 | `ParkingCamera` entity + EF + migration + repository + validator + protector + controller |
| A5 | Admin UI `/parking/cameras` + `/parking/cameras/{id}` + API client + NavMenu |
| A6 | RV sweep script + mock camera + report |

### 3.2 In scope — Sprint B/C (plan only)

- B1: edge agent (SignalR command channel + capture) — **bao gồm** transport `EdgeAgent`, capture-on-issue thật, fallback chain, telemetry (gộp B1–B3).
- C1: `imou-cloud`, C2: `ezviz-cloud`.

### 3.3 Out of scope (v1)

- ANPR, barrier, thu phí, ghi hình, nhận dạng khuôn mặt, PTZ automation.
- Bán/phân phối hardware.
- Live view trên tablet (Q2 — mặc định không).

---

## 4. Sprint Dependency Graph

```
A0 (ProviderAttribute shared)
  │
  ├── A1 (contract + registry + factory)
  │       │
  │       ├── A2 (ONVIF) ──┐
  │       └── A3 (HTTP)  ──┤
  │                         │
  └── A4 (ParkingCamera) ───┤
                            │
                        A5 (Admin UI)
                            │
                        A6 (RV sweep) ──► R-A deploy (flag off)
                                              │
                                    B1 (edge agent + transport + fallback) ──► R-B
                                              │
                                    C1/C2 (vendor cloud) ──► R-C
                                              │
                                    D1/D2 (ANPR/barrier) ──► R-D
```

**Thứ tự bắt buộc:**
- A0 trước A1 (tránh import chéo khi thêm registry thứ 3).
- A1 trước A2/A3 (contract trước implementation).
- A4 song song A2/A3 được (không phụ thuộc provider cụ thể).
- A5 sau A1 + A4 (cần API + entity).
- A6 sau A5 (sweep cần UI + API).

---

## 5. Success Criteria

### Sprint A

1. `GET /api/parking/providers` trả `onvif` + `http-snapshot` với capabilities đúng.
2. Tạo camera với endpoint mock → **Test kết nối** PASS, latency đo được, preview hiển thị.
3. Tạo camera với `http://169.254.169.254` → `CAM_SSRF_BLOCKED`.
4. Tenant B không thấy camera tenant A (404).
5. Response/log không chứa password (assert).
6. `/parking/cameras` render UI Platform, không HTML thô.
7. RV sweep L0–L3 **0 FAIL**; L4 có 2/4 (issue không camera + issue camera mock).
8. `dotnet build` 0 error · `guard-check.ps1` PASS · Core.Tests PASS.

### Sprint B

1. Edge agent chạy trong LAN, kết nối SignalR tới Gateway.
2. Cấp vé → ảnh từ camera thật (Tapo/Hikvision) xuất hiện trong `VehicleSession.PlatePhotoKey`.
3. Rút điện camera → issue vẫn thành công, `evidenceMissing=true` (100%).
4. RV sweep L4 **4/4** với camera thật.

### Sprint C

1. Imou Cloud: bind device → capture → ảnh R2.
2. Ezviz Cloud: token → capture → ảnh R2.
3. Health check phân biệt lỗi auth vs offline.

### Sprint D

1. ANPR entry tạo session tự động ≥ 85% accuracy trên biển thật.
2. Exit match ≥ 90%; ngoại lệ đẩy màn hình guard.
3. Override cần PIN ca trưởng (4-eyes).

---

## 6. RV Plan — SWEEP FIRST

### 6.1 Nguyên tắc

Theo `.devin/rules/runtime-verification.md` §RV SWEEP-FIRST:

1. Viết sweep **trước** khi fix bất kỳ lỗi nào.
2. Chạy 1 lần → thu **toàn bộ** FAIL → phân tích theo cụm root-cause.
3. Fix 1 lần → deploy 1 lần → **re-sweep toàn bộ** (không chỉ case vừa fix).
4. Playwright chỉ chạy **sau** khi sweep sạch.
5. Sweep phải self-clean + dùng dữ liệu động.

### 6.2 Script

`6_Testing/rv-scripts/parking-camera-rv-sweep.mjs` (~40 checks)

| Lớp | Checks | Ví dụ |
|---|---|---|
| L0 Registry | 6 | provider list có 2 ID; capability flags; attribute discovery; factory unknown → lỗi rõ |
| L1 API | 14 | 401/403; CRUD; validate scheme; reject userinfo; SSRF; disable không xóa; cross-tenant 404; capture disabled |
| L2 Static/DB | 8 | migration applied; bảng tồn tại; response không password; log không password; marker build mới |
| L3 UI | 8 | render list; capability matrix; tạo camera; test kết nối mock; preview; alert lỗi |
| L4 Flow | 4 | issue không camera; issue camera mock; camera offline → evidenceMissing; verify hiển thị ảnh |

### 6.3 Mock camera

- Container node trên `vanan-shop-a` (VPC internal `10.x`):
  - `GET /snapshot` → JPEG 1×1 (magic `FF D8 FF`).
  - `GET /onvif/device_service` + `/onvif/media_service` → SOAP fixture.
  - `GET /slow` → delay 10s (test timeout).
  - `GET /big` → 3 MB (test size reject).
  - `GET /auth` → 401 nếu không Digest (test auth fail).
- Không dùng camera thật trong sweep; camera thật chỉ ở L5 manual.

### 6.4 Report & cleanup

- Report: `.devin/parking-camera-rv-report.json`.
- Cleanup: disable + delete camera `RV-{timestamp}`; assert `count=0`.
- Không log credential; nếu cần assert, dùng hash.

### 6.5 L5 manual (user)

1. Cắm camera thật (Tapo/Hikvision) trong LAN + edge agent (Sprint B).
2. Cấu hình trên UI → Test kết nối → xem preview.
3. Cấp vé → mở session → thấy ảnh.
4. Rút camera → cấp vé → vẫn thành công, có cảnh báo thiếu bằng chứng.

---

## 7. Ops Prerequisites

| # | Hạng mục | Ghi chú |
|---|---|---|
| O1 | `DataProtection:KeyDirectory` persist trên Gateway | Đã có (`2_Gateway/Program.cs:171-181`) — không được để mất key ring, nếu không credential không giải mã được |
| O2 | Config keys | `Parking:CameraProviderEnabled=false` · `Parking:CaptureTimeoutSeconds=5` · `Parking:MaxImageBytes=2097152` · `Parking:AllowedPrivateCidrs=10.0.0.0/8,172.16.0.0/12,192.168.0.0/16` |
| O3 | R2 prefix | Dùng `plates/{tenantId}/` — không cần bucket mới |
| O4 | Migration | `AddParkingCameras` chạy tự động qua CD; verify `0 DROP` |
| O5 | Mock camera container | Chỉ bật trong cửa sổ RV, tắt sau |
| O6 | Không thêm secret mới | Credential camera nằm trong DB (mã hóa), không dùng env |

---

## 8. Risk Assessment

| # | Rủi ro | Tác động | Giảm thiểu |
|---|---|---|---|
| R1 | Shop mua camera không ONVIF/HTTP | Không dùng được | Danh mục verified + hướng dẫn |
| R2 | Camera rẻ thiếu WDR → biển cháy | Ảnh vô dụng | Điểm dừng + exposure; không hứa ANPR |
| R3 | Hiểu nhầm "Sprint A = xong production" | Kỳ vọng sai | Ghi rõ §2.4 + SRS §15 |
| R4 | Credential lộ qua log | Bảo mật | Redaction + test |
| R5 | SSRF | Bảo mật cloud | Allowlist + DNS re-check |
| R6 | Camera chết giờ cao điểm | Mất bằng chứng | Fallback + cờ |
| R7 | Edge agent cần csproj mới | Governance | Card B1 xin duyệt riêng |
| R8 | Vendor cloud đổi API | Provider hỏng | Contract test + pin version |
| R9 | Key ring mất khi redeploy | Không giải mã credential | O1 + backup key dir |
| R10 | Sweep dùng mock quá "đẹp" → bỏ sót bug thật | RV false negative | L5 manual với camera thật + data bẩn (ảnh mờ, timeout) |

---

## 9. Decision Log

| ID | Quyết định | Trạng thái |
|---|---|---|
| D1 | Copy pattern e-invoice (stateless + registry + factory + attribute) | Đề xuất |
| D2 | Tách Provider × Transport | Đề xuất |
| D3 | v1 = `onvif` + `http-snapshot` | Đề xuất |
| D4 | Ảnh optional, camera lỗi không chặn cổng | Đề xuất |
| D5 | Credential mã hóa DataProtection | Đề xuất |
| D6 | Không lưu khuôn mặt mặc định | Đề xuất |
| D7 | Không bán hardware | Đề xuất |
| D8 | `ProviderId` bất biến | Đề xuất |
| D9 | Feature flag default off | Đề xuất |
| D10 | Sprint A mock/VPC, Sprint B LAN | Đề xuất |
| D11 | Tách `ProviderAttribute` trước registry thứ 3 | Đề xuất |

---

## 10. Open Questions

| ID | Câu hỏi | Chặn sprint | Đề xuất |
|---|---|---|---|
| Q1 | Edge agent đóng gói: Docker mini PC / Android / Termux? | B1 | Docker trên mini PC; xin duyệt csproj |
| Q2 | Live view trên tablet? | A2/A3 | Không v1 |
| Q3 | Retention ảnh? | A4 | 30 ngày, per tenant |
| Q4 | Có thu phí giữ xe? | — | Không, ngoài scope |
| Q5 | Mở ANPR khi nào? | D | Khi K2 < 90% hoặc có yêu cầu ticketless |
| Q6 | Camera cho xe máy + ô tô riêng? | A5 | 1 camera góc rộng/cổng v1 |
| Q7 | Có cần "verified camera list" ngay Sprint A? | A5 | Static JSON P1, không chặn |

---

## 11. Definition of Done (toàn plan)

- [ ] SRS + master plan + task cards được duyệt.
- [ ] Sprint A: sweep L0–L3 0 FAIL + build/guard-check/tests PASS.
- [ ] Sprint B: L4 4/4 với camera thật.
- [ ] Không regression e-invoice/POS provider (A0).
- [ ] Không credential trong log/report.
- [ ] Feature flag off mặc định trên production.
- [ ] project_state.md cập nhật sau mỗi release.
