# Demo Laptop Stack — Vạn An trên 1 máy yếu (i3/4GB/HDD/WiFi)

> **Mục đích:** demo 1–3 tenant. KHÔNG phải prod — không migrate data thật, không chạy đủ 10 services.
> Domain: `*-demo.timlathay.com` — timlathay.com DNS move sang **Cloudflare**
> (plan: `cloudflare-migration.md` — ⚠️ thao tác trên domain prod).

## Kiến trúc public (laptop sau CGNAT/WiFi → KHÔNG mở port)

```
internet ──HTTPS──> Cloudflare edge (TLS + *-demo.timlathay.com)
        │ named tunnel vanan-demo (cloudflared outbound, lokalnie zarządzany —
        │ config.yml + <id>.json w deploy/demo/cloudflared/, bez Zero Trust)
        ▼
laptop nginx :80 (HTTP-only, template sẵn có) → vanan-net containers
```

- **$0 VPS** — cloudflared chạy trong compose, outbound-only.
- TLS ở CF edge → laptop không cần certbot, không publish port public.
- Path dự phòng: edge VPS + WireGuard (`edge/` — dành cho domain ở GoDaddy
  như `demo.khachvip.online`, hoặc khi cần voice/RTMP public).

## Stack chạy gì / bỏ gì

| Chạy (~2.5GB cap) | Bỏ |
|---|---|
| postgres (mono — chứa cả accounting tables) · nats · redis · gateway 512m · shoperp 768m · khachlink 256m · metering 256m · nginx · cloudflared | seq ~800m · crawler · atrs · tenantai+pgvector · voice/coturn · live/mediamtx · directory · certbot · accounting-pg riêng |

> Voice/livestream cắt vì RAM — nếu demo cần: CF Tunnel không đi UDP/RTMP,
> phải chuyển sang edge-VPS path (`edge/`) + chạy coturn/mediamtx trên VPS.

## Các bước dựng (thứ tự)

```bash
# 0. DNS migration (1 lần, trên domain prod — cẩn thận):
#    follow deploy/demo/cloudflare-migration.md
#    → timlathay.com NS: adel.ns.cloudflare.com + pete.ns.cloudflare.com
#    Tunel już istnieje (vanan-demo) + DNS routes dodane — patrz cloudflared/

# 1. LAPTOP (Debian 12 minimal, wipe OK)
sudo bash deploy/demo/setup-host.sh               # docker,zram,ufw,lid-ignore

# 2. Stack
docker login ghcr.io -u <github-user>
cp deploy/demo/env.demo.example deploy/demo/.env.demo   # điền secrets
# deploy/demo/cloudflared/ musi zawierać config.yml + <id>.json
# (brak? → bash deploy/demo/tunnel-setup.sh)
docker compose -f deploy/demo/docker-compose.demo.yml --env-file deploy/demo/.env.demo up -d
```

## Verify

```bash
docker ps                                             # 10 containers healthy
curl -H 'Host: api2-demo.timlathay.com' http://127.0.0.1/health
curl https://api2-demo.timlathay.com/health           # end-to-end qua CF
curl https://app2-demo.timlathay.com/                 # ShopERP
curl https://diemthuong2-demo.timlathay.com/          # KhachLink PWA
```

## Seed 1–3 tenant

- Tenant đầu tiên tự seed (`Seed__TenantId`) → login `app2.` = `SHOPERP_OWNER_USERNAME/PASSWORD`.
- `SHOP_INSTANCE_ID` cố định — gateway auto-tạo ShopInstance + gán tenant khi startup.
- Login khách (customer): Google OAuth **không chạy** trên demo domain → username/password + DevToken (`DEV_TOKEN_SECRET` chỉ set trong demo window — governance).

## Fresh-start seeding (đã khảo sát — kịch bản data mới 100%)

**Auto-seed khi first-boot — không cần làm gì:**

