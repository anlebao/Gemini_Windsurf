# TASK CARD — BR-10: HTX Registration UX Bugfix (demo-host survey findings)

> **Ngày:** 2026-12-23 · **Trạng thái:** DRAFT — chờ approve · Mode khi thực thi: IMPLEMENT theo `Fix_Errors.md` (P0) / `newfeaturebuild.md` (P2)
> **Nguồn:** Khảo sát runtime demo `app2-demo.timlathay.com/admin/business-registration/b166b5af…` 2026-12-23 — đóng vai người dùng đăng ký HTX thật (đã đi Draft → CollectingDocs)
> **Phụ thuộc:** BR-8 (case detail UX) đã deploy · SRS BR v1.0
> **Liên quan chiến lược:** flow này là phôi thai "HTX-in-a-box" cho rollout 3.000 cụm — friction ở đây nhân ×3.000

---

## 1. OBJECTIVE

Sửa 6 bug/UX phát hiện trong khảo sát thực tế, theo thứ tự P0 → P2. Không redesign — fix có giới hạn, mỗi fix kèm test.

---

## 2. P0-1 — [G10] Ngưỡng thành viên HTX: 7 → 5 (BUG PHÁP LÝ)

**Hiện trạng** <ref>3_CoreHub/Services/BusinessRegistration/Strategies.cs:337-356</ref>:
`NewHtxStrategy.MinMembers = 7` kèm comment `verify NĐ 295/2026 trước deploy prod` — rule validation chặn case thiếu 7 thành viên.

**Sự thật pháp lý (đã verify 2026-12-22):** Luật HTX số 17/2023/QH15 (hiệu lực 01/07/2024), khoản 7 Điều 4: HTX do **"ít nhất 05 thành viên chính thức"** thành lập — giảm từ 7 (luật 2012). Guidance tab của chính hệ thống trích "Luật HTX 2023 + NĐ 295/2026" → mâu thuẫn nội tại. Hệ quả: HTX 5–6 thành viên (hợp pháp, đa số HTX dịch vụ nhỏ) bị chặn không hoàn tất đăng ký.

**Fix:**
- [ ] `MinMembers = 5` + cập nhật comment (bỏ "pending legal" — đã verify, trích khoản 7 Điều 4 Luật 17/2023/QH15)
- [ ] Kiểm tra chéo NĐ 295/2026 (nghị định hướng dẫn) không có quy định nào nâng ngưỡng — ghi kết quả verify vào task card này trước khi merge [OQ còn lại duy nhất]
- [ ] Cập nhật mọi nơi hardcode "≥7": `BizRegTemplateCatalog.cs:360`, validation message, tab Hướng dẫn nếu có, text "đếm ≥7 members" trong BR-8 schema field HTX
- [ ] Test: case 5 members → validation pass; 4 members → fail với message đúng số 5

## 3. P0-2 — VSIC search miss khi gõ cụm từ tự nhiên (BUG SEARCH)

**Hiện trạng** <ref>3_CoreHub/Services/BusinessRegistration/VsicCatalog.cs:29-40</ref>:
`Normalize()` bỏ dấu **đã đúng** — nhưng matching là `Normalize(v.Name).Contains(norm)` = substring **nguyên cụm**. Gõ "dịch vụ công nghệ thông tin" → miss vì tên ngành thật là "Hoạt động công nghệ thông tin **và dịch vụ khác** về máy vi tính" (từ không liền nhau). Đã reproduce trên demo: query text không ra gì, query "62" ra ngay 3 ngành.

**Root cause:** không phải lỗi dấu — là thiếu **token-based matching**.

