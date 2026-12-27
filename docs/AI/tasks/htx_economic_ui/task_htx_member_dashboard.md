# TASK CARD: HTX Member Dashboard — "Tôi được gì + tôi có cơ hội gì"

> **Nguồn:** yêu cầu user 2026-12-26 — "thứ hấp dẫn của từng loại thành viên phải show ra dashboard: số tiền được chia cuối kỳ + diễn giải chi tiết số tiền đó từ đâu đến; cơ hội kinh doanh, làm việc hợp tác nội bộ (mua chung, bán gộp)"
> **Status:** 🚧 Phase 1 IMPLEMENTED (commit `c3627ef2`, 2026-12-26) — chờ RV trên demo sau deploy; Phase 2-3 chưa bắt đầu
> **Surface (chốt 2026-12-26):** toàn bộ member-facing content của card này build trên **portal `hoptacxa.timlathay.com`** (KhachLink profile `Hoptacxa`, OTP login — `HoptacxaPortal.razor` + `/coop/statement`), KHÔNG phải ShopERP. ShopERP chỉ có officer actions — xem `task_htx_member_user_accounts.md`.
> **Phụ thuộc nền tảng (không block spec, block vận hành):** owner self-service economic engine — hiện 8 màn economic engine là SystemAdmin-only (Vạn An ghi hộ); HTX thật cần officer tự vận hành trước khi dashboard có data thật để hiển thị. Task riêng.

## 1. OBJECTIVE

Nâng `/coop/statement` (hiện là báo cáo read-only) thành **member dashboard** trả lời 2 câu hỏi của thành viên:

1. **"Kỳ này tôi được chia bao nhiêu, và tại sao?"** — money story dạng thác nước (waterfall) từ thặng dư → trích quỹ → từng pool → phần của tôi, mỗi dòng có diễn giải.
2. **"Tôi có cơ hội gì trong HTX?"** — cơ hội kinh doanh nội bộ: mua chung (giá sỉ), bán gộp (giá tốt), bán qua gian hàng chung, hoa hồng CTV.

Nội dung hiển thị **phân quyền theo `MembershipType` × chức danh**, isolation chặt theo `Member.TenantId` — member chỉ thấy data HTX mình thuộc, không lộ data member khác.

## 2. HIỆN TRẠNG (đã khảo sát 2026-12-26)

**Có sẵn — data đủ cho money story, không cần backend mới:**
- `CoopDistributionRun`: `TotalDistributable`, `FundTrich`, `OtherTrich`, `Remainder`, `PatronagePool`, `CapitalPool`, `Undistributed`, `FormulaSnapshotJson`, `ResolutionId`
- `CoopDistributionDetail` (per-member): `WeightedShare`, `CapitalShare`, `PatronageAmount`, `CapitalAmount`, `WithheldAmount` (TNCN), `NetAmount`
- `/coop/statement` đã render theo type: linked non-capital không thấy điểm/pool/dự kiến (verified QC) — pattern phân quyền theo `MembershipType` đã có sẵn để mở rộng
- Multi-HTX: member picker trên statement đã chọn membership → isolation mẫu có sẵn
- `PublishFinancialsToMembers` opt-in — cờ transparency per-HTX
- Ví cộng đồng/CTV + KhachLink storefront — surface sẵn cho cơ hội
- `HtxMembershipOfficer` policy — mẫu cho officer-side actions (tạo đợt mua chung)
- Notification infra `/notifications` trên KhachLink — chỉ cần wire events

**Thiếu — gap chính:**
- Statement chỉ show **con số**, không **diễn giải**: member thấy "4,032,000đ" nhưng không biết từ đâu ra, tại sao share vốn = 0
- Không có "việc cần làm" (đóng vốn còn thiếu, đại hội, NeedInfo) — pull-only
- Không có entity/UI nào cho mua chung/bán gộp — đây là domain mới (Gate 5)
- Member không có đường đóng vốn — cam kết nhập tay, thực nộp ghi tay
- Không có nghị quyết/điều lệ/biên bản surface cho member (minh bạch chỉ là số quỹ opt-in)

## 3. THIẾT KẾ ĐỀ XUẤT — 3 phase

### PHASE 1 — Money Story + Điểm Breakdown (quick win, không entity mới)

**Block "Kỳ này bạn được chia"** trên dashboard — waterfall đọc trực tiếp run mới nhất:

