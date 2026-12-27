# QC Environment Plan — HP Host as QC Environment

> Created: 2026-12-27 · Status: **APPROVED, pending implementation**
> Decision (user 2026-12-27): HP demo host (`vanan@192.168.1.146`) nâng cấp từ
> "demo-only" → **QC environment**. Giữ nguyên khả năng demo.
> Plan này nối tiếp `dev-environment-plan.md` (đã có dev-deploy, dev-watch, backup).

## 0. Facts đã đo (2026-12-27)

| Resource | Thực tế | Hệ quả |
|---|---|---|
| RAM | 3.7GB total / 1.8GB free, swap ~0 | Stack 12 containers vừa khít — **không nhồi thêm service nặng** |
| CPU | **2 cores** | `dotnet build/test` + Chromium trên box = không khả thi |
| Disk | 43G free | Thoải mái cho snapshot/seed |
| Đã có | `dev-watch.timer` (pull `:dev` 2'), `dev-deploy.sh` (artifact <4'), `dev-otp-window.sh` (RV window), `dev-backup.sh` (pg_dump cron 02:00, rotate 7d) | ~80% hạ tầng QC đã sẵn |

## 1. Nguyên tắc thiết kế (chốt)

1. **HP = system-under-test, KHÔNG phải test runner.** Test execution ở ngoài:
   GitHub Actions (`workflow_dispatch`) hoặc máy dev chạy spec trong container.
   Lý do: 2 cores + 4GB — Playwright/Chromium sẽ swap giật, đập chết cả stack demo.
2. **1 box = demo + QC, tách bằng tenant + quy trình** — KHÔNG dựng compose
   project thứ 2 (không đủ RAM). QC data sống trong tenant riêng `qc-*`,
   demo tenant `be8afcb1` (Vạn An Cafe) giữ sạch.
3. **QC window = pinned + có giờ.** `dev-watch` auto-pull `:dev` — trong QC run
   phải pause để version đứng yên; xong bật lại.
4. **Demo-tenant protection (HARD RULE):** QC scripts/specs PHẢI fail-closed —
   refuse chạy nếu tenantId resolve về `be8afcb1-bdd3-4f24-9147-c1568c90b9b9`
   (demo tenant). Mọi QC object tên/`Code` prefix `qc-`/`rv-` để dọn dễ.
5. Forge/đục dữ liệu (webhook giả, backfill outbox, sqlite trực tiếp) CHỈ phạm vi
   QC tenant — ghi vào runbook, kèm warning trong script header.

## 2. Work items

### QC-A — QC tenant + seed/reset scripts (`deploy/demo/`)

- **`qc-seed.sh`** (mới): idempotent, tạo QC tenant `qc-cafe` (guid cố định
  `0c0ffee0-0000-4000-8000-00000000c0fe`) + ShopInstance + owner user
  (`qc-owner@vanan.vn`) + 1 staff VIP-flagged + bật `Priority_Enabled` +
  `VipSiloEnabled` + 1 silo plan `qc-silo-tuan` + dev customer chuẩn
  (qua dev-token window). Pattern: `seed-priority-plans.sh` (psql ON CONFLICT
  DO UPDATE) + `seed-metering.sh`. Refuse nếu tenant == demo tenant (rule 4).
- **`qc-reset.sh`** (mới): `snapshot` → pg_dump `VanAnCoreHub` + tar
  `demo_shoperp_data` vào `~/qc-snapshots/<ts>/`; `restore <ts>` → compose down
  app tier → pg_restore + volume restore → up + `nginx -s reload` + health gate.
  Reuse `dev-backup.sh` internals. Cap giữ 3 snapshot gần nhất.
- **SQLite lưu ý:** ShopERP SQLite là per-container volume — QC tenant mới cần
  DB file riêng? **Không** — `vanan_shoperp.db` là multi-tenant (TenantId
  column), QC tenant dùng chung DB, tách bằng TenantId. Reset = xoá rows theo
  TenantId thay vì restore file (an toàn hơn, không đập demo data).

### QC-B — E2E runner ngoài box (`.github/workflows/e2e-qc.yml`)

- `workflow_dispatch` inputs: `base_url` (default `https://app2-demo.timlathay.com`),
  `api_url` (`api2-demo`), `spec` (glob, default `priority-vip-silo*.spec.ts`),
  `tenant_id` (default QC tenant guid).
- Runner `ubuntu-latest` trên GitHub: `npm ci` ở `6_Testing`, `npx playwright
  install --with-deps chromium`, chạy spec với env `QC_BASE_URL`/`QC_API_URL`/
  `QC_TENANT_ID` + secrets `QC_DEV_SECRET`/`SYSADMIN`/`INTERNAL_API_KEY`
  (repo environment `qc-demo` — secrets nhập tay, KHÔNG commit).
- Spec refactor nhỏ: đọc base-url/tenant từ env thay vì hardcode (PR7E specs
  đã nhận env; chuẩn hoá pattern cho mọi spec QC).
- Gate: mở `dev-otp-window` từ workflow? **Không** — window mở/đóng bằng tay qua
  SSH trước/sau run (governance: secret chỉ trên host, không đưa lên GH).

### QC-C — Ops runbook (README + procedure)

- `deploy/demo/README.md` thêm section "QC mode": pause dev-watch
  (`sudo systemctl stop dev-watch.timer`) → snapshot → seed → mở dev-token
  window → chạy e2e từ ngoài → close window → restore/resume.
- Demo-tenant guard trong mọi QC script.
- Báo cáo: QC run log append `~/qc-run.log` (PASS/FAIL count như rv-pr5b.sh).

## 3. Ordering + effort

| # | Item | Depends | Effort |
|---|---|---|---|
| QC-A | qc-seed.sh + qc-reset.sh + tenant guid cố định | — | ~1 session |
| QC-B | e2e-qc.yml + spec env-ization + GH secrets/env setup | QC-A (tenant tồn tại) | ~1 session |
| QC-C | runbook + guards + qc-run.log | QC-A | nhỏ, gộp QC-A |

## 4. Risks

- **Data pollution demo tenant** → rule 4 fail-closed + prefix naming + reset script.
- **dev-watch pull giữa QC run** → pause trong runbook; qc-seed tự check timer active → cảnh báo.
- **Secret leak** — QC_DEV_SECRET chỉ ở GH environment + host env inline; spec
  không print token vào log (mask trong output).
- **Demo giật khi QC chạy** — e2e từ GH chạy qua CF tunnel (internet), không
  tải CPU box; risk chấp nhận được. Nếu demo quan trọng: schedule QC off-hours.

## 5. Done criteria

- `qc-seed.sh` chạy 2 lần liên tiếp idempotent, QC tenant login + buy/burn silo được.
- `qc-reset.sh restore` đưa stack về đúng snapshot (health 200 + row counts khớp).
- `e2e-qc.yml` dispatch chạy `priority-vip-silo.spec.ts` xanh từ GitHub.
- README có runbook; demo tenant `be8afcb1` không row nào từ QC run.
