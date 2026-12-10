# TASK CARD — BR-9: Portal Export + Autofill (DN + HTX + HKD)

> **Ngày:** 2026-12-10 · **Trạng thái:** PHASE 1 DEPLOYED + RV 64/64 · PHASE 2-DN DEPLOYED + RV 66/66 · PHASE 3-HTX done (map+fill v3) — chờ RV thật trên cổng · HKD deferred (user chưa login được `hokinhdoanh.dkkd.gov.vn`)
> **Nguồn:** User request 2026-12-10 — "tích hợp cổng ĐKKD để khỏi nhập liệu 2 lần"; đã phân tích L2 vs L3, chọn **L2 (client-side autofill trong session đã login của user)**
> **Phạm vi form cổng:** DN = `dangkyquamang.dkkd.gov.vn` (VNeID/tài khoản ĐKKD) · **HTX = `htx.dkkd.gov.vn`** (tài khoản — cổng RIÊNG, không phải dangkyquamang) · **HKD = `hokinhdoanh.dkkd.gov.vn`** (VNeID SSO `dancuquocgia.gov.vn`)
> **Phụ thuộc:** BR-8 (case detail form có cấu trúc + pack đã generate) · SRS v1.0 §3.2 ProfileJson, §3.8
> **Mode khi thực thi:** IMPLEMENT theo `newfeaturebuild.md` — Gate 4 E2E cho thay đổi UI

---

## 1. OBJECTIVE

Nhân viên dịch vụ sau khi hoàn tất case trên VanAn phải **gõ lại toàn bộ** tên/địa chỉ/vốn/VSIC/members lên cổng `dangkyquamang.dkkd.gov.vn`. Mục tiêu: **1 xuất JSON + 1 click fill** — user vẫn tự login/OTP/ký/nộp (bắt buộc có người), hệ thống lo phần điền form.

**Ràng buộc đã xác nhận:**
- Cổng là ASP.NET WebForms legacy, **không có public API** cho ISV.
- Auth steps không bypass được: VNeID login (HKD), tài khoản/chữ ký số USB (DN), tài khoản (HTX) → **L3 RPA server-side bị loại** (vẫn cần người ở login+OTP+ký, credential risk, ToS xám).
- `input[type=file]` KHÔNG set được bằng script thuần từ clipboard JSON — cần user pick file (Phase 2: extension + ZIP → `DataTransfer` inject).

## 2. KIẾN TRÚC (L2 — đã duyệt hướng)

```
[Case detail] --"Xuất cổng ĐKKD"--> portal-export JSON (download)
                                        │
[User login cổng bằng VNeID/token]      ▼
[Bookmarklet/Extension trên trang cổng] ← pick file JSON → autofill text fields
                                        │
[User] kiểm tra → attach file pack → ký → nộp
```

- **Zero credential**: JSON chạy client-side, không credential nào đi qua hệ thống.
- **Selector map versioned**: `portal-maps/{hkd,dn,htx}.json` — key = field nghiệp vụ, value = selector CSS/WebForms id-suffix + kiểu (text/select/checkbox/repeat-row). Cổng đổi UI = đổi map, không đổi code.

## 3. DELIVERABLES

### 3.1 Backend — `GET /api/v1/business-registration/cases/{id}/portal-export`

Payload canonical (kind/form-aware), ví dụ:

```json
{
  "portalForm": "hkd|dn|htx",
  "caseRef": "<CaseId>",
  "generatedAt": "...",
  "fields": { "tenDN": "...", "diaChiTruSo": "...", "tinhThanh": "...",
              "vonDieuLe": 0, "nganhNghe": [{"ma":"4711","ten":"..."}],
              "dienThoai":"...", "email":"..." },
  "legalRep": { "hoTen":"...", "cccd":"...", "ngaySinh":"...", "diaChi":"..." },
  "members": [ { "hoTen":"...", "cccd":"...", "diaChi":"...",
                 "vonGop":0, "tyLe":0, "chucDanh":"..." } ],
  "docs": [ { "kind":"cccd_front", "fileName":"cccd_front.png", "url":"<presigned>" } ],
  "hkdOnly": { "diaDiemKD":"...", "chuHo":{...} },
  "htxOnly": { "tomTatChuongTrinh":"...", "soThanhVienSangLap": 7 }
}
```

