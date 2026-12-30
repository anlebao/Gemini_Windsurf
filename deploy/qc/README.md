# QC Laptop Stack — môi trường QC riêng, replica của demo host

> **Mục đích:** QC validate production builds (`:latest` từ `main`) trên môi trường
> giống hệt demo nhưng TÁCH BIỆT — không đụng demo host, không bị dev-watch làm
# môi trường "chạy" giữa chừng test.
> Domain: `*-qc.timlathay.com` (tunnel riêng `vanan-qc`, cùng CF zone timlathay.com)

## Khác biệt vs demo host (HP)

| | Demo host (HP) | QC host |
|---|---|---|
| Image tag | `:dev` (branch develop, mutable) | `:latest` (main, prod-parity) |
| Update | dev-watch.timer tự pull mỗi 2 phút | **Manual** — `qc-upgrade.sh` khi QC lead quyết định |
| Artifact deploy | có (dev-deploy.sh) | **không** — QC test đúng image CI build |
| DevToken | mở RV-window theo governance | giống (governance chung) |
| Tunnel | vanan-demo / `*-demo.timlathay.com` | vanan-qc / `*-qc.timlathay.com` |
| Secrets | `.env.demo` | `.env.qc` — **secrets RIÊNG, không copy** |

## Kiến trúc (giống demo — xem deploy/demo/README.md)

```
internet ──HTTPS──> Cloudflare edge (*-qc.timlathay.com)
        │ tunnel vanan-qc (cloudflared outbound-only, không mở port)
        ▼
laptop nginx :80 → vanan-net containers (16 services như demo)
```

## Prereq phần cứng

- Laptop Debian 12 minimal (không desktop), RAM **≥8GB khuyến nghị**
  (16 services = mem limit tổng ~4.2GB; 4GB chạy được nhờ zram nhưng giật — xem
  `docs/operations/scaling-ha-upgrade-guide.md` §R2)
- SSD khuyến nghị; HDD được nhưng publish/migration chậm
- WiFi/LAN ổn định — tunnel phụ thuộc internet; rớt mạng = public down (LAN vẫn sống)

## Phần 0 — USB auto-install (khuyến nghị, đã build sẵn 2026-12-29)

USB cài Debian **tự động 100%** + firstboot tự provision QC stack. Payload đầy đủ:
repo snapshot + CF tunnel `vanan-qc` (đã tạo sẵn + 11 DNS routes) + GHCR token +
`firstboot-qc.sh` (systemd one-shot).

```
[Windows — 1 lần]
1. Rufus: Device=<USB>, boot selection=~/qc-usb-build/debian-13.8.0-amd64-netinst.iso,
   "ISO Image mode" → Start
2. powershell -ExecutionPolicy Bypass -File deploy/qc/windows/make-qc-usb.ps1
   → ghi preseed.cfg + patch boot + copy vanan-qc-payload/ lên USB

[Laptop QC]
3. Cắm USB + CÁP LAN → boot menu → "Install" → Enter → tự động 100% (~20-30 phút)
4. Reboot → firstboot tự chạy: docker+zram+ufw → render compose → gen secrets
   → ghcr login → pull images (~4-5GB) → compose up
   Theo dõi: journalctl -u vanan-qc-firstboot -f   (30-60 phút tùy mạng)
5. XONG khi: curl https://api2-qc.timlathay.com/health → 200
```

**Bảo mật USB payload:** chứa CF tunnel credentials (vanan-qc) + GHCR read:packages
token. Không chứa secrets prod/demo. Sau khi cài xong nên xóa `vanan-qc-payload/`
trên USB hoặc giữ USB ở nơi an toàn. Trên QC host payload nằm ở `/opt/vanan-qc-payload`
— xóa sau khi verify: `sudo rm -rf /opt/vanan-qc-payload/secrets`.

**Fallback nếu firstboot fail** (xem `/var/log/vanan-qc-firstboot.log`): chạy tay
Phần B bên dưới qua SSH — payload repo đã có sẵn tại `/opt/vanan-qc/repo`.

---

## Các bước dựng TAY (fallback hoặc máy đã có Debian sẵn)

```bash
# === PHẦN A: trên máy dev (Windows git-bash hoặc Linux) ===
# 1. Đảm bảo local deploy/demo mới nhất từ origin/main:
git fetch origin main && git checkout origin/main -- deploy/demo && git reset deploy/demo

# 2. Render QC artifacts (generate từ demo sources — single source of truth):
bash deploy/qc/render-qc.sh
#    → deploy/qc/generated/ (compose + nginx templates + appsettings + cloudflared template)
#    Sanity output phải ghi "demo-hostname còn sót: 0"

# 3. Copy ra QC laptop (scp/rsync — chỉ cần thư mục qc + demo):
rsync -avz deploy/ qcuser@<qc-laptop-ip>:~/repo/deploy/

# === PHẦN B: trên QC laptop (Debian 12) ===
# 4. Host provisioning (giống demo — docker/zram/ufw/lid-ignore):
sudo bash ~/repo/deploy/demo/setup-host.sh

# 5. GHCR auth (images private):
docker login ghcr.io -u <github-user>

# 6. Tunnel vanan-qc (1 lần — cần browser authorize CF):
bash ~/repo/deploy/qc/tunnel-setup-qc.sh
#    → generated/cloudflared/{config.yml,<id>.json} + 11 DNS routes *-qc

# 7. Secrets:
cp ~/repo/deploy/qc/env.qc.example ~/repo/deploy/qc/.env.qc
#    điền TẤT CẢ — secrets MỚI cho QC (openssl rand -hex 24 / uuidgen)
#    SECURITY_PHONE_HASH_KEY: set ngay lần đầu và KHÔNG ĐỔI sau đó
#    IMAGE_TAG=latest — giữ nguyên, KHÔNG đổi thành dev

# 8. Up stack:
cd ~/repo
docker compose -f deploy/qc/generated/docker-compose.qc.yml \
  --env-file deploy/qc/.env.qc up -d

# 9. Backup cron (copy pattern demo):
crontab -l 2>/dev/null; echo "0 2 * * * bash ~/repo/deploy/demo/dev-backup.sh >> ~/backups/backup.log 2>&1" | crontab -
mkdir -p ~/backups
```

