# GCP → VPS Việt Nam — Full Production Migration Runbook

> **Phiên bản:** v0.2 DRAFT (2026-12-08) · **Trạng thái:** DRAFT — chưa thực thi, chờ PO sign-off **D-MIG-0**
> **Audience:** **Phần A cho mọi người** (kể cả không chuyên kỹ thuật) · **Phần B cho kỹ thuật** thực thi
> **Policy:** LOCAL-ONLY (Doc Commit Policy 2026-12-01 — commit local, không push)
> **Nguồn truth:** `docs/AI/tasks/hybrid_cloud_audit/` (Phase 0 audit + ADR + MIGRATION_ROADMAP + DEPENDENCY_MAP + GCP_INFRASTRUCTURE_AUDIT) · `docs/AI/tasks/accounting_isolation/task_t3_accounting_db_split.md` (cutover pattern đã proven 2026-12-02) · `.devin/rules/cd-deployment.md` · `docs/operations/Multi_VPS_Deployment_Guide.md`

---

# PHẦN A — DÀNH CHO NGƯỜI KHÔNG CHUYÊN KỸ THUẬT

> *Đọc phần này để hiểu chuyện gì đang xảy ra, tại sao, và anh/chị cần làm gì. Không cần biết code.*

## A.1 Tài liệu này nói về chuyện gì?

**Nói đơn giản: chúng ta đang chuyển "nhà" cho hệ thống Vạn An.**

Hiện nay toàn bộ phần mềm (website, đặt hàng, kế toán, điểm thưởng, gọi điện…) chạy trên **9 chiếc máy tính thuê của Google đặt ở Singapore**. Tài liệu này là **kế hoạch dọn nhà**: chuyển toàn bộ sang **máy tính thuê tại Việt Nam**, từng bước một, có kế hoạch quay lại nếu hỏng.

Giống như chuyển một công ty sang văn phòng mới: không thể dọn một lèo — phải chuyển từng phòng ban, kiểm tra phòng này xong mới chuyển phòng kia, và giữ hợp đồng nhà cũ thêm một thời gian phòng khi cần quay lại.

## A.2 Tại sao phải chuyển?

| Lý do | Nói đơn giản |
|---|---|
| **Luật dữ liệu** | Sổ kế toán, hóa đơn điện tử, thông tin khách hàng nên đặt trong nước Việt Nam theo quy định — để Singapore về lâu dài có rủi ro pháp lý. |
| **Tiền thuê rẻ hơn** | Thuê Google ~$150–170/tháng (~45–50 triệu/năm). Thuê tương đương trong nước ước ~15–35 triệu/năm → **tiết kiệm khoảng 30–50%**. |
| **Nhanh hơn cho khách VN** | Khách ở Việt Nam tải web từ máy trong nước nhanh hơn từ Singapore (ít nhảy mạng quốc tế). |

**Quan trọng — cần anh/chị quyết định trước:** tài liệu thiết kế trước đó (bản đánh giá kiến trúc 2026-12-04) đề xuất *giữ* hệ thống trên Google và chỉ thêm máy backup ở nhà. Kế hoạch này là hướng **chuyển hẳn** — chỉ làm khi anh/chị ký quyết định chuyển (trong tài liệu gọi là **D-MIG-0**).

## A.3 Chuyển như thế nào — hình dung bằng ví dụ

**Nguyên tắc: chuyển từng phòng một, KHÔNG dọn cả nhà một lèo.**

| Bước (gọi là "wave") | Chuyển phòng nào | Tương đương ví dụ |
|---|---|---|
| W0 | Chuẩn bị văn phòng mới | Thuê 9 phòng mới, lắp điện nước, khóa cửa, đường nội bộ |
| W1 | Phòng website tĩnh + sổ log | Chuyển phòng tiếp tân — ít rủi ro nhất |
| W2 | Phòng gọi điện video + livestream | Chuyển phòng họp — kỹ thuật nhưng không chứa sổ sách |
| W3 | Phòng thu phí + AI + tin cậy | Chuyển phòng kế toán phụ — lỗi thì hệ thống chính vẫn chạy |
| W4 | **Sổ kế toán** | Chuyển két sắt sổ sách — đã làm qua 1 lần 2026-12-02 |
| W5 | Phòng bán hàng (POS) | Chuyển quầy thu ngân + **chìa khóa két** (rất quan trọng) |
| W6 | **Phòng tổng + đổi danh bạ** | Chuyển phòng giám đốc + đổi địa chỉ trên danh thiếp — **đóng cửa ~15–30 phút** |
| W7 | Nhìn 2 tuần rồi trả nhà cũ | Giữ nhà cũ 14 ngày phòng hỏng, rồi trả chìa |

**Vì sao thứ tự này:** phòng ít quan trọng chuyển trước — lỡ hỏng thì thiệt hại nhỏ và quay lại dễ. Phòng quan trọng nhất (sổ sách tổng, địa chỉ công ty) chuyển cuối cùng khi mọi thứ đã vững.

## A.4 Mất bao lâu? Web có bị tắt không?

- **Chuẩn bị:** ~1 tuần (chọn nhà cung cấp, kiểm tra, sao lưu).
- **Chuyển:** vài ngày rải rác — mỗi "phòng" ~30–60 phút làm việc, hầu như **khách không cảm nhận gì**.
- **Lần duy nhất khách thấy gián đoạn:** bước W6 — **khoảng 10–30 phút** web không đặt được đơn mới, đề xuất làm **sáng sớm Chủ nhật** (giờ vắng khách nhất, trùng giờ sao lưu định kỳ 4h sáng).
- **Theo dõi sau chuyển:** 14 ngày — trong thời gian này nhà cũ vẫn giữ, quay lại bất cứ lúc nào.

## A.5 Cái gì có thể sai & tấm lưới an toàn

| Rủi ro | Tấm lưới |
|---|---|
| Chuyển xong phát hiện hỏng | **Nhà cũ giữ 14 ngày** (tắt chứ không xóa) — quay lại chỉ cần đổi lại danh bạ, mất vài phút. |
| Sổ sách chép sai/mất | Kiểm **đếm từng dòng** sau khi chép, chưa khớp thì không chuyển; sổ kế toán có quy tắc "không được nhảy số" (pháp luật TT152) → kiểm riêng. |
| Chìa khóa két mất (khóa bảo mật của khách) | Copy **nguyên vẹn từng file** — nếu mất, toàn bộ khách phải đăng nhập lại; kiểm tra kỹ trước khi dọn nhà cũ. |
| Nhà cung cấp VN kém chất lượng | Thuê thử/benchmark trước khi ký; giữ nhà cũ trong giai đoạn thử; chọn nhà cung cấp có cam kết SLA + hỗ trợ trực. |
| Hai nơi cùng ghi sổ (loạn dữ liệu) | Quy tắc cứng: **chỉ 1 nơi được ghi tại 1 thời điểm** — đóng nơi ghi cũ trước khi mở nơi mới. |
| Email/SMS/hóa đơn đối tác chặn IP mới | Đăng ký IP mới với đối tác (Brevo, đơn vị hóa đơn…) **trước** khi chuyển — bài học từ sự cố 2026-11-26. |