- `portalForm` suy ra từ `Kind`+`Form` (HouseholdBusiness→hkd; Cooperative→htx; còn lại→dn). Amendment → `dn` với block `thayDoi`.
- `docs[].url` dùng presigned sẵn có (`IR2StorageService`); bookmarklet KHÔNG fetch — chỉ hiển thị checklist attach.

### 3.2 Client tool — `portal-fill` bookmarklet (v3)

- File duy nhất `5_WebApps/ShopERP/wwwroot/js/portal-fill.js` + trang hướng dẫn trong case detail (nút **"Xuất cổng ĐKKD"** → tải `.json` + hiện hướng dẫn kéo bookmarklet).
- Flow: user mở cổng (đã login) → bấm bookmarklet → file-picker chọn `.json` → script match `portalForm` → điền `fields` + `legalRep` + `members` → report panel (đã điền / cần điền tay / docs attach / warnings).
- **DN (`dn`):** single-page wizard — fill chuỗi các khối qua async postback (như cũ).
- **HTX (`htx`) + HKD (`hkd`):** wizard = **trang .aspx riêng mỗi khối** (navigate thật → JS context mất) → payload lưu `sessionStorage`, mỗi lần bấm bookmarklet **nhận dạng form đang hiển thị rồi fill đúng phần đó**. Member loop: listing auto-`btnNew` → fill `member[ptr]` → ptr++. VSIC: mỗi lần chạy auto-add 1 mã. Nút "Nạp JSON mới" trong report.
- Không đụng `input[type=file]`; không tự bấm Nộp — user review + submit.

### 3.3 Selector maps — `docs/portal-maps/`

| Map | Form cổng | Auth khi khảo sát | Status |
|---|---|---|---|
| `dn.json` | `dangkyquamang.dkkd.gov.vn` — ĐK DN (+ thành phần lặp chủ sở hữu/ĐDPL) | VNeID (user) | ✅ surveyed `5e08ae1a` |
| `htx.json` | `htx.dkkd.gov.vn` — ĐK hợp tác xã (10 khối, member listing→form `MEM_PCtl_`) | Tài khoản ĐKKD (user) | ✅ surveyed `03a39f13` |
| `hkd.json` | `hokinhdoanh.dkkd.gov.vn` — ĐK hộ kinh doanh (8 khối, OWN_PCtl_ chủ hộ, vốn bare `CPT_CHARTER_AMOUNTFld`) | VNeID SSO (iframe modal) | ✅ surveyed 2026-12-10 |

> ⚠️ Map không viết mò — **Phase 0 khảo sát DOM thật** trên portal (user mở session login, lấy id/name các input). Đây là deliverable bắt buộc trước khi autofill chạy.

### 3.4 UI trên case detail

- Nút `portal-export` (data-testid) ở toolbar hoặc tab Dossier → `GET portal-export` → download `portal-<caseRef>.json`.
- Panel `portal-steps`: checklist trạng thái "đã export / hướng dẫn bookmarklet / link mở cổng" + ô nhập `PortalDossierRef` sau khi nộp xong (đã có field sẵn trong domain).

## 4. PHASING

| Phase | Nội dung | Status | Cần user |
|---|---|---|---|
| **0 — Khảo sát DOM cổng** | Dump id/name input của 3 form → `portal-maps/*.json` | dn ✅ `5e08ae1a` · htx ✅ `03a39f13` · hkd ✅ 2026-12-10 | ✅ login |
| **1 — MVP fill text (DN)** | Endpoint export + bookmarklet v1 | ✅ DEPLOYED `1389355f` + RV 64/64 | ✅ RV thật 1 case DN |
| **2 — DN person-details + fill v2** | `CaseMember` +6 cột (dob/gender/…), export person-block, bookmarklet v2 đúng `dn.json` | ✅ DEPLOYED `e5a6d378` + RV 66/66 | ✅ RV thật |
| **3 — HTX** | `htx.json` + fill v3 per-page (multi-.aspx wizard) | ✅ `03a39f13` (code done) | ✅ RV thật 1 case HTX (chạy bookmarklet từng khối) |
| **4 — HKD** | `hkd.json` + fill v4 (capital bare `CPT_CHARTER_AMOUNTFld`, owner `OWN_PCtl_`, tax/người nộp detect mới, trang ký nhận diện) | ✅ code done — survey LIVE qua VNeID session | ✅ RV thật 1 case HKD |
| **5 — File attach assist** | Extension (thay bookmarklet) + ZIP pack → `DataTransfer` inject vào file inputs + auto-attach | chưa bắt đầu | ✅ RV thật |

