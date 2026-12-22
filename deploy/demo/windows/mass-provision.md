# Mass Provisioning — vanan-demo host (hàng trăm máy)

Tài liệu này ghi lại **toàn bộ trở ngại thực tế** khi cài Debian tự động lên
PC cũ (HP desktop Legacy BIOS, Windows xoá sạch) và thiết kế flow lặp lại được
cho nhiều máy — không case-by-case.

Nguồn: phiên provisioning thực tế 2026-12-19→20 (HP desktop, Debian 13.8 netinst).

---

## 1. OBSTACLE REGISTRY — đã gặp thật, fix thật

| # | Trở ngại | Nguyên nhân gốc | Fix chuẩn |
|---|---|---|---|
| O1 | PowerShell 5.1 báo lỗi parse, chữ Việt thành `Ã´`... | File `.ps1` UTF-8 không BOM → PS5.1 đọc ANSI | **Viết script toàn ASCII** (English/dấu-không-tone), hoặc lưu UTF-8 **with BOM** |
| O2 | `New-Partition: Not enough available capacity` | Xin 8GB trên USB 7.3GB | `-UseMaximumSize` khi `Size -le 32GB`; chỉ cố định 8GB khi >32GB |
| O3 | `WriteAllText: Access denied` ghi grub.cfg | File copy từ ISO giữ attribute Read-only | `Set-ItemProperty -Name IsReadOnly -Value $false` trước khi ghi |
| O4 | USB copy-file boot ra Windows | Máy **Legacy BIOS** — FAT32 file-copy không có boot sector; chỉ UEFI boot được | **Rufus "ISO Image mode"** (extract FAT32 + syslinux đúng version) — boot được cả Legacy lẫn UEFI, và FAT32 vẫn ghi được |
| O5 | `Error reading Release file` trên USB raw-write | MBR isohybrid có partition type `0x00` → Windows tưởng "trống" → `New-Partition` **đè FAT32 lên vùng ISO** → corrupt | KHÔNG raw-write ISO + tạo partition phụ trên Windows. Dùng Rufus ISO mode (O4) |
| O6 | `Network autoconfiguration failed` (DHCP) | (a) NIC không có trong installer, (b) không cấp mạng | **Cáp LAN = chuẩn vàng.** NIC onboard nào cũng được d-i hỗ trợ |
| O7 | USB WiFi Tenda không chạy trên Linux | Chipset **AIC8800** (VID_A69C) — không có driver kernel; thêm modeswitch cũng không cứu | Check VID:PID trước khi quyết định đường mạng. Chỉ dùng adapter MT7601/rt2800/RTL8188 hoặc Ethernet |
| O8 | USB tethering Android không nhận | **Cáp chỉ-sạc** (không có dây data) — 2 cáp đều hỏng | Test cable bằng cách cắm vào máy khác: phải hiện MTP/device. Tethering là fallback, không phải plan A |
| O9 | `Failed to partition: free space too small` | Preseed `init_automatically_partition biggest_free` nhưng disk **kín Windows** | `partman/early_command` tự detect ổ nội + `method regular` + `choose_recipe atomic` = **wipe toàn disk** trên mọi máy |
| O10 | `partman-auto/disk` cần device name cụ thể | `/dev/sda` vs `nvme0n1` vs `mmcblk0` tuỳ máy | early_command: lấy device mount `/cdrom` (USB cài) → `list-devices disk` chọn cái đầu **khác USB** |
| O11 | `$` trong preseed bị PowerShell interpolate | Here-string `@"..."@` expand biến | Dùng single-quoted here-string `@'...'@` + `-replace '@SSHPUB@'` |
| O12 | USB không được gán drive letter | Windows đôi khi không mount partition | `.NET [IO.File]` với path `\\?\Volume{guid}\` — ghi được không cần letter, không cần admin |
| O13 | `set: pipefail: invalid option` khi chạy .sh trên Linux | File scp từ Windows mang CRLF | `find -exec sed -i 's/\r$//'` toàn bộ script sau khi đẩy lên host |
| O14 | `apt: Unable to locate docker-compose-v2` | Debian 13 đổi tên gói | `docker-compose` (đã là v2). Script nên `apt-get install docker-compose` |
| O15 | Compose thiếu file mount | `docker-compose.demo.yml` trỏ `../../deploy/gateway/` + `../../nginx/` | Đẩy **3 thư mục giữ nguyên layout**: `deploy/demo`, `deploy/gateway`, `nginx` |
| O16 | `Permission denied` SSH sau cài | Mặc định ssh thử key khác / chỉ có 1 key đúng | Luôn `ssh -i <key>` tường minh; preseed nhúng pubkey qua `late_command` (không phụ thuộc file ngoài) |
| O17 | Menu "Access the installer using a braille display" | Dòng đầu menu advanced | User dễ chọn nhầm — hướng dẫn chọn đúng "Install" |
| O18 | `Preconfiguring packages` + install chậm | HDD cũ + netinst tải package qua mạng | Bình thường ~20-30 phút; khuyến nghị mirror gần (`deb.debian.org` hoặc mirror VN) |
| O20 | mediamtx mount `not a directory` | Host thiếu `config/mediamtx.yml` → Docker tự tạo **directory** rỗng tại mount source (root-owned) → scp file lên bị Permission denied | `sudo rm -rf` dir rỗng + `chown` lại rồi scp file. Bài học: kiểm tra file tồn tại TRƯỚC `compose up` (bind-mount file) |

| O19 | Metering `/grants` → 403 "Admin caller required" | `METERING_ADMIN=sysadmin` (thiếu `:key`) — `SeedBootstrapCallerValue` parse `pair.IndexOf(':')`, không có `:` → skip → caller seed non-admin qua `METERING_CALLERS` | `.env.demo` phải ghi `METERING_ADMIN=sysadmin:<key>`; caller đã seed non-admin thì `UPDATE CallerKeys SET IsAdmin=1` hoặc xóa row + restart để reseed |
| O20 | KhachLink manifest/head-meta/icons → 504 timeout + storefront "Không tìm thấy cửa hàng" | (a) `khachlink-nginx` bake `$icon_gw = https://api2.khachvip.online` (prod) — khi prod VPS chết, mọi proxy call ra prod timeout; (b) `wwwroot/appsettings.json` bake prod URLs (`Gateway.BaseUrl`, `Voice.*`, `OwnerPortalUrl`) → WASM gọi api2 prod | Mount `deploy/demo/khachlink-nginx.demo.conf` (`$icon_gw → http://gateway:80` + `demo.timlathay.com ∈ $is_directory → directory:8080`) và `khachlink-appsettings.demo.json` vào `/usr/share/nginx/html/appsettings.json` — không rebuild image |
| O21 | Link từ Directory → storefront → 404 | (a) `KhachLink__DefaultDomain=demo.timlathay.com` trỏ về Directory SSR (không có `/store` route); (b) tenants `Settings_Slug=NULL` → `/store/` rỗng; (c) tenant không có `KhachLinkInstance` → fallback domain; (d) gateway thiếu `KhachLink__BaseUrl`/`ExternalUrls__KhachLink` → code fallback hardcode `khachvip.online` | env directory → `KhachLink__DefaultDomain=<commerce host>`; UPDATE `Settings_Slug` mọi tenant; insert instance row + tunnel ingress + `route dns` per domain riêng (hoặc share host qua `/store/{slug}`); gateway env += `KhachLink__BaseUrl`+`ExternalUrls__KhachLink` |
| O22 | Env var nhận giá trị rác `# comment` | `.env.demo` inline comment sau `KEY=` rỗng — compose env_file nuốt comment vào value (key non-empty thì strip đúng, empty thì KHÔNG). `DevToken__Secret` nhận `"# CHỈ set..."` → **dev-token endpoint SỐNG trái governance**; `Brevo__ApiKey` nhận `"# trống..."` | Comments BẮT BUỘC trên dòng riêng — đã fix `.env.demo` host + `env.demo.example` (header note) |
| O23 | Order status ShopERP→KhachLink chỉ sync khi refresh (không realtime) | `RealtimeEndpointUrls.DeriveGatewayBaseUrl`: custom domain → **same-origin** `/hubs/*`, kỳ vọng nginx proxy sang Gateway (như `vanan.multivps.conf.template`). Demo `khachlink-nginx.demo.conf` thiếu `location /api/` + `location ~ ^/(orderHub|kitchenhub\|hubs/)` → negotiate 405 → `OrderStatusUpdated` push chết → chỉ còn polling 15s | Đã thêm 2 location vào `khachlink-nginx.demo.conf` proxy `$icon_gw` (WS headers set global). Bonus fix: same-origin `/api/*` (metering beacon 405→400) |
| O24 | Passkey (vân tay/khuôn mặt) login lỗi "Không thể bắt đầu đăng nhập" | ATRS `Atrs:WebAuthn:Origins` allowlist chỉ có prod origins (`*.timlathay.com` apex, `*.khachvip.online`) → `passkey/login/begin` → 400 "Origin không nằm trong allowlist" cho mọi `*-demo.timlathay.com` | env atrs += `Atrs__WebAuthn__Origins__0..N=<demo hosts>` (bind section là `Atrs:WebAuthn` KHÔNG phải `WebAuthn` — Program.cs:34). `DeriveRpId` client → `timlathay.com` khớp RpId sẵn |
| O25 | Pull-based dev deploy (`:dev` tag) không pickup | `dev` là mutable tag → `docker compose up` không recreate nếu digest remote đổi mà tag giống; `dev-watch.sh` so digest + `pull` TRƯỚC `up -d` | Luôn `pull` trước `up -d` với `IMAGE_TAG=dev`; sha tag (`dev-<sha>`) cho trace/rollback. Nếu dev-watch lỗi auth → `docker login ghcr.io` lại bằng PAT `read:packages` |
| O26 | `dev` ≠ `develop` trong CI triggers | Branch phải tên **`develop`** — `cd-dev.yml` chỉ trigger trên `push: [develop]`; image tag là `dev`. Đặt nhầm `dev`/`development` → workflow không chạy | Flow: `feature/*` → merge `develop` → cd-dev build `:dev` → dev-watch pull. PR `develop`→`main` khi ổn → cd-multivps (prod) nguyên vẹn |
| O27 | Public URL 502 dai dẳng sau `compose up --no-deps` dù container healthy | Demo nginx `proxy_pass http://<svc>:80` resolve hostname **1 lần lúc nginx start**, cache IP cũ — container recreate = IP mới = upstream chết | `docker exec demo-nginx-1 nginx -s reload` sau MỌI recreate service được proxy (đã tích hợp trong `dev-watch.sh` + `dev-otp-window.sh`; `dev-deploy.sh` cũng nên reload sau artifact-mount) |

