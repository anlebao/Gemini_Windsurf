# QC SPINE TEST WORKFLOW (QC_TEST mode)

> Executable workflow cho đợt QC end-to-end một luồng vận hành xuyên nhiều app trước pilot/launch.
> Methodology nền: `.devin/skills/qc-lead-testing/SKILL.md` — đọc trước khi chạy.
> Kích hoạt khi: user yêu cầu "QC test luồng X" / "test như QC lead" / chuẩn bị pilot một flow vừa deploy.

## MODE: QC_TEST

**Được:** đọc code/DB/logs, thao tác trên môi trường test/demo, tạo test data, viết test plan + report + patch user guide.
**Cấm:** fix code bug trong lúc test (ghi nhận → triage sau) · chạy giao dịch production không có phê duyệt ghi rõ trong plan · dùng tài khoản thật của người dùng thật · viết automation mới (chỉ ghi regression candidates).
**Ngoại lệ fix:** bug chặn toàn spine → dừng đợt test, chuyển FIX_ONLY, sau fix chạy lại từ đầu phần bị ảnh hưởng.

---

## PHASE 0 — Khung plan (trước khi test bất cứ gì)

1. Chọn đúng user guide/tài liệu mô tả flow làm **traceability baseline** — mọi test case map vào mục tài liệu.
2. Vẽ **seam map** của flow (client↔gateway↔tenant-store↔cross-store↔external). Mỗi seam gán chiến thuật verify (2-browser / DB-đọc-ngược / logs-song-song / probe).
3. Xác định payment/external integration là sandbox hay production. Production → đề xuất user phương án: (a) 1 giao dịch thật nhỏ nhất có kiểm soát / (b) dừng ở redirect / (c) giả lập webhook — **ghi quyết định vào plan kèm bảng khai báo giao dịch**.
4. Xếp hạng P0/P1/P2 cho từng test case. P0 = money + trust (sai = mất tiền/vi phạm privacy).
5. Viết **Go/No-Go criteria** — user duyệt TRƯỚC khi test.
6. Ghi tất cả thành plan file `docs/AI/plans/<flow>-qc-test-plan.md` theo cấu trúc B1→B6 (mẫu: `priority-vip-qc-test-plan.md`). User duyệt plan mới sang Phase 1.

## PHASE 1 — B1 API smoke (5-10 phút)

1. Chạy probe script curl: entry redirect, hub page, API chính positive-data, auth boundary (401 khi không token), endpoint mới deploy (expect 4xx đúng — KHÔNG phải 502).
2. **Bất kỳ probe fail → STOP toàn đợt.** Đây là lỗi deploy/config — fix hoặc báo user trước khi tốn công test tay.
3. Lưu ý bẫy probe: nhiều hệ thống có YARP fallback — 502 cho path không tồn tại là hành vi bình thường. Phải probe đúng route thật trong code, đọc route từ controller không đoán.

## PHASE 2 — B2 test data preparation

Checklist bắt buộc trước khi vào luồng (tùy flow, mẫu Priority):
- [ ] Tài khoản các vai trò: khách đã-onboard, khách chưa-có-tài-khoản, staff có-quyền, staff không-quyền, owner
- [ ] Permission flags/roles bật đúng (vd: cờ VIP staff — hệ thống hard-routing thì thiếu bước này = inbox rỗng nhìn như bug)
- [ ] Ca trực/shift đang mở nếu flow phụ thuộc
- [ ] Feature flag tenant ON
- [ ] Config giá trị tiền đúng chốt pilot (fee, giá gói)
- [ ] Vật lý: in QR mẫu, ghi NFC tag nếu có

## PHASE 3 — B3 happy path spine

1. Setup: 2 browser (2 vai trò) cạnh nhau + 2 pane logs SSH (`docker logs -f` gateway + tenant-app, grep -v SQL noise) + đồng hồ bấm cho realtime SLA.
2. Chạy từng bước theo plan, capture evidence ngay tại bước đó — không để cuối đợt.
3. Mọi bước liên quan tiền/data: **đọc ngược DB cả 2 phía** (psql PG + sqlite3 tenant) — positive-data assert.
4. Đo realtime SLA bằng timestamp logs + đồng hồ — không ước lượng cảm giác.

## PHASE 4 — B4 money path

1. Nếu production payment đã duyệt phương án (a): thực hiện đúng 1 giao dịch, ghi mã giao dịch + số tiền + account vào bảng khai báo trong plan.
2. Verify full chain: redirect checkout → webhook nhận + signature verify pass (logs) → activation server-side → trạng thái đúng qua API/DB → returnUrl về đúng đích.
3. Money math kiểm bằng DB, không bằng UI: phí/fee/commission đúng version config tại thời điểm tạo, không double-charge.

## PHASE 5 — B5 negative cases

Tối thiểu cover (chi tiết skill §4): single-use reuse · TTL expiry · toggle state giữa phiên · permission boundary deny-state · shift/time boundary · mạng yếu (throttle 3G) · open-redirect sanitize · feature flag OFF.

## PHASE 6 — B6 thiết bị thật

QR in giấy quét camera thật (iPhone + Android) · ánh sáng môi trường thật · NFC chạm khi màn hình khóa. Không substitute bằng emulator.

## PHASE 7 — Kết xuất 5 deliverable (bắt buộc đủ mới được đóng đợt)

1. Test Execution Report `docs/AI/reports/<flow>-qc-report-<date>.md` — ma trận PASS/FAIL + evidence, không dòng nào thiếu evidence
2. Bug reports — phân loại rõ: **code bug / guide bug / design friction** (skill §6)
3. Go/No-Go assessment đối chiếu criteria đã chốt Phase 0 — không xô lệch
4. Regression candidates list
5. Patch user guide ngay trong đợt — guide khớp 100% hành vi thật

## ANTI-PATTERNS (cấm trong QC_TEST)

- Tick PASS khi chưa capture evidence ("lát chụp sau" = không bao giờ chụp)
- Probe sai URL rồi kết luận bug — đọc route từ code trước khi probe
- Test lại cái test suite đã cover (P3) trong khi bỏ sót negative cases
- "Né" payment path vì sợ tốn tiền — thiết kế phương án có kiểm soát thay vì bỏ qua đúng chỗ rủi ro nhất
- Sửa code ngay khi thấy bug đầu tiên — phá hỏng tính đo lường của cả đợt
- Kết luận GO khi chưa đối chiếu criteria đã chốt