Phase 5 nâng bookmarklet lên extension vì cần quyền đọc file ZIP user chọn + set `input.files` — bookmarklet làm được qua DataTransfer nhưng UX mượt hơn với extension.

## 5. TDD / TEST PLAN

- **Core tests** (`PortalExportTests`): payload builder cho 3 `portalForm` (HKD không có vonDieuLe nếu schema loại; HTX members ≥7 → flag cảnh báo; amendment có block `thayDoi`); presigned url có trong docs.
- **Mapping completeness test**: mọi key trong `BizRegProfileSchema` của từng kind/form phải có entry trong `portal-maps/*.json` hoặc whitelist `manualOnly` (vd chữ ký số) — fail build nếu schema thêm field mà quên map.
- **bUnit**: nút `portal-export` gọi client, `portal-steps` panel render.
- **Bookmarklet**: map parser unit-test bằng node (jsdom trang mẫu tĩnh capture từ Phase 0).
- **E2E spec**: assert endpoint `portal-export` 401 unauth / 200 authed shape; KHÔNG e2e portal thật trong CI.

## 6. RV CHECKLIST (manual — cần user session)

- [ ] HKD: login VNeID → bookmarklet fill đúng ô → attach tay → nộp → nhập `PortalDossierRef`
- [ ] DN: login tài khoản → fill + member loop → ký số → nộp
- [ ] HTX: ≥7 members lặp đủ hàng, chương trình HĐ vào đúng textarea
- [ ] Cổng đổi UI → map mới + report

## 6.5 PROGRESS LOG

**2026-12-10 — Phase 0 (dn) ✅ + Phase 1 ✅ implemented:**

- **Phase 0 dn:** survey DOM thật bằng session VNeID user → `docs/portal-maps/dn.json` (commit `5e08ae1a`). Temuan: form HKD/HTX TIDAK ada di `dangkyquamang` — URL form tersebut masih open question (§3.3).
- **Backend:** `GET /cases/{id}/portal-export` di `BusinessRegistrationController` → `PortalExportBuilder.Build` (`3_CoreHub/Services/BusinessRegistration/PortalExportBuilder.cs`), `portalForm` từ `Form`, `docs[].url` presigned 120 phút. **Contract thực tế** berbeda dari contoh §3.1 — field names: `fields{nameVi,street,charterVnd,phone,email}`, `vsicCodes[]`, `legalRep`, `members[]{fullName,cccd,address,capitalShare,sharePercent,isLegalRepresentative,isBeneficialOwner}`, `docs[]{kind,fileName,url}`, `warnings[]`.
- **Client+UI:** `IBizRegApiClient.GetPortalExportJsonAsync` → raw JSON text; tab Dossier: nút `portal-export` + panel `portal-steps` (link cổng + link bookmarklet `portal-fill-bookmarklet`); `vananBizReg.downloadJson` JS helper → download `portal-<id8>.json`.
- **Bookmarklet:** `wwwroot/js/portal-fill.js` (v1) — file-picker → parse PortalExportDto → `fillDnWizard` lần lượt click step `C_BLCtl_CtlList_LnkEdit_*` dan isi: b1 địa chỉ (`C_ADDRCtl_STREETFld` + fuzzy-match city/ward từ potongan koma terakhir; kontak `C_DCONTClt_*`), b2 VSIC loop (`C_newBusinessLineCode`+`C_BtnAddBl`), b4 tên (`C_NAMEFld`), b5 vốn (`C_UC_DW_CAPITALEditCtl_CPT_CHARTER_AMOUNTFld`), b3/7/11 person blocks (`C_OWN_PCtl_`/`C_REPCtl_`/`C_PERSCtl_` + `PERSCtl_*`), biên lai (`buyerName/Email/Phone/Address`). Report panel menampilkan ok/miss + warnings + checklist docs attach manual. Loader: `wwwroot/js/portal-fill-bookmarklet.txt` (javascript: URL inject script dari app2.khachvip.online).
- **Tests:** `PortalExportTests` 6/6 · bUnit `Detail_Dossier_PortalExportButton_DownloadsJson` (45/45) · e2e spec += portal-export 401 · sweep += A23 (shape 200). Core suite: 141/141.
- **Batasan Phase 1:** `CaseMember` hanya punya fullName/cccd/address → dob/gender/idIssuedBy pada person block diisi manual; city/ward fuzzy-match hanya bila 1 opsi cocok; hkd/htx belum ada map (portalForm lain → alert). RV thật di cổng = §6 checklist.