| Seed | Source | Ghi chú |
|---|---|---|
| DemoUsers ×5 (owner/kho/baove/staff/bep) | ShopERP startup | `Seed:OwnerPassword` **BẮT BUỘC — thiếu = app throw, không start** |
| Platform SystemAdmin (`sysadmin@vanan.vn`) | ShopERP | `Seed:SysAdminPassword` bắt buộc tương tự |
| Default tenant "Vạn An Cafe" (SQLite + PG) | ShopERP | `Seed:TenantId` |
| Products mẫu KhachLink + "Sản phẩm dịch vụ" | ShopERP | auto |
| **VAS Enterprise + sample accounting** (journals+entries) | `VasSampleDataSeeder` | demo sổ kế toán có data ngay |
| AccountChart TT133+TT99 + MappingRules | `AccountChartSeeder`/`AccountMapSeeder` | reseed mỗi boot |
| ShopInstance + gán tenants (NATS routing) | `SEED_SHOP_INSTANCE_ID` | order routing sống ngay |
| OrderFlow defaults + BizReg templates ×23 | Gateway startup | fail-open |
| Metering caller keys | `Metering:BootstrapCallers` | từ `.env.demo` |
| Products theo ngành cho tenant mới | 8 `IIndustrySeedStrategy` (fnb/spa/hotel/…) | qua self-serve `/onboard` |

**Phải làm tay (~15 phút, sau `compose up`):**

1. **KhachLinkInstance** cho `diemthuong2-demo.timlathay.com` — admin API `KhachLinkInstanceController`. Thiếu → dynamic CORS + domain routing hỏng.
2. **Metering**: rate cards + grant credits cho tenant (`POST /v1/wallets/{tenantId}/grants` caller `sysadmin`) — ví mới = 0, deny-gate chặn phí nếu bỏ qua.
3. **Tenant 2–3**: self-serve `/onboard` trên khachlink (industry template tự seed products) hoặc admin tạo.

## Vận hành

- **Update image:** `... pull && up -d` (laptop không vào cd-multivps.yml).
- **Dev environment (pull-based CD):** `docs/AI/plans/dev-environment-plan.md` —
  push `develop` → `.github/workflows/cd-dev.yml` build `:dev`+`:dev-<sha>` → GHCR →
  `dev-watch.timer` (systemd, `deploy/demo/systemd/`) trên host poll digest mỗi 2 phút
  → pull + `up -d --no-deps` (`deploy/demo/dev-watch.sh`, log `~/dev-deploy.log`).
  Inner-loop nhanh hơn: `dev-deploy.sh` (artifact-mount, <4 phút, bỏ qua image).
  DevToken RV window: `dev-otp-window.sh <minutes>` (auto close + verify 404).
- **Compose tay trên host (HARD RULE, incident 2026-12-27):** `.env.demo` pin
  `IMAGE_TAG=dev` — đồng bộ với dev-watch. Mọi `docker compose up` chạy tay PHẢI
  thêm `--no-deps` khi target 1 service (không thì compose recreate cả dependency
  chain). Nếu image tag mismatch (vd `.env.demo=latest`): compose kéo services về
  `:latest` cũ → controller mới biến mất → request rơi YARP fallback → khachlink →
  gateway → **loop → 502 trên mọi endpoint**. Chữa: `IMAGE_TAG=dev docker compose
  -f ... --env-file deploy/demo/.env.demo up -d` (full reconcile).