```
Thặng dư 2027-Q2:                              10,000,000đ
  Trích quỹ chung Đ84 (20% — NQ-2027-002):    −2,000,000đ   [expand → link nghị quyết]
  Phần chia thành viên:                          8,000,000đ
  ├─ Pool đóng góp (70%):  5,600,000đ  → của bạn: 4,032,000đ
  │    Vì: điểm bạn 30tr / tổng HTX 41.7tr = weighted 72%
  └─ Pool vốn góp (30%):   2,400,000đ  → của bạn: 0đ
       Vì: share vốn bạn = 0% — góp thêm để nhận phần này  [link → việc cần làm: đóng vốn]
                    ─────────────────────────
  DỰ KIẾN CỦA BẠN:                              4,032,000đ
```

- Trước Paid: label "minh họa — chưa quyết toán" (banner đã có, giữ)
- Sau Paid: hiển thị số thật từ Detail + dòng "− TNCN khấu trừ: Xđ → **thực nhận Yđ**" + link phiếu chi `PC-xxxx`
- Mỗi dòng % (trích quỹ, pool split) link về config/nghị quyết gốc — member truy được nguồn

**Block "Điểm của bạn đến từ đâu"**: breakdown Xđ từ giao dịch (trọng số A%) + Yđ từ thù lao (B%) theo `FormulaSnapshotJson` + **marginal estimator**: "Giao dịch thêm ~5tr → share ~+8pt → dự kiến ~+450k/kỳ" (linear estimate, nhãn minh họa rõ — KHÔNG hứa hẹn).

**DoD Phase 1** (mọi mục phải đạt mới đóng):
- [x] `/coop/statement` render waterfall với data thật từ DB — service tests verify đúng số (Paid run + Estimated-from-resolution); **RV demo post-deploy:** member HTX-2026-0001 phải thấy 4,032,000đ
- [x] OfficialMember full waterfall; LinkedCapital thấy cả 2 pool nhưng pool đóng góp ghi "chỉ thành viên chính thức" (transparency, không số của họ); LinkedNonCapital **không render card** — bUnit BU7 + service test
- [x] TNCN + thực nhận đúng `WithheldAmount`/`NetAmount` từ Detail sau Paid — service test assert 3,632,000 net
- [x] Menu: Profile → "Hợp tác xã của tôi" → "Quyền lợi" → `/coop/statement` (nav sẵn có, không hỏng — BU4)
- [x] Multi-HTX: picker sẵn có + isolation test `MoneyStory_Isolation_HtxBRunNotVisibleToHtxAMember`
- [x] bUnit render official waterfall + linked hidden; **gap nhỏ:** chưa có bUnit riêng LinkedCapital + empty-state (service test `MoneyStory_NoRunNoResolution_Null` cover logic)

### PHASE 2 — Việc cần làm (Action Center) + Notifications

Block "Việc cần làm của bạn" — feed hành động tổng hợp:

| Loại action | Trigger | Hành động |
|---|---|---|
| Đóng vốn còn thiếu | `CapitalContributionAmount > đã góp` | Nút → QR/VietQR thanh toán → đối soát vào sổ vốn (tái dùng payment infra) |
| Đại hội sắp tới | officer tạo sự kiện | Xác nhận tham dự/ủy quyền |
| Hồ sơ NeedInfo | application status | Link → `/membership/my` bổ sung |
| Nghị quyết mới được duyệt | resolution approved | Xem nội dung + xác nhận đã đọc (ack log — audit GOV) |
| Đợt mua chung sắp chốt | GroupOffer gần deadline | Link → đăng ký (Phase 3) |

Wire notification: resolution approved / run Paid / NeedInfo → push `/notifications` của member.

**DoD Phase 2:**
- [ ] Block việc-cần-làm render khi có action pending; ẩn hoàn toàn khi không có (không box rỗng)
- [ ] Action "đóng vốn" → QR thanh toán → sau thanh toán entry xuất hiện sổ vốn (đọc ngược DB verify) → action biến mất
- [ ] Notification đến đúng member của đúng HTX (notification có TenantId scope — không leak cross-HTX)
- [ ] Officer tạo sự kiện đại hội → member thấy + ack persist
- [ ] Tests: action feed logic per-type + notification scoping

### PHASE 3 — Cơ hội kinh doanh (Gate 5 — domain mới)

**Domain mới (2 entities, Single-Identity Pattern):**

```
GroupOffer                          GroupOfferCommitment
├── TenantId (HTX)                  ├── OfferId (FK)
├── Kind: GroupBuy | GroupSell      ├── MemberId (FK)
├── Title, ItemDescription          ├── Quantity, Unit
├── UnitPriceEstimate               ├── CommittedAt
├── Moq (đủ số lượng chốt)          ├── Status: Registered|Confirmed|Cancelled
├── Deadline, Status                └── Note
└── CreatedByOfficerId
```

**UI:**
- Member dashboard — card "Cơ hội kinh doanh": list đợt đang mở của HTX + số đã đăng ký vs MOQ + thanh tiến độ + nút Đăng ký/Hủy (trước deadline)
- Officer — màn tạo/quản lý đợt (tạm dùng SystemAdmin surface như economic engine, hoặc owner surface nếu self-service đã xong)