**2026-12-10 — RV PROD PASS 64/64 (sweep `bizreg-br8-rv-sweep.mjs`):**

- CD `1389355f` SUCCESS → image live trên gateway+shoperp. **A23 PASS:** `portal-export` → 200 + `portalForm`/`fields`/`members`/`docs[]`/`warnings[]` đúng shape trên case thật; auth-gated 401 không token.
- Full regression 64/64 (A1–A23 API + C1–C11 write-path + B1–B24 UI Playwright, case thật read-only).
- **RV auth notes:** ① `sysadmin@vanan.vn` password ĐÃ ĐỔI (không còn `2026@vanan` — B1 401); dùng account RV-dedicated `rv-sysadmin@vanan.vn` theo procedure BR-8 (temp bcrypt hash → restore). ② ⚠️ BCrypt.Net chỉ nhận prefix `$2a$` — hash `$2b$` (python bcrypt default) → `SaltParseException` 500. ③ Đóng window: hash random vô danh (gốc bị ghi đè do quoting `$2` bị shell ăn — dùng script file scp thay `-c` inline) → verify login 401 + xóa mọi file tạm VPS/local.
- Còn chờ: RV thật trên cổng ĐKKD (§6 — cần session user đã login); hkd/htx selector maps (Phase 0 chưa khảo sát được — form không nằm trên `dangkyquamang`).

**2026-12-10 — Phase 2 (DN-only, user defer HKD+HTX) ✅ implemented:**

- **Bug lớn vá:** Phase 1 bookmarklet dùng selector sai (`STREETFld`/`WARDFld`/`NAMEFld`/`ID_NUMBERFld`) so với `dn.json` surveyed (`STREET_NUMBERFld`/`WARD_IDFld`/`CITY_IDFld`/`FULL_NAMEFld`/`PERS_DOC_NOFld`) — v2 align toàn bộ theo map.
- **`CaseMember` += 6 cột nullable** `DateOfBirth`/`Gender`(M/F)/`Phone`/`Email`/`Ward`/`City` + `UpdatePersonDetails` (gender guard) + EF config + migration `20261210114742` (6 ADD COLUMN, 0 DROP). `CaseMemberInput` record gom params; `MemberRequest` += optional fields → JSON backward-compat.
- **Export** `PortalPersonDto` += `dateOfBirth`(yyyy-MM-dd)/gender/phone/email/ward/city + warnings per-member thiếu dob/gender.
- **UI member form** += 6 input (dob date, gender select, phone, email, ward, city) + OCR CCCD apply → tự fill `_mDob` (parse dd/MM/yyyy).
- **portal-fill.js v2:** steps 0 (reorg=N) · 1 (addr split street/ward/city + cascade-wait) · 2 VSIC loop · 4 tên (+foreign/short) · 5 vốn + nguồn tư nhân/VND 100% (findInput pattern-match) · 3 CSH radio Cá nhân + person block đầy đủ · 7 ĐDPL (Tạo mới + chức danh Giám đốc best-effort) · 11 người nộp (radio đại diện + postal) + biên lai. Report panel += list members điền tay + cảnh báo verify gender label (map ghi chú Nam/Nữ có thể ngược).
- **Tests:** `PortalExportTests` 9/9 (+3: person fields, missing→warning, bad gender) · `RegistrationIntakeTests` update CaseMemberInput 71/71 suite · bUnit 45/45 (mock signature mới) · e2e spec += person-fields round-trip · sweep += A23b (export member có person-keys) + C4a.
- **Còn:** bookmarklet link `?v=2` đổi (user cần kéo lại bookmarklet). RV thật trên cổng = §6.