## A.6 Ai làm gì? (phân vai)

| Người | Việc |
|---|---|
| **Anh/chị (PO/owner)** | ① Ký quyết định chuyển (D-MIG-0) · ② Chọn + ký hợp đồng nhà cung cấp VPS VN · ③ Cho quyền sửa danh bạ web (DNS) · ④ Duyệt khung giờ đóng cửa ~30 phút · ⑤ Thanh toán hóa đơn 2 bên trong tháng chuyển (trùng tiền thuê ngắn hạn). |
| **Người kỹ thuật** | Toàn bộ Phần B: dựng máy mới, chép dữ liệu, đổi từng wave, kiểm tra, rollback nếu cần. |
| **Nhân viên bán hàng** | Không cần làm gì — nếu có đóng cửa 30 phút sẽ được báo trước. |

## A.7 Từ điển thuật ngữ (đọc khi gặp từ lạ)

| Thuật ngữ | Nghĩa đơn giản |
|---|---|
| **VPS** | Máy tính thuê ở xa, chạy 24/7 trong trung tâm dữ liệu. Hệ thống chạy trên 9 VPS. |
| **GCP** | "Google Cloud" — máy thuê của Google (hiện tại, ở Singapore). |
| **VPS VN** | Máy thuê của nhà cung cấp trong nước (đích đến). |
| **Domain / DNS** | Tên web (timlathay.com…) + "danh bạ điện thoại" của internet — đổi DNS = đổi địa chỉ nhà trong danh bạ. |
| **Database (DB)** | Sổ sách điện tử — nơi lưu đơn hàng, khách, kế toán. |
| **Backup** | Bản chụp sổ sách đề phòng mất — hệ thống đã tự sao lưu hàng ngày. |
| **Freeze (đóng băng)** | Tạm ngừng ghi sổ ~phút để chép sổ sang nơi mới mà không sót dòng nào. |
| **Rollback** | Nút "quay lại nhà cũ" — đổi danh bạ về địa chỉ cũ, mất vài phút. |
| **WireGuard (WG)** | "Đường hầm kín" giữa các máy — tin nhắn nội bộ đi trong ống mã hóa, không lộ ra internet. |
| **Secrets** | Mật khẩu/chìa khóa hệ thống — **tuyệt đối không ghi vào tài liệu hay chat**. |
| **Docker/compose** | Cách đóng gói phần mềm thành "thùng" — dọn nhà = mang thùng sang chạy lại. |
| **Health check** | "Nghe nhịp tim" — kiểm tra từng phòng còn sống sau khi chuyển. |
| **GHCR** | Kho chứa "thùng phần mềm" (vẫn ở GitHub, không chuyển). |

## A.8 Câu hỏi thường gặp (FAQ)

**Q: Có mất dữ liệu không?**
A: Theo thiết kế là không. Sổ sách được chép trước, đếm lại từng bảng khớp mới chuyển. Nhà cũ giữ 14 ngày phòng hỏng. Rủi ro còn lại nằm ở cấu hình/mật khẩu — vì vậy có checklist riêng (§4.5).

**Q: Khách hàng có nhận ra không?**
A: Hầu như không — chỉ 10–30 phút đóng ở bước cuối (làm sáng sớm CN). Nếu lâu hơn dự kiến sẽ thông báo trước.

**Q: Tốn bao nhiêu tiền ngoài tiền thuê hiện tại?**
A: Tiền thuê trùng 2 bên trong ~1 tháng chuyển + giờ công kỹ thuật. Sau đó tiết kiệm ~30–50% hàng tháng.

**Q: Có quay lại Google được không?**
A: Có — trong 14 ngày đầu chỉ cần đổi danh bạ DNS. Sau khi đã trả hẳn nhà cũ thì phải thuê lại từ đầu (vẫn được, mất ~vài giờ).

**Q: Chuyện gì KHÔNG đổi?**
A: Tên web, giao diện, tính năng, mã nguồn, tài khoản GitHub, ảnh sản phẩm trên R2, email Brevo, thanh toán VietQR — chỉ đổi "nhà" chứa.

**Q: Tại sao không để nguyên trên Google?**
A: Được — đó là phương án bản đánh giá kiến trúc đề xuất (Option B). Chuyển VN chỉ đáng khi ưu tiên luật dữ liệu trong nước + tiết kiệm. Đây là quyết định kinh doanh, không phải nhu cầu kỹ thuật cấp bách.

---
---

# PHẦN B — THỰC THI KỸ THUẬT

> *Phần này cho ops/deploy engineer. Mục §1–§12 tương ứng các bước thực thi.*

## 1. Bối cảnh & quyết định cần có

**Tại sao migrate GCP → VPS Việt Nam:**
- **Data residency (cell doc §16.7):** sổ kế toán/HĐĐT/PII ưu tiên đặt trong nước. Full migration giải quyết triệt để thay vì chỉ accounting (Phase 4 roadmap).
- **Cost:** GCP danh nghĩa ~$150–170/tháng (~45–50tr VND/năm, chưa verify billing); fleet VN tương đương ước ~15–35tr/năm.
- **Latency:** user VN → DC trong nước thay vì Singapore.

**⚠️ Lưu ý integrity:** ADR hybrid cloud (2026-12-04) khuyến nghị **Option B — GCP giữ prod**, Private Cloud chỉ làm backup/DR/dev. Runbook này cover kịch bản **full-move sang VPS VN** khi PO quyết residency/cost override ADR. **Gate D-MIG-0 (PO sign-off bắt buộc)** trước khi chạy Phase 0.

**NON-goals:**
- KHÔNG đổi application code, schema, domain names, TLS SANs.
- KHÔNG đổi external services: GitHub/GHCR, Cloudflare R2, Brevo, Tingee, e-invoice providers, Gemini API, Google OAuth, GCS backup bucket (`gs://vanan-prod-acc-backups`).
- KHÔNG bỏ Private Cloud track — backup/DR role vẫn độc lập (MIGRATION_ROADMAP P1–P3).