**Per-type rendering của toàn dashboard (ma trận chốt):**

| Block | OfficialMember | LinkedCapital | LinkedNonCapital |
|---|---|---|---|
| Money story waterfall | ✅ full | chỉ pool vốn (lãi vốn góp) | ❌ |
| Điểm + simulator | ✅ | theo pool được vào | ❌ |
| Cơ hội kinh doanh | ✅ | ✅ | ✅ — điểm hút chính của họ |
| Việc cần làm | ✅ | ✅ | ✅ |
| Card nâng cấp thành viên | — | (nếu đủ điều kiện lên chính thức) | ✅ "Góp vốn → được chia cuối kỳ" |
| Điều lệ/biên bản/nghị quyết | ✅ | ✅ | ✅ |

**DoD Phase 3:**
- [ ] `GroupOffer`/`GroupOfferCommitment` entity + EF config + migration + tenant filter (Gate 5 checklist đủ: constructor sync Id, Ignore VO, không query bằng VO)
- [ ] Member đăng ký đợt → commitment persist (đọc ngược DB); hủy trước deadline được; sau deadline nút disable
- [ ] Progress "36/50 bao" cập nhật realtime sau đăng ký
- [ ] Officer không HTX nào khác tạo được đợt cho HTX mình (tenant claim enforce — test cross-tenant negative)
- [ ] Member HTX A không thấy/đăng ký được đợt của HTX B (isolation negative test)
- [ ] Menu: mục "Cơ hội HTX" reachable từ UI — module card trong `HoptacxaPortal.razor` + nav flag riêng kiểu `ShowGroupOffers` trong preset `Hoptacxa` (`KhachLinkInstances.razor` — KHÔNG bật ShowCart/Orders)

## 4. OPEN QUESTIONS (cần quyết trước IMPLEMENT)

1. **Marginal estimator** có được phép không? Rủi ro: member hiểu nhầm là cam kết. Khuyến nghị: có, nhưng nhãn "ước tính tuyến tính — không phải cam kết" bắt buộc
2. **LinkedCapital money story** — hiển thị "lãi vốn góp" riêng hay gộp waterfall? Pháp lý: lãi vốn góp ≠ chia thặng dư — khuyến nghị block riêng "Sinh lời từ vốn góp"
3. **Đóng vốn QR** có cần đối soát tự động (webhook) hay officer xác nhận tay là đủ pilot? (Khuyến nghị: tay trước — đã có sổ vốn ghi tay)
4. **GroupOffer matching**: phase 1 chỉ đăng ký + officer đối chiếu tay ngoài hệ thống? (Khuyến nghị: có — order/payment tích hợp là phase sau)
5. Đại hội online/voting có trong scope không? (Khuyến nghị: KHÔNG — chỉ publish + ack; biểu quyết điện tử là task riêng lớn)

## 5. ACCEPTANCE TỔNG (DoD cuối — end user dùng được)

- [ ] Member 3 loại login KhachLink → vào dashboard từ **menu rõ ràng** (không phải gõ URL) → thấy đúng ma trận content loại mình
- [ ] Money story hiển thị số khớp `CoopDistributionDetail` trong DB (positive-data assert, không chỉ "có render")
- [ ] Linked member KHÔNG thấy bất kỳ số liệu pool nào (negative assert — quét DOM)
- [ ] Member HTX A login → không bằng cách nào thấy được data/đợt của HTX B (isolation negative)
- [ ] Empty states thân thiện: chưa có run → "HTX chưa quyết toán kỳ nào"; không membership → redirect `/membership/register`
- [ ] Tests cùng commit (T1): service projection per-type + waterfall math + isolation + bUnit render
- [ ] User guide patch: mục 4.x cập nhật dashboard mới + ảnh chụp layout thật
- [ ] RV sau deploy: 3 accounts 3 loại trên demo, walk qua từng block có evidence

## 6. NOTES

- **Ưu tiên build:** Phase 1 trước — nhỏ nhất, giá trị lớn nhất, zero domain change (read model projection). Phase 3 mới đụng Gate 5
- **Liên quan:** `STRATEGY.md` cùng folder (economic UI) · SRS Membership §19-22 · Đ86.3a (linked không chia thặng dư) · GOV-03 (publish opt-in)
- **Anti-pattern tránh:** đừng copy-paste số từ run vào DTO "bóc tách" mất nguồn — waterfall phải truy về run/resolution gốc để member audit được
- **Phần KHÔNG thuộc task này:** owner self-service economic engine (task riêng — prerequisite vận hành), biểu quyết điện tử, exit/withdrawal lifecycle, KSV audit view