## Verify (giống demo nhưng hostnames qc)

```bash
docker ps                                              # 16 containers healthy
curl -H 'Host: api2-qc.timlathay.com' http://127.0.0.1/health
curl https://api2-qc.timlathay.com/health              # end-to-end qua CF
curl https://app2-qc.timlathay.com/                    # ShopERP
curl https://diemthuong2-qc.timlathay.com/             # KhachLink PWA
curl https://hoptacxa-qc.timlathay.com/                # HTX portal
```

## Seeding

Giống hệt demo — xem `deploy/demo/README.md` mục "Fresh-start seeding":
auto-seed khi first-boot (DemoUsers, sysadmin, tenant, products, VAS accounting,
ShopInstance routing...) + 3 việc làm tay (~15 phút): KhachLinkInstance cho
`diemthuong2-qc.timlathay.com`, metering rate cards + grants, tenant 2–3 qua `/onboard`.

## Vận hành QC

### Upgrade có kiểm soát (LUỒNG CHÍNH)

```bash
# Khi main có build mới cần QC validate:
bash deploy/qc/qc-upgrade.sh
# → backup trước → pull :latest → recreate → health check → smoke api2-qc
# → FAIL = xem log ~/qc-upgrade.log, rollback = restore backup + pin image cũ
```

**Khi nào upgrade:** sau khi `cd-multivps.yml` deploy prod xong + prod smoke pass.
KHÔNG upgrade giữa chừng 1 test cycle — QC lead chốt image version cho cả cycle.

### KHÔNG làm trên QC host

- ❌ `bash deploy/qc/../demo/dev-watch.sh` hoặc cài dev-watch.timer — QC phải stable
- ❌ artifact-deploy (dev-deploy.sh) — QC test image CI build, không test local publish
- ❌ `IMAGE_TAG=dev` trong `.env.qc` — trộn tag = incident 2026-12-27 (loop 502)
- ❌ Copy `.env.demo` từ demo host — secrets phải riêng (và seed GUIDs phải khác:
  `SHOP_INSTANCE_ID`, `SHOPERP_TENANT_ID` uuidgen mới, không trùng demo/prod)

### Rollback

```bash
# Image: docker compose pin digest cũ trong override hoặc pull lại sha tag
#   (GHCR giữ :latest trỏ mới nhất — tìm sha tag từ cd-multivps run trước)
# Data: stop stack → restore ~/backups/<date> (pg_dump + shoperp keys) → up
```

## Known limitations (thừa kế từ demo + riêng QC)

- Cookie domain `.timlathay.com` **share giữa demo và qc** (cùng zone) — cùng 1
  browser login cả 2 môi trường có thể conflict auth cookie. Workaround: test qc
  trên browser/profile khác với demo. Fix triệt để (future): tách domain riêng.
- Google OAuth cần GCP project riêng + callback `api2-qc` đăng ký — trống thì
  login Google off, dùng username/password + DevToken window.
- Email OTP cần Brevo key riêng; trống = off (DevToken).
- Tunnel phụ thuộc internet nhà — rớt = public down, LAN fallback (hosts file
  trỏ `*-qc.timlathay.com` → LAN IP laptop).
- mediamtx/voice: CF Tunnel không đi UDP/RTMP — voice call qua tunnel có giới hạn
  (giống demo).

## Files trong deploy/qc/

| File | Vai trò | Commit? |
|---|---|---|
| `render-qc.sh` | generate artifacts từ deploy/demo (single source of truth) | ✅ |
| `tunnel-setup-qc.sh` | provision tunnel vanan-qc + DNS routes | ✅ |
| `qc-upgrade.sh` | upgrade có kiểm soát lên :latest + verify | ✅ |
| `env.qc.example` | template secrets | ✅ |
| `README.md` | file này | ✅ |
| `generated/` | output render (compose qc, nginx, appsettings, cloudflared template) | ❌ gitignore |
| `.env.qc` | secrets thật — CHỈ trên QC host | ❌❌ never |

## Re-render khi demo compose thay đổi

QC artifacts derive từ demo — khi `deploy/demo/docker-compose.demo.yml` đổi trên main
(thêm service/env/hostname), QC phải re-render + rolling update:

```bash
git fetch origin main && git checkout origin/main -- deploy/demo && git reset deploy/demo
bash deploy/qc/render-qc.sh          # review diff generated/
# rsync ra QC host → bash deploy/qc/qc-upgrade.sh
```