**Chiến lược chọn:** **wave-by-wave qua site-bridge WireGuard** (KHÔNG big-bang). Lý do: dữ liệu nhỏ (PG 24MB, metering 1.5MB, shop SQLite ~4MB), rủi ro thật nằm ở config/secrets/DNS — wave nhỏ cho rollback từng bước, write-freeze chỉ ở wave gateway.

---

## 2. Inventory nguồn → đích

Nguồn: GCP project `vanan-prod`, region `asia-southeast1` (VERIFIED 2026-12-04 audit; + post-audit additions marked ⚠).

| # | GCP instance | Zone | Size | Ext IP | Role | Stateful data | Wave |
|---|---|---|---|---|---|---|---|
| 1 | vanan-gateway | a | e2-custom-2048 | 136.85.94.119 (static) | nginx ingress + Gateway + PG VanAnCoreHub + NATS + Redis + crawler | `postgres_data` (PG 24MB) · `nats_data` · `gateway_keys` · certbot vol | **W6** |
| 2 | vanan-shop-a | b | e2-micro | 34.177.89.248 (static) | ShopERP :80 (Blazor Server) | `shoperp_data` → `/app/keys` (SQLite + **DP keys**) | **W5** |
| 3 | vanan-metering | b | e2-small | 34.21.219.211 (eph) | metering :5050 | `metering-data` (metering.db ledger) | **W3** |
| 4 | vanan-ai | b | e2-small | 34.21.228.114 (eph) | tenantai :5060 + pgvector pg16 | tenantai PG vol | **W3** |
| 5 | vanan-voice | b | e2-small | 34.87.116.62 (eph) | voice :5070 + coturn TURN | voice SQLite vol | **W2** |
| 6 | vanan-atrs | b | e2-small | 34.126.90.228 (eph) | atrs :5080 + postgres:16 | `atrs_pgdata` | **W3** |
| 7 | vanan-live | b | e2-small | 34.142.181.60 (eph) | mediamtx :1935 + nginx HLS :443 | mediamtx recordings (verify) | **W2** |
| 8 | vanan-khachlink | c | e2-small | 136.85.111.51 (static) | nginx static PWA + Directory SSR + Seq :5341 | `seq_data` · certbot vol | **W1** |
| 9 | vanan-accounting | a | e2-small | — (IAP only) | accounting PG (`vanan-accounting-postgres`) | accounting PG vol | **W4** |
| 10 | vanan-wg-hub ⚠ | ? | e2-micro | ? | edge-cell WireGuard hub (post-audit 2026-12-05+) | WG config | W0/verify |
| ~~11~~ | ~~vanan-khachlink-20260815~~ | — | TERMINATED | — | đã xóa 12-05 | — | skip |

**Sizing đích VN (khuyến nghị tối thiểu):**
| VN VPS | Spec đề xuất | Disk | Lý do |
|---|---|---|---|
| vn-gateway | 2vCPU/4GB | 40GB | nginx+PG+NATS+Redis+gateway; disk hiện 30GB |
| vn-shop-a | 2vCPU/4GB | 30GB | compose limit 1536m — e2-micro 1GB đã quá mỏng |
| vn-khachlink | 2vCPU/2GB | 20GB | static+SSR+Seq |
| vn-metering/ai/atrs | 2vCPU/2GB | 20GB | per-service compose |
| vn-voice | 2vCPU/2GB | 20GB | +coturn UDP range |
| vn-live | 2vCPU/2GB | 30GB | mediamtx recordings |
| vn-accounting | 2vCPU/2GB | 30GB | PG dedicated |

---

## 3. Kiến trúc mạng đích

### 3.1 VPC thay thế — 2 option

| | Option A — Private LAN provider | Option B — WireGuard overlay (KHUYẾN NGHỊ) |
|---|---|---|
| Mô hình | VLAN nội bộ của provider (1 DC) | WG mesh `10.200.0.0/24` giữa mọi VN VPS |
| Internal `*_REMOTE_HOST` | IP LAN provider | IP WG `10.200.0.x` — stable, provider-agnostic |
| GCP↔VN bridge trong migration | Không có → phải big-bang hoặc public IP | Site-bridge: `vn-gateway` ↔ `vanan-gateway` qua WG → wave-by-wave được |
| Future | Kẹt 1 provider/DC | multi-DC/multi-provider được; tái dùng know-how edge-cell WG (subnet riêng `10.99.0.0/24` — KHÔNG gộp) |

**Quyết định:** **Option B** — WG `10.200.0.0/24`, hub = `vn-gateway` (`10.200.0.1`), mỗi VPS 1 peer `10.200.0.x`. Trong migration window, thêm peer `vanan-gateway` GCP (`10.200.0.254`) làm site-bridge; gỡ sau W7.

### 3.2 SSH model (GCP IAP → không còn)

- SSH key riêng cho ops + GH Actions deploy key (no passphrase, pattern hiện tại).
- ufw: `22/tcp` chỉ từ admin-IP whitelist + `10.200.0.0/24` (WG admin path).
- Không tạo rule SSH `0.0.0.0/0` — tương đương `default-allow-ssh` đã disable trên GCP 2026-12-05.

### 3.3 Static IP — bắt buộc toàn fleet

GCP hiện chỉ 3 static + 6 ephemeral (DNS rủi ro R10). Ở VN provider: **yêu cầu static IPv4 cho mọi VPS** — nhiều provider VN cấp IP tĩnh mặc định, verify khi chọn provider.

### 3.4 Firewall matrix đích (ufw per-host — map từ GCP rules)

| VN host | Inbound allow |
|---|---|
| vn-gateway | `22` admin/WG · `80,443/tcp` any · `5432` chỉ `10.200.0.0/24` · `4222` chỉ vn-shop-* · `6379` chỉ vn-shop-* |
| vn-accounting | `22` admin/WG · `5432` chỉ vn-gateway + vn-shop-a |
| vn-shop-a | `22` admin/WG · `80` chỉ vn-gateway |
| vn-metering | `22` admin/WG · `5050` chỉ fleet `10.200.0.0/24` |
| vn-ai | `22` admin/WG · `5060` chỉ fleet |
| vn-voice | `22` admin/WG · `5070/tcp` any · `3478,5349` any · `udp 49152-65535` any (WebRTC) |
| vn-atrs | `22` admin/WG · `5080/tcp` any (khớp GCP `allow-atrs-5080` — vẫn cần review OQ) |
| vn-live | `22` admin/WG · `1935` any · `80,443` any |
| vn-khachlink | `22` admin/WG · `80` chỉ vn-gateway · `5341` chỉ fleet (Seq ingest) |