- **Lessons 2026-12-27 (silo RV session):**
  - nginx resolve proxy hostname 1 lần lúc start → sau mọi recreate container:
    `docker exec demo-nginx-1 nginx -s reload`, không thì upstream về IP cũ → 502.
  - `sqlite3`/`python` KHÔNG có trong container shoperp — đọc/ghi SQLite trực tiếp
    qua host: `sudo sqlite3 /var/lib/docker/volumes/demo_shoperp_data/_data/vanan_shoperp.db`.
    GUID trong SQLite là TEXT UPPERCASE — WHERE phải viết hoa.
  - `OutboxMessages`: Status 0=pending, 2=synced. NatsSyncWorker poll 1s — có thể
    backfill event sót (vd CustomerCreated của dev-token, đã fix `7a1c315a`) bằng
    1 INSERT, worker tự publish → DataSyncSubscriber upsert PG.
  - dev-token customer phải tồn tại ở **cả** SQLite lẫn PG `Customers` — opt-in/
    check-in đọc PG. Verify PG trước khi test flow customer.
  - Forge Tingee webhook cho RV: `POST /api/payments/tingee/webhook`, header
    `x-request-timestamp` (UTC+7 `yyyyMMddHHmmssfff`) + `x-signature` = HMAC-SHA512
    hex của `{ts}:{body}` ký bằng `Tingee__VerifySecret` (env trên host); body cần
    `orderId`=ProviderOrderRef, `status:"success"`, `paidAmount`, `transactionCode`.
  - Đóng RV window: recreate shoperp KHÔNG `DEV_TOKEN_SECRET` → verify `env | grep -c
    DEV_TOKEN` = 0 + endpoint 404 (retry sau ~15s — container cần boot).
- **Backup:** pg_dump + `tar` `shoperp_data` (DP keys — mất = toàn bộ customer login lại).
- **Logs:** không có Seq → `docker logs <svc> -f`.
- **Mất internet giữa demo:** laptop vẫn phục vụ LAN — trỏ hosts file máy trình diễn `api2-demo/app2-demo/diemthuong2-demo.timlathay.com` → LAN IP laptop.

## Known limits (chấp nhận cho demo)

- RAM 4GB + HDD → tránh >5 tab POS đồng thời (swap giật).
- Không voice/video call, livestream, AI chat (đã cắt).
- Email OTP off (Brevo trống) → dùng DevToken.
- ATRS absent → `Atrs__BaseUrl` → `127.0.0.1:9`, lỗi sync trong log là benign.
- Tunnel phụ thuộc WiFi nhà — WiFi rớt = public down (LAN fallback vẫn sống).

## DPDEFECT migration — shared DataProtection keyring (2026-12-24, BẮT BUỘC một lần)

**Triệu chứng:** `demo-shoperp-1` crash loop `CryptographicException` sau deploy encryption fix —
customer ciphertext trong shared PG được encrypt bởi keyring của Gateway, ShopERP có keyring RIÊNG
→ không decrypt được → startup backfill throw → crash loop → 502.

**Root cause (architectural):** DataProtection keyring per-service nhưng database dùng chung.
Fix = shared keyring volume `dp_keys` mount `/app/dp-keys` cho cả gateway + shoperp
(đã sửa trong `docker-compose.demo.yml`).

**Migrate một lần trước khi up compose mới** — copy union keys cũ vào shared volume
(ciphertext cũ vẫn decrypt được nhờ key-id embedded trong payload):

```bash
bash deploy/demo/migrate-dp-keys.sh
# sau đó
cd deploy/demo && docker compose -f docker-compose.demo.yml up -d gateway shoperp
# verify KHÔNG còn crash:
docker logs demo-shoperp-1 2>&1 | grep -i cryptographic | head -3   # expect: rỗng
docker ps --filter name=shoperp --format "{{.Status}}"              # expect: Up, không restarting
```

**Lưu ý vận hành:**
- `gateway_keys` giờ là legacy — giữ vài ngày phòng rollback rồi xóa (backup trước).
- `shoperp_data` vẫn còn SQLite db file — KHÔNG xóa.
- Backup/restore host mới phải copy thêm volume `dp_keys` (cập nhật dev-backup.sh nếu cần).
- Nếu thấy log `PHONE-HASH backfill: ciphertext không decrypt được` — nghĩa là còn rows encrypt
  bởi key ngoài union (không thể xảy ra nếu migrate đủ) — rows đó invisible với phone lookup,
  cần re-encrypt migration riêng.