## 2. FLOW ĐÃ VERIFY (1 máy) — "v3"

```
[Windows PC]                                    [Target PC]
1. Tải debian-*-amd64-netinst.iso (official, firmware đã tích hợp)
2. Rufus 4.x → "ISO Image mode" → FAT32 + syslinux legacy          ─┐
3. make-demo-usb.ps1 (no admin): ghi preseed.cfg + patch *.cfg     ─┤ 1 USB
   → auto=true priority=critical file=/cdrom/preseed.cfg           ─┘
4. Cắm USB + CÁP LAN → boot menu → "Install" → Enter
5. d-i: DHCP → đọc preseed → early_command chọn ổ nội (≠ USB)
   → wipe toàn disk → cài base+ssh → late_command: ssh key + sudo
6. Reboot → rút USB → login console sẵn sàng
7. Agent: nmap/dns tìm host → ssh -i key → setup-host.sh → .env → compose up
```

Điểm BẮT BUỘC để "bất kể PC/laptop":
- **Cáp LAN** trong suốt lần cài (không phụ thuộc WiFi adapter nào cả)
- `early_command` auto-pick disk nội → ổ NVMe/SATA/eMMC đều tự đúng
- Preseed nhúng SSH key inline trong `late_command` → không cần file phụ
- `netcfg/choose_interface auto` + DHCP — mọi topology mạng đều xử lý