### 3.5 DNS surface (verify inventory ở pre-flight)

| Domain | Hiện trỏ | Đích sau migrate |
|---|---|---|
| `*.khachvip.online` (api2/app2/www2/diemthuong2/metering/voice/directory/api-labcell + wildcard tenants) | gateway 136.85.94.119 | **vn-gateway ext IP** |
| `timlathay.com` + `*.timlathay.com` (commienphi, hoptacxa, vanan, shopai) | gateway nginx | **vn-gateway ext IP** |
| `live.timlathay.com` | vanan-live 34.142.181.60 | **vn-live ext IP** |
| `api.khachvip.online` | Oracle cũ 161.118.212.110 — DEAD | **không đụng** (đã dead, giữ nguyên) |

> Gateway nginx là ingress duy nhất cho khachvip.online + timlathay.com (template `nginx/templates/vanan.multivps.conf.template`) — chỉ `live.timlathay.com` tách ra vanan-live. Nếu DNS thực tế khác (wildcard vs explicit A), ghi nhận ở pre-flight §4.3.

---

## 4. Phase -1 — PRE-FLIGHT (P0 gate, ~1 tuần trước)

**Tất cả phải ✅ trước khi provision VN VPS.**

### 4.1 Provider selection checklist
- [ ] Static IPv4 per VPS · private IP optional (dùng WG) · console/KVM access · snapshot feature
- [ ] ufw/security-group đủ granularity (per-port + per-source-CIDR)
- [ ] Bandwidth/egress pricing rõ (voice/WebRTC + livestream HLS = egress-heavy)
- [ ] Support VN + invoice VAT (hạch toán chi phí HKD)
- [ ] Benchmark nhỏ: 1 VPS 2GB chạy `wrk`/`k6` probe + disk fio trước khi cam kết fleet

### 4.2 Inventory refresh (audit đã 4 ngày cũ — fleet có thể đổi)
```bash
gcloud compute instances list --project vanan-prod \
  --format="table(name,zone,machineType,status,EXTERNAL_IP,INTERNAL_IP)"
gcloud compute disks list --project vanan-prod
gcloud compute firewall-rules list --project vanan-prod
```
- [ ] ⚠ Re-check `vanan-wg-hub` (edge-cell WG hub, tạo ~12-05 — nằm ngoài audit 12-04) + cell-lab stack `/opt/vanan/edge-lab/` trên host nào → quyết migrate hay giữ GCP.
- [ ] Billing export GCP lấy số thật (OQ từ audit) — baseline so cost sau migrate.

### 4.3 DNS access + record inventory
- [ ] Xác định DNS zone manager của `khachvip.online` + `timlathay.com` (registrar/Cloudflare?) — phải có quyền sửa A records.
- [ ] Liệt kê A records thật (wildcard hay từng subdomain explicit).
- [ ] **Hạ TTL về 300s T-24h** trước wave W6.

### 4.4 External allowlist check (bắt từ incident 2026-11-26)
- [ ] **Brevo IP whitelist:** hiện whitelist `136.85.94.119` + `34.177.89.248` → phải thêm IP mới vn-gateway + vn-shop-a **trước** wave tương ứng (không thêm = mọi email OTP 401).
- [ ] Tingee VietQR webhook — check có IP-whitelist không (OQ).
- [ ] E-invoice providers — check IP-whitelist (OQ).
- [ ] Google OAuth — no IP dependency ✓.

### 4.5 Backup & secrets bundle
- [ ] `vps-backup.sh` chạy OK trên 4 host (cron 04:00) — verify `/backup` có dump mới nhất.
- [ ] `acc_backup.sh` → GCS chạy OK (log BACKUP-OK).
- [ ] Snapshot thủ công 9 disk ngay trước khi bắt đầu (ngoài daily schedule).
- [ ] **Export `.env.*` bundles** từ mọi VPS về local vault (KHÔNG commit, KHÔNG paste vào chat): `/opt/vanan/.env.gateway`, `.env.shoperp`, `.env.metering`, `.env.tenantai`, `.env.voice`, `.env.livestream`, `.env.khachlink`, atrs env, accounting env.
- [ ] `/opt/vanan/backup-sa-key.json` (GCS SA key, chmod600) — copy sang vn-accounting để `acc_backup.sh` tiếp tục chạy.
- [ ] Restore drill ít nhất 1 lần trên PG dump (chưa từng có evidence — R5).

### 4.6 GO/NO-GO
- [ ] Maintenance window duyệt: **W6 gateway** cần write-freeze ~10–30 phút, đề xuất 04:00–05:00 ICT CN (khớp giờ backup cron).
- [ ] Comms: maintenance notice cho tenants nếu freeze >15 phút.
- [ ] PO sign-off **D-MIG-0** + rollback owner assigned.

---

## 5. Wave plan

| Wave | Đối tượng | Data | Freeze | Verify | Rollback |
|---|---|---|---|---|---|
| **W0** | Provision fleet + WG mesh + hardening + backup path | — | — | WG ping mesh, ufw matrix, GHCR pull OK | Xóa VPS |
| **W1** | khachlink (PWA+Directory+Seq) | seq_data + certbot vol | 0 | site 200 + Seq ingest log | repoint env về GCP |
| **W2** | live + voice | mediamtx cfg + voice SQLite | <5ph each | HLS 200 + voice /v1/health + TURN creds | env revert |
| **W3** | metering + tenantai + atrs | metering.db + pgvector dump + atrs_pgdata | <5ph each | /v1/health ×3 + ledger count | env revert |
| **W4** | accounting PG | pg_dump ~2 DB | <5ph | counts + `ACCOUNTING TARGET` log | env revert (chưa write mới) |
| **W5** | shop-a (ShopERP) | `/app/keys` vol (SQLite + **DP keys**) | ~5ph | health + NATS resubscribe + order visible | env revert |
| **W6** | gateway (PG+NATS+Redis+nginx+crawler) + **DNS flip** | postgres_data + nats_data + certbot | **10–30ph write-freeze** | full RV sweep §11 | DNS revert + unfreeze GCP |
| **W7** | soak 14d → decommission GCP | — | — | cost + stability report | — |

**Nguyên tắc ordering:** stateless/low blast-radius trước → internal fail-open services → stateful DBs → source-of-truth (gateway PG) + DNS cuối cùng. Mỗi wave độc lập rollback trong khi GCP vẫn chạy.

---

## 6. Wave procedures