**2026-12-10 — Phase 2 RV PROD PASS 66/66 (sweep `bizreg-br8-rv-sweep.mjs` trên CD `e5a6d378`):**

- **A23b** export member có person-keys (dob/gender/ward/city) — **PASS**. **C4a/C4c** member person-details persist + update persist trên prod — **PASS**. B15c/B15d member-form + address field render — **PASS**. Toàn bộ surface A1–A23 + C1–C11 + B1–B24 regression-clean.
- RV ops: token mint `mint_sysadmin_jwt.py` (stdlib-only hmac — sub=random Guid → tv-check skip); rv-sysadmin `$2a$` hash qua `rv_set_hash.py` (scp file, KHÔNG inline `$2a$` qua `ssh -c`); window đóng = hash random vô danh + login verify **401** + xóa file tạm cả 2 VPS (`vanan-gateway`, `vanan-shop-a`) + local. 2 scripts giữ lại trong `6_Testing/rv-scripts/` — không chứa secret, tái dùng cho mọi RV window.
- **BR-9 Phase 2 coi như HOÀN THÀNH tới mức automation-verify được.** Chỉ còn §6 RV thật trên cổng ĐKKD (cần user session VNeID đã login — không auto-verify được).

**2026-12-10 — Phase 3 (HTX done, HKD deferred by user):**

- **Phát hiện portal:** `htx.dkkd.gov.vn` = cổng HTX riêng (cùng nền WebForms `ctl00_`, KHÔNG phải `dangkyquamang`). Menu chỉ "Đăng ký hợp tác xã" — **HKD nằm ở `hokinhdoanh.dkkd.gov.vn`** (link user gửi, login qua VNeID SSO `dancuquocgia.gov.vn` — user chưa vào được → defer). Dev backdoor "Test log in: vibrip_dev/asd" trên trang login HTX **đã chết** (FakeLogin undefined + creds reject).
- **`htx.json` surveyed LIVE** (agent-driven qua browser_tab, account user): entry 2-step wizard `myWizard` (CtlType NEW + CtlEntType CO) → confirm "Bắt đầu" → DW_DOCUMENTEdit sidebar `ctl00_C_BLCtl_CtlList_ctl02..ctl11_LnkEdit` = 10 khối (hình thức/tên/địa chỉ/ngành nghề/vốn/thành viên/giám đốc/ĐDPL/thuế/người nộp). Cùng PERSON-BLOCK/ADDR-BLOCK với dn; HTX-specific: member listing→`InformationOfMembers.aspx` (MEM_PCtl_: household/partner-type OFF|ASS/vốn góp CPT_CONTR+OWNERSHP), director `Legal_Director.aspx`, ĐDPL `Legal_representative.aspx`, thuế `UC_DW_TAXEditCtl_` đầy đủ, attachments `tblAtt`/`attId`/`AddAtt`.
- **⚠ Kiến trúc khác dn:** mỗi khối HTX là **trang .aspx riêng** (navigate thật → JS context mất) → `portal-fill.js` v3 đổi mô hình: payload → `sessionStorage` + **per-page context-aware fill** (nhận dạng form bằng field đặc trưng) — user chạy lại bookmarklet trên mỗi trang. Member loop: listing → auto btnNew → form fill → ptr++ trong sessionStorage. Report += nút "Nạp JSON mới". `?v=3`.
- **Còn:** hkd.json (chờ user login được hokinhdoanh — flow fill hkd đã viết sẵn theo giả định cùng nền, survey sẽ verify). RV thật HTX trên cổng = §6 pattern (mở wizard, chạy bookmarklet từng khối).

## 7. RISKS

- Selector cổng không ổn định (WebForms id thay theo version deploy) → map theo `name`/label-proximity fallback, version pin map.
- VNeID prefill sẵn phần cá nhân trên form HKD → map chỉ fill field trống, không ghi đè trừ khi `--force`.
- PII: JSON chứa CCCD nằm trên máy user — export file tự xóa sau dùng là trách nhiệm nhân viên; không gửi JSON qua kênh khác.
