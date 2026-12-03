# Task Card — A6: RV sweep-first (script + mock camera + report)

- **SRS:** `docs/specs/SRS_Parking_Camera_Provider_v1.0.md` §14
- **Master plan:** `docs/AI/plans/parking-camera-provider-master-plan.md` §6
- **Rule:** `.devin/rules/runtime-verification.md` §RV SWEEP-FIRST
- **Wave:** A6 / 6 · **Mode:** IMPLEMENT (test harness) · **Gate 5:** KHÔNG
- **Phụ thuộc:** A5
- **Trạng thái:** 📝 PLANNED

---

## 1. Nguyên tắc (bắt buộc)

1. Viết sweep **trước** khi fix bất kỳ lỗi nào.
2. Chạy **1 lần** → thu toàn bộ FAIL → phân tích theo **cụm root-cause** (cascade / cùng class / kỳ vọng sai).
3. Fix **1 lần** → deploy **1 lần** → **re-sweep toàn bộ** (không chỉ case vừa fix).
4. Playwright E2E chỉ chạy **sau** khi sweep 0 FAIL.
5. Sweep phải **self-clean** + dùng dữ liệu **động** (`RV-{timestamp}`).

---

## 2. Files

| File | Vai trò |
|---|---|
| `6_Testing/rv-scripts/parking-camera-rv-sweep.mjs` | Sweep chính (~40 checks) |
| `6_Testing/rv-scripts/mock-camera-server.mjs` | Mock camera (snapshot/onvif/slow/big/auth/html/redirect) |
| `6_Testing/rv-scripts/docker-compose.rv-mock.yml` | Chạy mock trên `vanan-shop-a` (VPC internal) |
| `.devin/parking-camera-rv-report.json` | Report (gitignored) |

---

## 3. Mock camera endpoints

| Route | Trả về | Dùng cho |
|---|---|---|
| `GET /snapshot` | JPEG 1×1 (`FF D8 FF`) | happy path |
| `GET /onvif/device_service` | SOAP `GetCapabilities` fixture | ONVIF |
| `GET /onvif/media_service` | SOAP `GetProfiles` + `GetSnapshotUri` | ONVIF |
| `GET /slow` | delay 10s | `CAM_TIMEOUT` |
| `GET /big` | 3 MB JPEG | `CAM_TOO_LARGE` |
| `GET /auth` | 401 nếu không `Authorization` | `CAM_AUTH_FAILED` |
| `GET /html` | `text/html` | `CAM_INVALID_RESPONSE` |
| `GET /redirect` | 302 → `http://169.254.169.254/` | chặn redirect/SSRF |
| `GET /png` | PNG bytes | magic bytes reject |

- Mock chạy trong VPC (`10.x`) → hợp lệ `Parking:AllowedPrivateCidrs`.
- Không public ra internet; firewall chặn.
- Tắt container sau RV.

---

## 4. Sweep checks (~40)

### L0 — Registry (6)

| # | Check | Kỳ vọng |
|---|---|---|
| 1 | `GET /api/parking/providers` với Owner token | 200 |
| 2 | Có `onvif` | true |
| 3 | Có `http-snapshot` | true |
| 4 | `onvif.capabilities.supportsOnvif` | true |
| 5 | `http-snapshot.capabilities.supportsOnvif` | false |
| 6 | Không có provider ID trùng | true |

### L1 — API (14)

| # | Check | Kỳ vọng |
|---|---|---|
| 7 | Không token → list | 401 |
| 8 | Guard token → create | 403 |
| 9 | Create camera mock | 201 + id |
| 10 | Get by id | 200 |
| 11 | Response không chứa `password` | true |
| 12 | Create endpoint `ftp://...` | 400 |
| 13 | Create endpoint `http://user:pass@host` | 400 |
| 14 | Create endpoint `http://169.254.169.254` | 400 `CAM_SSRF_BLOCKED` |
| 15 | Create endpoint `http://8.8.8.8` | 400 `CAM_SSRF_BLOCKED` |
| 16 | Update đổi `providerId` | 400 |
| 17 | Disable | 200; list vẫn có row, `isEnabled=false` |
| 18 | Cross-tenant get | 404 |
| 19 | Capture với Guard token | 200 + key |
| 20 | Capture với Owner token | 403 |

### L2 — Static/DB/Secret (8)

| # | Check | Kỳ vọng |
|---|---|---|
| 21 | Migration `AddParkingCameras` đã apply | true |
| 22 | Bảng `ParkingCameras` tồn tại | true |
| 23 | Index `(TenantId, GateCode)` unique | true |
| 24 | Response list không chứa `password`/`cipher` | true |
| 25 | Create/Update response deep-scan JSON: không có `password`/`cipher`/`username` | true |
| 26 | Static asset marker build mới (`ParkingCameraController` route) | 200/401 (không 404) |
| 27 | Feature flag off → capture | 503 `CAM_DISABLED` (theo thiết kế) |
| 28 | Feature flag off → issue vẫn OK | 200 |