### W0 — Provision + network foundation

1. Tạo 9 VPS theo sizing §2. OS: **Debian 12 / Ubuntu 22.04** (khớp GCP).
2. Mỗi VPS: `apt update && apt install -y docker.io docker-compose-v2 sqlite3 ufw wireguard curl` (sqlite3 cần cho vps-backup.sh trên metering).
3. Deploy user: `vanan-deploy` (wheel/sudo, docker group) + `cdatrs` cho atrs; `/opt/vanan` + `/opt/<svc>` ownership đúng (cd-deployment §4).
4. **WireGuard:** hub `vn-gateway` `10.200.0.1:51820/udp`; peers `10.200.0.2..10` theo thứ tự inventory. Site-bridge: thêm `[Peer]` `vanan-gateway` GCP = `10.200.0.254` (WG server cài tạm trên GCP gateway — lightweight, không build). Subnet `10.200.0.0/24` — KHÔNG trùng `10.99.0.0/24` (edge-cell) hay `10.148.0.0/20` (GCP VPC).
5. ufw matrix §3.4 apply + `ufw enable` (đặt SSH rule TRƯỚC khi enable — lockout risk).
6. GHCR auth trên mọi VPS: `docker login ghcr.io` (read:packages) — pull test `ghcr.io/anlebao/vanan-gateway:latest`.
7. Copy compose files + env bundles: `scp /opt/vanan/*` + `.env.*` → đổi IP references (`10.148.0.x` → `10.200.0.x`) theo mapping §3.1.
8. Deploy `vps-backup.sh` → `/usr/local/bin/` + root cron `0 4 * * *` trên vn-gateway/vn-accounting/vn-shop-a/vn-metering.
9. **Gate W0:** `ping 10.200.0.x` mesh đủ 2 chiều · `nc -zv` matrix port OK · `docker compose pull` OK trên ≥1 VPS.

### W1 — vn-khachlink

1. `docker compose -f docker-compose.khachlink.yml` trên vn-khachlink (env `.env.khachlink` đã đổi `KHACHLINK_REMOTE_HOST`→`10.200.0.8`).
2. Copy volumes: `seq_data` (optional — logs), certbot vol (`certbot_conf` — copy để khỏi re-issue, cert vẫn valid vì domain-bound).
3. Repoint: trên **gateway GCP**, sửa `.env.gateway` `KHACHLINK_REMOTE_HOST=10.200.0.8` → `docker compose up -d nginx` reload. Traffic: api2→gateway GCP→WG→vn-khachlink.
4. Seq: apps log đến `KHACHLINK_REMOTE_HOST:5341` — đã tự đổi theo env trên.
5. **Verify:** `curl -I https://diemthuong2.khachvip.online` 200 · `curl https://api2.khachvip.online/health` · Seq :5341 nhận logs từ GCP fleet (check Seq UI events).
6. **Rollback:** revert `KHACHLINK_REMOTE_HOST` về `10.148.0.4`.

### W2 — vn-live + vn-voice

**vn-live:**
1. Compose `docker-compose.livestream.yml`; `.env.livestream` `GATEWAY_INTERNAL_URL=http://10.200.0.1/api/livestreams/hooks` (mediamtx hooks → gateway qua WG).
2. Copy mediamtx config/recordings vol (nếu có recordings cần giữ — verify trước).
3. `live.timlathay.com` A record → vn-live IP (**DNS change đầu tiên** — low TTL). Certbot: copy cert vol hoặc issue mới (DNS đã trỏ mới).
4. **Verify:** `curl -I https://live.timlathay.com` · `curl http://localhost:9997/v3/config/global/get` · test publish RTMP 1 phút.

**vn-voice:**
1. Compose `docker-compose.voice.yml`; `.env.voice` secrets giữ nguyên (`VOICE_JWT_SECRET/TURN_SECRET/METERING_KEY/GATEWAY_DB`).
2. **⚠ coturn external-ip:** cập nhật `external-ip=<vn-voice-IP>` trong coturn args (TURN candidate phải là IP public mới — ephemeral→static).
3. SQLite: `sqlite3 .backup` trên GCP → scp → restore vào volume mới (hoặc bỏ — call history non-critical, nhưng giữ cho audit).
4. `voice.khachvip.online` nếu trỏ thẳng voice VPS → DNS flip; nếu qua gateway nginx → chỉ cần `VOICE_REMOTE_HOST` env trên gateway.
5. **Verify:** `curl http://localhost:5070/v1/health` · `POST /v1/turn/credentials` 200 · sim call (voice-call-sim.mjs).

### W3 — vn-metering + vn-ai + vn-atrs

**vn-metering:**
1. `.backup` metering.db online-safe → scp → đặt vào `metering-data` vol path.
2. `.env.metering` copy; `METERING_REMOTE_HOST` trên **gateway + shop .env** → `10.200.0.6`.
3. Verify: `curl localhost:5050/v1/health` · `sqlite3 metering.db "SELECT COUNT(*) FROM usage_records"` khớp · topup sandbox 1 lần (Tingee webhook vẫn đi qua `app2.*/admin/metering` path — không đổi).

**vn-ai:**
1. `pg_dump -Fc` vanan-ai-pg-1 → restore vào pgvector container mới (`CREATE EXTENSION vector` trước).
2. `.env.tenantai` copy; `TENANTAI_REMOTE_HOST` trên gateway+shop → `10.200.0.7`.
3. Verify: `/v1/health` + `/v1/auth/check` với caller key · chat probe 1 tenant.

**vn-atrs:**
1. `pg_dump -Fc` `atrs_pgdata` (DB `ATRS_PG_DB`) → restore postgres:16 mới.
2. `ATRS_REMOTE_HOST` trên gateway → `10.200.0.9` (3-chỗ wiring rule: compose + .env gen + secret — chỉ env/secret ở đây vì compose đã đọc biến).
3. Verify: `curl localhost:5080/health` · `GET /api/v1/account-trust/` auth 401 (route OK).

> Mỗi sub-wave rollback độc lập: revert `*_REMOTE_HOST` về `10.148.0.x` + compose up container GCP (vẫn chạy — **chưa stop gì trên GCP**).

### W4 — vn-accounting (pattern T3 đã proven)