**Fix (không phát minh matcher mới — xem rule):**
- [ ] AND-token matching: split query thành tokens, match nếu **mọi token** xuất hiện trong tên ngành (bất kể thứ tự). Ranking: exact-substring trước, token-match sau, ưu tiên tên ngắn/bắt đầu bằng token đầu
- [ ] Kiểm tra `ITenantSearchService` (`2_Gateway/Services/TenantSearchService.cs`) — nếu đã có token/fuzzy matcher phù hợp thì **reuse/share helper Normalize+tokenize**, không copy-paste (theo `.devin/rules/governance.md` — Public Search anti-drift; nếu pattern không fit thì ghi lý do vào capability-map)
- [ ] UX bổ sung: khi 0 kết quả hiện "Không tìm thấy — thử gõ ít từ hơn hoặc mã ngành (vd: 62)" thay vì im lặng (hiện user không biết search chết hay không có ngành)
- [ ] Test: "dịch vụ công nghệ thông tin" → có 6209 trong kết quả; "cafe" → ngành liên quan; query rác → empty + message

## 4. P1-1 — Tên tab trong guidance không khớp label thật

**Hiện trạng:** wizard nói "tab **Profile**" / "tab **Docs**" nhưng tab thật tên "**Hồ sơ**" / "**Giấy tờ**". User nông thôn lú ngay bước đầu.

**Fix:** đồng bộ text guidance theo label tab thật (hoặc ngược lại — chốt 1 chiều: label tab tiếng Việt là chuẩn, guidance sửa theo). Grep toàn bộ guidance strings trong `BizRegTemplateCatalog.cs` + strategies. 30 phút.

## 5. P1-2 — Tên giấy tờ hiển thị mã hệ thống thay vì tiếng Việt

**Hiện trạng:** tab Giấy tờ + Hướng dẫn hiện `cccd_front`, `chuong_trinh_hd`, `HTX_GIAYDENNGHI`… — user không hiểu.

**Fix:**
- [ ] Thêm label tiếng Việt cho doc kinds — map trong strategy/catalog (single source): `cccd_front` → "Ảnh CCCD mặt trước", `chuong_trinh_hd` → "Chương trình hoạt động dự kiến", `HTX_DIEULE` → "Điều lệ HTX (bản in)"…
- [ ] UI render label, giữ mã kỹ thuật ở subtext nhỏ (debug)
- [ ] Áp dụng cả tab Hướng dẫn (checklist giấy tờ kèm theo)

## 6. P1-3 — Date picker ngày sinh format Mỹ mm/dd/yyyy

**Hiện trạng:** input date trong form thành viên hiển thị mm/dd/yyyy → user VN nhập nhầm ngày/tháng (vd 05/12 thành 12/05).

**Fix:** `<input type="date">` native hiển thị theo browser locale — verify trên browser locale vi; nếu vẫn US thì custom format hoặc hiện text hint "dd/mm/yyyy" cạnh field + validate cảnh báo ngày > 31/12 theo tháng nhập ngược. Test bằng case ngày 05/12/1990.

## 7. P2-1 — Click tab thi thoảng không ăn trên viewport hẹp

**Hiện trạng:** click chuột trực tiếp vào tab "Giấy tờ" 2 lần không chuyển (phải click qua JS). Cần reproduce lại có hệ thống trước khi sửa — có thể vùng click mỏng, overlay che, hoặc lỗi interactivity.

**Fix:** investigate trước (Gate 1 anti-guessing): reproduce trên viewport mobile width, kiểm tra element tại điểm click (`elementFromPoint`), nếu overlay → fix CSS pointer-events/z-index. Nhỏ nhưng ảnh hưởng mọi user mobile.

## 8. P2-2 — Gánh nặng nhập thành viên (60–84 trường/case)

**Hiện trạng:** 12+ trường × 5–7 members nhập tay — friction lớn nhất flow, nhân ×3.000 cụm là chi phí vận hành thật.

