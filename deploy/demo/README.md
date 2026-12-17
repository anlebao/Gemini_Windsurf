# Demo Laptop Stack — Vạn An trên 1 máy yếu (i3/4GB/HDD/WiFi)

> **Mục đích:** demo 1–3 tenant. KHÔNG phải prod — không migrate data thật, không chạy đủ 10 services.
> Domain: `*.demo.khachvip.online` (GoDaddy DNS — prod `khachvip.online` trên GCP **không đụng**).

## Kiến trúc public (laptop sau CGNAT/WiFi → KHÔNG mở port)

```
internet ──TLS──> edge VPS (GCP e2-micro, public IP tĩnh)
   nginx :443 (certbot HTTP-01, 4 SANs) + WireGuard :51820/udp
        │ WG tunnel 10.201.0.0/24 (laptop outbound-only — không cần IP tĩnh, không port-forward)
        ▼
laptop nginx :80 (HTTP-only, template sẵn có) → vanan-net containers
```

- **Tại sao không Cloudflare Tunnel:** `khachvip.online` DNS ở GoDaddy, không phải CF zone — CF tunnel chỉ route được domain trên CF. (Service `tunnel` trong compose vẫn giữ dưới profile `cf` phòng khi đổi sang domain khác.)
- **TLS ở edge:** certbot HTTP-01 cho `api2/app2/www2/diemthuong2.demo.khachvip.online` — không cần wildcard, không cần GoDaddy plugin.
- **DNS:** `demo` + `*.demo` A record → edge IP, tạo bằng `edge/godaddy-dns.sh`.
- Tenant storefront phụ: dùng path `diemthuong2.demo.khachvip.online/store/{slug}` (wildcard cert HTTP-01 không issue được — thêm SANs sau nếu cần).

## Stack chạy gì / bỏ gì

| Chạy (9 containers, ~2.5GB cap) | Bỏ |
|---|---|
| postgres (mono — chứa cả accounting tables) · nats · redis · gateway 512m · shoperp 768m · khachlink 256m · metering 256m · nginx · (cloudflared optional profile) | seq ~800m · crawler · atrs · tenantai+pgvector · voice/coturn · live/mediamtx · directory · certbot laptop · wg-hub · accounting-pg riêng |

> **Bonus vs CF Tunnel:** edge VPS là VPS thật → nếu sau này cần demo voice/livestream, chạy coturn/mediamtx trên edge VPS là được (UDP/RTMP public OK). Cần nâng edge lên 2GB.

## Các bước dựng (thứ tự)

```bash
# 0. EDGE VPS (GCP e2-micro / Oracle free — Debian 12, public IP tĩnh)
sudo bash deploy/demo/edge/edge-setup.sh          # nginx + WG server + ufw
sudo certbot --nginx -d api2.demo.khachvip.online -d app2.demo.khachvip.online \
     -d www2.demo.khachvip.online -d diemthuong2.demo.khachvip.online \
     --agree-tos -m <email> --redirect --non-interactive

# 1. DNS — cần GODADDY_CREDS="<key>:<secret>" (GH secret GODADDY_API_KEY write-only)
export GODADDY_CREDS="..." && bash deploy/demo/edge/godaddy-dns.sh <EDGE_PUBLIC_IP>

# 2. LAPTOP (Debian 12 minimal, wipe OK)
sudo bash deploy/demo/setup-host.sh               # docker,zram,ufw,WG client,lid-ignore
# → điền /etc/wireguard/wg0.conf (edge pubkey + edge IP) → systemctl enable --now wg-quick@wg0
# → đưa laptop pubkey cho edge → uncomment [Peer] trong edge wg0.conf → restart wg-quick@wg0

# 3. Stack
docker login ghcr.io -u <github-user>
cp deploy/demo/env.demo.example deploy/demo/.env.demo   # điền secrets (openssl rand -hex 24 / uuidgen)
docker compose -f deploy/demo/docker-compose.demo.yml --env-file deploy/demo/.env.demo up -d
```

## Verify

```bash
ping 10.201.0.1                                    # WG laptop→edge
docker ps                                          # 9 containers healthy
curl -H 'Host: api2.demo.khachvip.online' http://127.0.0.1/health
curl https://api2.demo.khachvip.online/health      # end-to-end qua edge
curl https://app2.demo.khachvip.online/            # ShopERP
curl https://diemthuong2.demo.khachvip.online/     # KhachLink PWA
```

## Seed 1–3 tenant

- Tenant đầu tiên tự seed (`Seed__TenantId`) → login `app2.` = `SHOPERP_OWNER_USERNAME/PASSWORD`.
- `SHOP_INSTANCE_ID` cố định — gateway auto-tạo ShopInstance + gán tenant khi startup.
- Login khách (customer): Google OAuth **không chạy** trên demo domain → username/password + DevToken (`DEV_TOKEN_SECRET` chỉ set trong demo window — governance).

## Vận hành

- **Update image:** `... pull && up -d` (laptop không vào cd-multivps.yml).
- **Backup:** pg_dump + `tar` `shoperp_data` (DP keys — mất = toàn bộ customer login lại).
- **Logs:** không có Seq → `docker logs <svc> -f`.
- **Demo nội bộ khi mất internet:** laptop vẫn phục vụ LAN — truy cập `http://<laptop-LAN-IP>` kèm host phù hợp (hoặc sửa hosts file máy trình diễn trỏ api2./app2. → LAN IP).

## Known limits (chấp nhận cho demo)

- RAM 4GB + HDD → tránh >5 tab POS đồng thời (swap giật).
- Không voice/video call, livestream, AI chat (đã cắt — edge VPS có thể bổ sung coturn/mediamtx nếu bắt buộc).
- Email OTP off (Brevo trống) → dùng DevToken.
- ATRS absent → `Atrs__BaseUrl` → `127.0.0.1:9`, lỗi sync trong log là benign.
- Edge VPS ~$6–7/tháng (GCP e2-micro) hoặc $0 (Oracle Always Free); xóa sau khi hết nhu cầu.
