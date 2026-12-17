# Demo Laptop Stack — Vạn An trên 1 máy yếu (i3/4GB/HDD/WiFi)

> **Mục đích:** demo 1–3 tenant. KHÔNG phải prod — không migrate data thật, không chạy đủ 10 services.
> Public qua **Cloudflare Tunnel** (outbound-only): không cần IP tĩnh, chịu được CGNAT/WiFi đổi IP, TLS ở CF edge → bỏ certbot.

## Stack chạy gì / bỏ gì

| Chạy (9 containers, ~2.5GB cap) | Bỏ (tiết kiệm RAM / không qua được tunnel) |
|---|---|
| postgres (mono — chứa cả accounting tables) · nats · redis · gateway 512m · shoperp 768m · khachlink 256m · metering 256m · nginx · cloudflared | seq ~800m · crawler · atrs · tenantai+pgvector · **voice/coturn** (TURN cần UDP public — CF Tunnel không đi UDP) · **live/mediamtx** (RTMP) · directory · certbot · wg-hub · accounting-pg riêng |

Hostnames (giữ pattern prod): `api2.${VANAN_DOMAIN}` → gateway · `app2.`/`www2.` → shoperp · `diemthuong2.` → khachlink · `app2./admin/metering/api/` → metering.

## Prereq

1. Debian 12 minimal trên laptop (wipe OK — xem `setup-host.sh`), repo cloned, `docker login ghcr.io` (PAT read:packages).
2. **Domain demo trên Cloudflare DNS** (KHÔNG đụng DNS prod `khachvip.online`/`timlathay.com`). Hoặc dùng quick-tunnel fallback bên dưới.
3. Cloudflare Zero Trust → Networks → Tunnels → **named tunnel**:
   - Copy token → `CF_TUNNEL_TOKEN` trong `.env.demo`
   - Public hostnames: `*.demo-domain` → `http://nginx:80` (và apex nếu cần)

## Chạy

```bash
sudo bash deploy/demo/setup-host.sh            # 1 lần: docker, zram, ufw, lid-ignore
cp deploy/demo/env.demo.example deploy/demo/.env.demo   # điền secrets (openssl rand -hex 24 / uuidgen)
docker compose -f deploy/demo/docker-compose.demo.yml --env-file deploy/demo/.env.demo up -d
```

## Verify

```bash
docker ps                                        # 9 containers healthy
curl -H 'Host: api2.demo-domain' http://127.0.0.1:8080/health     # local qua nginx
curl https://api2.demo-domain/health             # public qua CF tunnel
curl https://app2.demo-domain/                   # ShopERP
curl https://diemthuong2.demo-domain/            # KhachLink PWA
```

## Seed 1–3 tenant

- Tenant đầu tiên tự seed qua `Seed__TenantId`/`Seed__OwnerUsername` → login `app2.` bằng `SHOPERP_OWNER_USERNAME/PASSWORD`.
- Tenant 2–3: đăng ký thêm qua admin UI (hoặc self-serve onboard trên khachlink).
- `SHOP_INSTANCE_ID` cố định — gateway auto-tạo ShopInstance + gán tenant khi startup.
- Đăng nhập khách (customer): Google OAuth **không chạy** trên demo domain → dùng DevToken (`DEV_TOKEN_SECRET` set trong demo window rồi unset — governance).

## Fallback: quick-tunnel (không cần domain)

```bash
docker run --rm --network deploy-demo_vanan-net cloudflare/cloudflared \
  tunnel --url http://nginx:80
# → in ra https://<random>.trycloudflare.com — đổi mỗi lần restart
```
Lưu ý: nginx route theo Host header — trycloudflare URL không khớp `*.${VANAN_DOMAIN}` → cần VANAN_DOMAIN=<random>.trycloudflare.com hoặc thêm server_name. Chỉ hợp smoke test nhanh; demo thật nên dùng named tunnel.

## Vận hành

- **Update image:** `docker compose -f deploy/demo/docker-compose.demo.yml --env-file deploy/demo/.env.demo pull && up -d` (laptop không vào cd-multivps.yml).
- **Backup demo:** `docker exec <pg> pg_dump -U vanan_admin -Fc VanAnCoreHub > /opt/vanan-demo/demo.dump` + copy `shoperp_data` vol (DP keys!).
- **Demo xong / chuyển máy khác:** `tar` volumes → restore máy mới → chạy lại. DP keys mất = toàn bộ customer login lại.
- **Không có Seq:** xem log `docker logs <svc> --tail 100 -f`.

## Known limits (chấp nhận cho demo)

- RAM 4GB + HDD → chậm, tránh mở nhiều Blazor circuit cùng lúc (>5 tab POS đồng thời sẽ swap).
- Không voice/video call, không livestream (cần UDP/RTMP public — phải thêm VPS relay nếu bắt buộc demo).
- Không AI chat (tenantai cắt — nếu AI là điểm demo chính, bật lại và bỏ metering/khachlink để giải phóng RAM).
- Google OAuth + email OTP off → login username/password + DevToken.
- ATRS absent → `Atrs__BaseUrl` trỏ black-hole `127.0.0.1:9` — lỗi sync trong log là expected, benign.
- Single point of failure: máy tắt/wifi rớt = demo chết — pin cắm sẵn, WiFi powersave off (script đã làm).