1. `pg_dump -Fc --column-inserts` trên `vanan-accounting-postgres` (⚠ `--inserts` positional gãy vì column-order drift — lesson T3) → scp → `pg_restore` vào vn-accounting PG container (postgres:15-alpine, KHÔNG nâng version).
2. Verify counts per table + **VoucherSequence continuity per (Tenant,Type,Year)** — block cutover nếu lệch.
3. Repoint: `.env.gateway` + `.env.shoperp` `ACCOUNTING_REMOTE_HOST=10.200.0.11` (WG IP). Nhớ **BOTH** `AccountingConnection` + `BusinessConnection` của ShopERP (T3 runbook requirement — concrete consumers đọc business DB).
4. `acc_backup.sh` + `backup-sa-key.json` copy sang vn-accounting → cron 02:30 tiếp tục → GCS bucket (gsutil + SA key, hoạt động từ VN bình thường).
5. **Freeze nhỏ:** accounting là immutable append-only — thực hiện trong ~5ph low-traffic; giữ GCP accounting container chạy (rollback = revert env, **chỉ an toàn nếu chưa có writes mới** — nếu đã write, merge-back bằng `scripts/reconcile-accounting-split.sql` + re-post runbook).
6. **Verify:** `docker logs vanan-gateway-1 | grep "ACCOUNTING TARGET"` = `10.200.0.11` · psql `pg_stat_activity` thấy connections từ `10.200.0.1`+`10.200.0.2` · voucher creation test.

### W5 — vn-shop-a (ShopERP + SQLite + DP keys)

1. **⚠ DataProtection keys `/app/keys` — CRITICAL:** copy verbatim toàn bộ `shoperp_data` vol (SQLite `vanan_shoperp.db` + key ring XML). Mất keys = mọi `customer_token` đã mint vô hiệu (phải đăng nhập lại toàn bộ). Copy: `docker cp` hoặc `tar -C /var/lib/docker/volumes/vanan-shoperp_shoperp_data/_data -czf - . | ssh vn-shop-a 'tar -xzf - -C <vol path>'` — giữ file mode.
2. `.env.shoperp`: `NATS_REMOTE_HOST`/`GATEWAY_REMOTE_HOST` → `10.200.0.1`, `ACCOUNTING_REMOTE_HOST` → `10.200.0.11`.
3. `SHOPERP_REMOTE_HOST` trên gateway → `10.200.0.2` + nginx reload (app2/www2 traffic rẽ qua WG).
4. Brief stop-copy-start cho SQLite (online `.backup` + copy keys live, rồi swap): downtime ~5ph.
5. **Verify:** `curl http://<vn-shop-a>/health` · docker logs thấy `OrderSyncSubscriber: subscribed to vanan.cloud.order.created.{shopInstanceId}` (NATS qua WG :4222) · mở /admin login · đặt 1 order test → kitchen display.
6. **Rollback:** `SHOPERP_REMOTE_HOST` về `10.148.0.3`; GCP shop-a chưa stop.

### W6 — vn-gateway + DNS flip (BIG ONE — freeze window)

**Trước freeze (T-1h):**
- [ ] DNS TTL đã 300s (đặt T-24h)
- [ ] vn-gateway đã chạy compose KHÔNG-nginx (postgres+nats+redis+gateway) ở chế độ standby — **nhưng PG phải restore data mới nhất trong freeze, không phải trước**
- [ ] `pg_dump -Fc` pre-seed 1 lần trước freeze (warm copy — giảm freeze time), verify restore vào vn-gateway PG tạm.
- [ ] `nats_data` tar pre-seed.
- [ ] certbot_conf vol copied → vn-gateway nginx config template ready (`VANAN_DOMAIN`, `SHOPERP_REMOTE_HOST=10.200.0.2`, `KHACHLINK_REMOTE_HOST=10.200.0.8`, `METERING_REMOTE_HOST=10.200.0.6`).
- [ ] Freeze comms posted nếu cần.

**Freeze (mục tiêu ≤15 phút):**
1. **Write-freeze:** scale down gateway app container (`docker compose stop gateway crawler`) — PG/NATS vẫn chạy để dump; ShopERP POS vẫn ghi local (orders chờ deliver).
2. `pg_dump -Fc --column-inserts VanAnCoreHub` delta dump → `pg_restore` vào vn-gateway PG (hoặc full re-dump — 24MB nhanh, full reload đơn giản hơn).
3. `nats_data` final tar → vn-gateway (stop nats → tar → copy → start).
4. `gateway_keys` vol (DP keys gateway!) + `.env.gateway` + `docker-compose.gateway.yml` → vn-gateway.
5. Start full stack trên vn-gateway (postgres→nats→redis→gateway→nginx→crawler): `docker compose --env-file .env.gateway up -d --wait`.
6. **DNS flip:** mọi A record `*.khachvip.online` + `timlathay.com` + `*.timlathay.com` → `vn-gateway` ext IP (trừ `live.timlathay.com` đã ở vn-live).
7. ShopERP repoint `NATS_REMOTE_HOST`/`GATEWAY_REMOTE_HOST` → `10.200.0.1` (đã làm W5 nếu theo WG — verify).
8. **Verify ngay (trước khi mở freeze):** §11 matrix — gateway /health 200 · `ACCOUNTING TARGET` log · PG counts khớp warm+delta · NATS JetStream stream info · order create → deliver shop-a round-trip · `/api/tenants/search` · metering event emit.
9. Mở freeze (nếu đã stop cho an toàn) — giám sát 30 phút.

**Rollback W6:** DNS revert về 136.85.94.119 → `docker compose up -d` trên vanan-gateway GCP. PG writes trong window trên vn-gateway → merge-back bằng dump diff (chỉ nếu rollback sau khi đã có writes — giống T3 merge-back note).

### W7 — Soak + decommission

1. **14 ngày soak:** GCP VMs `sudo poweroff` (KHÔNG delete) — rollback path sống.
2. Chạy `scripts/reconcile-accounting-split.sql` hàng tuần (đã là non-optional theo T3 finding).
3. Verify backup VN-side: `vps-backup.sh` logs OK trên 4 host + `acc_backup.sh` → GCS OK.
4. Cost report: GCP billing tháng sau migrate vs VN invoice.
5. Sau 14d stable: delete GCP instances (giữ snapshots 30d nếu policy cho phép), gỡ site-bridge WG peer `10.200.0.254`, gỡ GCP firewall rules liên quan.
6. Update `project_state.md` + `GCP_Registration_Checklist.md` + secrets doc — fleet inventory mới.

---

## 7. Data transfer cookbook