### L3 — UI (8)

| # | Check | Kỳ vọng |
|---|---|---|
| 29 | Owner login → `/parking/cameras` | 200, render |
| 30 | Empty/rows render | đúng |
| 31 | Tạo camera qua UI | row mới |
| 32 | Test kết nối mock | "PASS"/latency |
| 33 | Preview `<img>` có `src` | true |
| 34 | Sửa endpoint sang `/auth` | alert `CAM_AUTH_FAILED` |
| 35 | Tắt camera | badge "Đã tắt", row còn |
| 36 | Guard login → `/parking/cameras` | không thấy link / 302 |

### L4 — Flow (4)

| # | Check | Kỳ vọng |
|---|---|---|
| 37 | Issue không camera | 200, `platePhotoKey=""` |
| 38 | Issue camera mock | 200, `platePhotoKey` non-empty |
| 39 | Issue camera offline (`/slow`) | 200, `evidenceMissing=true`, `captureErrorCode=CAM_TIMEOUT` |
| 40 | Verify session → `platePhotoUrl` load được | 200 |

---

## 5. Script skeleton

```javascript
// 6_Testing/rv-scripts/parking-camera-rv-sweep.mjs
import fs from 'node:fs';
const API = process.env.PARKING_API ?? 'https://api2.khachvip.online';
const REPORT = '.devin/parking-camera-rv-report.json';
const results = [];
const check = (id, name, pass, detail) => {
  results.push({ id, name, pass, detail });
  console.log(`[${pass ? 'PASS' : 'FAIL'}] ${id} ${name} ${pass ? '' : JSON.stringify(detail)}`);
};

const login = async () => { /* POST /api/platform/login → token */ };
const owner = await login('sysadmin@vanan.vn'); // hoặc owner RV account
const stamp = Date.now();
let cameraId;

// L0 ...
// L1: create camera endpoint = process.env.MOCK_CAMERA_URL
// L2: fetch migration marker / grep log via SSH helper (optional)
// L3: Playwright (import { chromium }) — login UI, navigate
// L4: POST /api/guard/issue

// cleanup
await fetch(`${API}/api/parking/cameras/${cameraId}`, { method: 'DELETE', headers });
fs.writeFileSync(REPORT, JSON.stringify({ stamp, results }, null, 2));
const failed = results.filter(r => !r.pass);
process.exit(failed.length ? 1 : 0);
```

**Quy tắc script:**
- Không hardcode credential camera thật.
- Không in token/password ra console.
- Mọi request có timeout 10s.
- Cleanup trong `finally`.

---

## 6. Quy trình chạy

```
1. Deploy R-A (flag off) → bật flag trong cửa sổ RV
2. Start mock camera container trên vanan-shop-a
3. node 6_Testing/rv-scripts/parking-camera-rv-sweep.mjs
4. Đọc report → nhóm FAIL:
   - Cascade (1 FAIL gốc kéo theo) → fix gốc
   - Cùng class (2 controller cùng lỗi binding) → 1 fix
   - Kỳ vọng test sai → sửa check, không sửa code
5. Fix 1 lần → deploy 1 lần → re-sweep TOÀN BỘ
6. 0 FAIL → chạy Playwright E2E (nếu có spec) → L5 manual
7. Tắt mock + tắt flag + cleanup camera RV
```

---

## 6b. L5 — Manual (user, chỉ sau khi sweep 0 FAIL)

1. Cắm camera thật (Tapo/Hikvision) trong LAN + edge agent (Sprint B).
2. Cấu hình trên UI → Test kết nối → xem preview.
3. Cấp vé → mở session → thấy ảnh.
4. Rút camera → cấp vé → vẫn thành công, có cảnh báo thiếu bằng chứng.
5. Kiểm log không lộ credential:
   `gcloud compute ssh vanan-gateway --command "docker logs <gateway> --since 30m 2>&1 | grep -ci 'password'"` → **0**.

---

## 7. Acceptance

- [ ] Script chạy được 2 lần liên tiếp, không rác DB (self-clean).
- [ ] Report JSON có đủ 40 check + detail.
- [ ] Không credential trong report/log.
- [ ] 0 FAIL trước khi tuyên bố Sprint A DONE.
- [ ] L5 manual có kết quả ghi lại (ảnh chụp màn hình).

---

## 8. Rủi ro

| Rủi ro | Giảm thiểu |
|---|---|
| Mock quá "đẹp" → bỏ sót bug thật | L5 với camera thật + case ảnh mờ/timeout |
| Sweep fail vì flag off | Bật flag trong cửa sổ RV, ghi rõ |
| Report lộ token | Không log header; mask |
| Cleanup fail → rác tenant | `finally` + assert count=0; nếu fail → xóa tay qua psql |
| CD 15–17 phút/vòng | Sweep-first: 1 deploy thay vì N |