## 3. SCALE → hàng trăm máy: 3 kiến trúc

### A. PXE netboot (KHUYẾN NGHỊ cho >20 máy/site)

Không cần USB nữa. 1 máy làm PXE server trong LAN:

```
dnsmasq (DHCP-proxy + TFTP) → iPXE/netboot → d-i kernel+initrd
                                    ↓
                        preseed.cfg serve qua HTTP
                                    ↓
                        auto-install như trên
```

- HP/cũ: BIOS → bật "Network/PXE boot" (F10 → Advanced → Boot Options)
- Mỗi máy: cắm LAN → bật nguồn → tự cài → tự đăng ký
- Setup 1 lần/site, cài N máy song song
- Components: `dnsmasq` + `debian-installer netboot.tar.gz` + `nginx` (serve preseed) — tất cả script hoá được trong 1 container

### B. Golden image (clone) — nhanh nhất per-machine

```
Golden: cài 1 máy chuẩn (Debian + docker + images đã pull sẵn + firstboot.service)
   ↓ dd/Clonezilla/Fog capture
Phân phối: boot Clonezilla từ USB/PXE → restore image ~10 phút/máy
   ↓
firstboot.service (chạy 1 lần, tự xoá):
   - regen: hostname vanan-demo-XXXX (từ MAC/serial)
   - regen SHOP_INSTANCE_ID / SHOPERP_TENANT_ID / secrets → viết .env.demo
   - regen machine-id, ssh host keys, expand rootfs
   - register về registry: POST {serial, ip, mac, version}
```