| Data | Method | Command pattern | Lưu ý |
|---|---|---|---|
| PG `VanAnCoreHub` | `pg_dump -Fc` | `docker exec vanan-postgres-1 pg_dump -U vanan_admin -Fc VanAnCoreHub > hub.dump` → `pg_restore` | `--column-inserts` nếu restore vào schema có drift (T3) |
| `pg_dumpall --globals` | roles/users | `pg_dumpall -U vanan_admin --globals-only > globals.sql` | vanan_admin role R9 — tách role sau, giờ copy y nguyên |
| Accounting PG | như trên | container `vanan-accounting-postgres` | verify VoucherSequence continuity |
| TenantAI pgvector | `pg_dump -Fc` | container `vanan-ai-pg-1` | `CREATE EXTENSION vector` trước restore |
| ATRS PG | `pg_dump -Fc` | `postgres:16` container `atrs_pgdata` | |
| SQLite (shoperp/metering/voice) | `sqlite3 .backup` | `sqlite3 db ".backup 'out.db'"` | online-safe, giữ WAL |
| DP keys `/app/keys` | tar verbatim | `tar -czf - -C <vol> . | ssh host 'tar -xzf - -C <new vol>'` | **mode/ownership giữ nguyên** — mất = logout toàn hệ thống |
| `nats_data` JetStream | stop→tar | freeze window W6 | dedup `ProcessedSyncEvents` → replay-safe; pending events phải copy |
| certbot vols | tar | `certbot_conf` gateway + khachlink | cert domain-bound — copy xong renew bình thường |
| `seq_data` | tar (optional) | khachlink | logs, có thể bỏ |
| `.env.*` bundles | scp | `/opt/vanan/.env.*` | SECRET — không paste vào chat/log |
| `backup-sa-key.json` | scp chmod600 | gateway→vn-accounting | acc_backup.sh dependency |
| mediamtx cfg/recordings | tar | vn-live | recordings optional |

**Tốc độ:** toàn bộ data < 200MB → scp/rsync qua WG hoặc public vài phút. Bottleneck là correctness, không phải băng thông.

---

## 8. CD rewiring (sau khi fleet ổn định — cuối W6)

Update **GitHub secrets** (settings → secrets — KHÔNG ghi giá trị vào repo/docs):

| Secret | Giá trị mới |
|---|---|
| `VPS_GATEWAY_HOST` / `_USER` / `_SSH_PRIVATE_KEY` | vn-gateway ext IP + deploy key mới |
| `VPS_SHOP_*` · `VPS_KHACHLINK_*` · `VPS_METERING_*` · `VPS_TENANTAI_*` · `VPS_VOICE_*` · `VPS_LIVE_*` · `VPS_ATRS_*` | tương ứng |
| `GATEWAY_REMOTE_HOST` | `10.200.0.1` |
| `SHOPERP_REMOTE_HOST` | `10.200.0.2` |
| `KHACHLINK_REMOTE_HOST` | `10.200.0.8` |
| `METERING_REMOTE_HOST` | `10.200.0.6` |
| `TENANTAI_REMOTE_HOST` | `10.200.0.7` |
| `ACCOUNTING_REMOTE_HOST` | `10.200.0.11` |
| `ATRS_REMOTE_HOST` | `10.200.0.9` |

Sau update: trigger `cd-multivps.yml` dispatch với image_tag hiện tại → verify deploy jobs SSH vào đúng VPS mới + smoke jobs pass (`curl http://<VPS_*_HOST>/health` matrix).

**Deploy keys:** tạo cặp key mới cho GH Actions (`ssh-keygen -t ed25519 -N ""`) → pub key vào `~vanan-deploy/.ssh/authorized_keys` từng VPS → private key vào `VPS_*_SSH_PRIVATE_KEY` (LF, không CRLF — workflow check sẵn).

---

## 9. Rollback plan

| Tình huống | Hành động |
|---|---|
| Wave W1–W5 verify fail | Revert `*_REMOTE_HOST` env trên gateway/shop về `10.148.0.x` → compose up nginx/app · GCP service chưa stop nên khôi phục tức thì |
| W6 verify fail sau DNS flip | DNS revert (TTL 300s) + `docker compose up -d` trên GCP gateway · nếu có writes trên vn-gateway PG → `pg_dump` delta merge-back trước khi mở lại GCP |
| W6 freeze kéo dài >30 phút | Abort sớm: unfreeze GCP (compose up), DNS chưa flip → khôi phục nguyên trạng, đánh giá lại |
| VN provider down trong soak window | GCP VMs chỉ `poweroff` → boot lại + DNS revert |
| Split-brain (ghi ở cả 2 phía) | KHÔNG BAO GIỜ cho phép: freeze = stop gateway app trước; 1 phía = single writer tại mọi thời điểm (R13) |
| Mất DP keys trong copy | KHÔNG restore được token — phải re-verify khách; **verify checksum vol trước khi dọn nguồn** |

---

## 10. Verification — RV 5-layer sau mỗi wave

**L1 Infra:** `docker ps` healthy đúng containers · `ufw status` đúng matrix · `ping`/`nc` WG mesh · `df -h` <70%.
**L2 Data:** PG counts khớp src · `VoucherSequence` continuity · metering `usage_records` count · SQLite integrity `PRAGMA integrity_check`.
**L3 API matrix:**

| Endpoint | Expect |
|---|---|
| `https://api2.khachvip.online/health` | 200 |
| `https://app2.khachvip.online/` | 200 (ShopERP) |
| `https://www2.khachvip.online/` | 200 |
| `https://diemthuong2.khachvip.online/` | 200 (PWA) |
| `https://timlathay.com/` | 200 (Directory) |
| `https://live.timlathay.com/` | 200 (HLS) |
| `http://<vn-metering>:5050/v1/health` · `:5060` · `:5070` · `:5080` | 200 |
| `POST /v1/turn/credentials` (voice) | 200 + creds |
| `GET /api/tenants/search?q=an` (api2) | 200 + data |

**L4 Flow:** order create → NATS routed → shop-a SQLite (kitchen display) · payment confirm → accounting entry · metering event ghi ledger · email OTP Brevo gửi được (whitelist!).
**L5 Manual:** owner login /admin · POS bán 1 đơn thật · khách đặt đơn E2E trên storefront.

---

## 11. Risks đặc thù migration