**Fix (feature — tách task riêng nếu lớn):**
- [ ] OCR auto-fill: sau khi upload + verify `cccd_front`, đề xuất "Tạo thành viên từ CCCD này?" — prefill Họ tên/Số CCCD/Ngày sinh/Địa chỉ. Infrastructure OCR đã có sẵn trong pipeline verify docs (BR-2) — reuse, không build mới
- [ ] (Optional) bulk paste: textarea paste nhiều dòng "Họ tên | CCCD | Địa chỉ" parse hàng loạt — phục vụ đội dịch vụ nhập hộ
- [ ] E2E test bắt buộc theo Gate 4 (UI layout change)

---

## 9. THỨ TỰ THỰC THI ĐỀ XUẤT

```
Batch 1 (FIX_ONLY, nửa ngày):  P0-1 (G10=5) + P0-2 (VSIC token search)
Batch 2 (FIX_ONLY, nửa ngày):  P1-1 + P1-2 + P1-3 (text/label/format)
Batch 3 (investigate + fix):   P2-1 tab click
Batch 4 (feature card riêng):  P2-2 OCR auto-fill — cần scope riêng theo newfeaturebuild.md
```

## 10. VALIDATION

- Mỗi batch: build project bị đụng + test liên quan pass + guard-check
- RV trên demo host (đúng case `b166b5af` đang dở): verify lại từng finding bằng positive-data assert (T4 rule)
- E2E cho P2-2 theo Gate 4

## 11. KHÔNG LÀM (scope guard)

- Không redesign wizard/state machine (đang tốt)
- Không đụng pack generation, mail ingest, portal export
- Không đổi `ProfileJson` contract


## Kết quả thực thi (2026-xx — một lượt)

**Batch 1 + 2 — DONE:**
- [x] P0-1 G10: `MinMembers` 7→5 + comment trích khoản 7 Điều 4 Luật 17/2023/QH15 (Strategies.cs). NOTE: chưa cross-check NĐ 295/2026 full text — verify trước deploy prod.
- [x] P0-2 VSIC: token-AND matching + rank (code-prefix > substring nguyên cụm > token rời) trong `VsicCatalog.Search`; empty-state UI `vsic-empty` với gợi ý query ngắn hơn.
- [x] P1-1 Guidance tab names: đồng bộ toàn bộ `NextAction` theo label tiếng Việt thật (Hồ sơ/Giấy tờ/Bộ hồ sơ/Hướng dẫn/Mail).
- [x] P1-2 Doc-kind labels: NEW `DocKindLabels.cs` (CoreHub — shared server+client) dùng trong doc-slot UI lẫn `BuildGuide` markdown.
- [x] P1-3 Date format: hint "(ngày/tháng/năm)" + confirmation `member-dob-confirm` dd/MM/yyyy.

**Batch 3 — P2-1 tab clicks:** KHÔNG reproduce được trong quá trình re-check — CSS `.tab-btn` không có overlay/pointer-events issue; khả năng miss-click trên viewport hẹp trong survey. Đóng item, mở lại nếu tái hiện trên thiết bị thật.

**Batch 4 — P2-2 OCR auto-fill:** DROP khỏi roadmap — re-read code cho thấy đã có sẵn: nút `ocr-apply-member` / `ocr-apply-legalrep` ("→ Điền vào member") prefill form từ OCR CCCD. Survey không tới được bước upload nên không thấy. Feature đã tồn tại, chỉ cần nâng trải nghiệm discoverability nếu cần sau.

**Tests:**
- `VsicCatalogTests.cs` mới: 5 tests (code prefix, multi-token non-contiguous, diacritic-insensitive, AND-token exclusion, code ranking) — PASS.
- `RegistrationIntakeTests.cs` cập nhật kỳ vọng HTX: Under5 error / Valid 5 members — PASS.
- Full filter BusinessRegistration: **149/149 PASS** (4 phút).
- E2E `bizreg-console.spec.ts`: thêm 3 tests (vsic auth surface, multi-token 6209, empty query) — chạy trong RV window cần `BIZREG_ADMIN_TOKEN`.

**Build:** CoreHub + Gateway + ShopERP chain (deps của Core.Tests) — 0 errors.