Ưu: image đã có docker images → khỏi pull 2GB/máy; ~10 phút/máy.
Nhược: cần khử identity (machine-id, keys, GUID) — quên = trùng tenant/shop ID!

### C. USB flow hiện tại (v3) — OK cho ≤~10 máy/lần

Làm sẵn N cái USB giống nhau (Rufus + script) → N người/N lượt cài song song.
Bottleneck: thao tác tay ở boot menu mỗi máy (~30 giây).

### Khuyến nghị

- Cùng site nhiều máy + có LAN switch → **A (PXE)** hoặc **B (Fog)**.
- Máy rải rác nhiều nhà/site → **C (USB)** + gửi USB sẵn làm.
- Luôn kèm **firstboot self-registration**: sau cài, máy tự POST serial+IP
  về endpoint registry → ops biết máy nào online mà không cần quét LAN.

## 4. FIRST-BOOT SELF-REGISTRATION (bắt buộc cho scale)

Systemd oneshot chạy lần boot đầu, ghi vào `/etc/systemd/system/firstboot.service`
(đặt bằng preseed `late_command` hoặc trong golden image):

```ini
[Unit]
Description=vanan-demo firstboot provisioning
After=network-online.target
Wants=network-online.target
ConditionPathExists=!/var/lib/vanan-firstboot-done

[Service]
Type=oneshot
ExecStart=/opt/vanan-demo/firstboot.sh
ExecStartPost=/bin/touch /var/lib/vanan-firstboot-done

[Install]
WantedBy=multi-user.target
```

`firstboot.sh` việc chính: hostname từ serial, `docker login` (PAT deploy
read-only), pull compose, `up -d`, `curl -X POST https://api2-demo.../register`
(serial, MAC, IP, hostname, image digest). Xem `firstboot.sh` kèm theo.

## 5. CHECKLIST AN TOÀN (đọc trước khi nhân bản)

- [ ] Secrets trong `.env.demo` **sinh mới mỗi máy** — không clone từ image
      (uuidgen SHOP_INSTANCE_ID + SHOPERP_TENANT_ID, rand password)
- [ ] KHÔNG nhúng `.env.demo`/`cloudflared/*.json` vào golden image — chỉ template
- [ ] GHCR dùng PAT `read:packages` tối thiểu, rotate định kỳ
- [ ] ufw: SSH chỉ từ LAN; public chỉ qua cloudflared outbound
- [ ] Swap: `no_swap` + `zram PERCENT=50` đã đủ cho 4GB; máy ≥8GB có thể giữ swap
- [ ] Serial/hostname unique: `vanan-demo-<dmidecode -s system-serial-number>`
      hoặc hash MAC eth0 — tránh trùng ShopInstance

## 4. MIN-SPEC ĐO THỰC TẾ — FULL PROD-PARITY STACK (2026-12-19)

16 containers (toàn bộ deploy_set prod trừ edge-specific) trên HP 4GB/70GB HDD/Debian 13:

| Nhóm | Services | RAM working-set |
|---|---|---|
| .NET lõi | shoperp 338MB · gateway 259MB · metering 61MB · tenantai 79MB · atrs 89MB · voice 56MB · directory 34MB · crawler 26MB | ~940MB |
| Infra | postgres 59MB · tenantai-pg 42MB · redis 9MB · nats 9MB · nginx×2 ~9MB · tunnel 23MB · mediamtx 8MB | ~160MB |
| **Tổng** | **16 containers** | **~1.1GB idle** |

`free -h` lúc full stack: used 1.7GB / available 2.0GB / zram 5.7GB chưa đụng.

**Kết luận min-spec:** 4GB RAM chạy được FULL hệ thống ở idle+nhẹ; rủi ro duy nhất là **burst lúc start/migration** (.NET spike 400-500MB/service) → luôn stagger `compose up` hoặc chấp nhận vài container chậm healthy. 2GB RAM + zram lớn có thể chạy nhưng sẽ thrashing. Khuyến nghị thực địa: **4GB = min-spec demo full stack**; 8GB nếu muốn headroom cho load test.