| # | Risk | Mitigation |
|---|---|---|
| M1 | Split-brain writers GCP↔VN | Single-writer rule + freeze trước flip; GCP service chỉ stop sau wave verify |
| M2 | NATS no-auth đi qua WAN | Toàn bộ internal traffic qua WG `10.200.0.0/24` — KHÔNG expose 4222/5432 ra public |
| M3 | coturn `external-ip` trỏ IP cũ → media fail | Update arg + static IP VN + test `/v1/turn/credentials` + real call |
| M4 | Brevo/e-invoice/Tingee IP whitelist | §4.4 pre-flight — whitelist TRƯỚC wave |
| M5 | DNS propagation chậm → mixed traffic | TTL 300s T-24h + gateway GCP vẫn chạy phục vụ trong propagation window (cả 2 phía trỏ đúng upstream) |
| M6 | DP keys /app/keys mất/sai mode | tar verbatim + checksum + verify đăng nhập test ngay sau W5 |
| M7 | cert expiry trong cutover | copy certbot_conf vol; cert domain-bound không phụ thuộc IP |
| M8 | WG site-bridge single-path sập giữa migration | Bridge chỉ dùng cho sync traffic wave-by-wave; mỗi wave rollback độc lập; WG auto-reconnect |
| M9 | `gh run watch`/credential helper hang khi verify CD | Dùng `gh run list --json status,conclusion` polling (governance #11) |
| M10 | Build/restore trên VPS prod | HARD STOP — images chỉ qua GHCR pull (cd-deployment §0) |
| M11 | Schema freeze accounting (đến 2026-03-02) | Migration KHÔNG đổi schema — chỉ infra move, freeze không bị vi phạm |
| M12 | Seq log gap trong window | Chấp nhận; Seq replaceable |
| M13 | VN provider chất lượng/uptime < GCP | Pre-flight benchmark + 14d soak + rollback path; chọn provider có SLA + console KVM |
| M14 | Egress VN→GCP trong migration window (data sync + traffic bridge) | Data <200MB; traffic bridge chỉ tồn tại trong window ~1–2 ngày |

**Open Questions còn lại:** billing export thật · DNS zone provider + record list · Tingee/e-invoice IP whitelist? · voice.khachvip.online resolve đường nào (direct hay gateway-proxy) · vanan-wg-hub + cell-lab migrate hay giữ · mediamtx recordings có cần giữ · ATRS :5080 public hay nên khóa fleet-only.

---

## 12. Appendix A — Checklist tổng (in ra tick)

```
[ ] D-MIG-0 PO sign-off
[ ] 4.1 provider chosen + benchmark pass
[ ] 4.2 inventory refresh (incl. wg-hub, cell-lab)
[ ] 4.3 DNS access + TTL 300s
[ ] 4.4 Brevo/e-invoice/Tingee whitelist updated
[ ] 4.5 backup verified + .env bundles exported + restore drill 1x
[ ] W0 fleet + WG mesh + ufw + GHCR pull + backup cron
[ ] W1 khachlink   [ ] W2 live+voice   [ ] W3 metering+ai+atrs
[ ] W4 accounting  [ ] W5 shop-a      [ ] W6 gateway+DNS
[ ] §8 secrets updated + CD dispatch pass
[ ] 14d soak       [ ] W7 decommission GCP
```

## 13. Phương án gọn — 1 script (`vps-fresh-migrate.sh`)

**Khi nào dùng:** chấp nhận **downtime ~30–60 phút 1 lần** (thay vì gần-0 của wave plan) → toàn bộ §5–§6 co lại thành 1 file: `scripts/vps-fresh-migrate.sh`.

```
./scripts/vps-fresh-migrate.sh all        # provision + deploy + COPY data + verify
./scripts/vps-fresh-migrate.sh --fresh all # bỏ data — hệ thống rỗng (xem bảng dưới)
```

Script tự làm: cài docker/ufw/WireGuard mesh `10.200.0.0/24` (tự sinh keys), scp `.env` (auto-rewrite IP GCP `10.148.0.x`→WG), GHCR pull + compose up theo thứ tự phụ thuộc, freeze GCP gateway → dump/copy 4 cục data quan trọng (PG hub + accounting + shop keys + metering) → restore → health check. Sau đó in checklist việc tay còn lại (DNS, Brevo whitelist, GitHub secrets).

**Vẫn phải làm tay (không script được):** mua VPS + nhét SSH key, export `.env` bundles về `migrate-secrets/`, đổi DNS, update GitHub secrets, whitelist Brevo.

**"Bỏ data" thực sự mất gì (--fresh):**

| Giữ lại (nên copy — <50MB) | Bỏ được thật |
|---|---|
| Accounting PG (pháp lý) · metering.db (tiền thật) · gateway PG (tenant registry — bỏ = hệ thống rỗng) · shop keys+products | Seq logs · voice history · recordings |

**So sánh:** wave plan = downtime ~0 + rollback từng bước + phức tạp; script = downtime 30–60ph + rollback thô (giữ GCP 14d, đổi DNS về) + đơn giản. Với data <50MB và nghiệp vụ chịu được 1 lần đóng cửa sáng CN — **phương án script là lựa chọn hợp lý cho đa số trường hợp.**

---

## 14. Kịch bản khác — demo laptop 1 máy (i3/4GB, KHÔNG phải migration)

**Khi nào:** demo 1–3 tenant cho khách, máy yếu ở nhà/văn phòng (CGNAT, WiFi). Không liên quan D-MIG-0 — prod vẫn GCP.

**Khác runbook chính:** không migrate data (seed mới) · cắt 60% services (seq/crawler/atrs/tenantai/voice/live/directory/accounting-pg riêng → accounting MONO mode) · public path = **Cloudflare Tunnel** (`*.demo.timlathay.com` — timlathay.com DNS move Mắt Bão→CF, xem `deploy/demo/cloudflare-migration.md` — thao tác trên domain prod) · $0 VPS · `*_REMOTE_HOST` → container names.

**Artifacts:** `deploy/demo/` — `docker-compose.demo.yml` (10 containers incl. cloudflared, ~2.5GB cap) · `env.demo.example` · `setup-host.sh` (Debian 12: docker+zram+ufw+lid-ignore) · `cloudflare-migration.md` (DNS inventory + rollback) · `edge/` (edge-VPS+WG path dự phòng cho domain GoDaddy `demo.khachvip.online`) · `README.md`.

---

## Appendix B — Command quick-ref (GCP → VN)

| Việc | GCP cũ | VN mới |
|---|---|---|
| SSH | `gcloud compute ssh <vm> --zone <z> --project vanan-prod` | `ssh vanan-deploy@<vn-ip>` (+ WG `10.200.0.x`) |
| Copy | `gcloud compute scp` | `scp`/`rsync` qua WG |
| Firewall | `gcloud compute firewall-rules` | `ufw` per-host |
| Snapshot | `gcloud compute disks snapshot` | provider snapshot / `vps-backup.sh` + restic |
| Backup offsite | `acc_backup.sh` → GCS | giữ nguyên (gsutil + SA key hoạt động từ VN) |
