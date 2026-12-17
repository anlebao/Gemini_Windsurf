# timlathay.com DNS: Mắt Bão → Cloudflare (cho demo laptop + tunnel)

> **⚠️ ĐÂY LÀ THAO TÁC TRÊN DOMAIN PROD** — sai sót = mất website/email prod.
> Registrar vẫn Mắt Bão — chỉ đổi DNS hosting (nameserver) sang Cloudflare free.
> Rollback = trỏ NS về `ns1.matbao.com` + `ns2.matbao.com`.

## 1. Inventory records hiện có (VERIFIED 2026-12-17 qua query)

**PHẢI copy hết sang CF trước khi đổi NS:**

| Type | Name | Value | Proxy |
|---|---|---|---|
| A | `timlathay.com` | `136.85.94.119` (GCP gateway) | **DNS only** |
| A | `*` (wildcard) | `136.85.94.119` | **DNS only** — bắt mọi tenant storefront |
| A | `live` | `34.142.181.60` (vanan-live) | **DNS only** — RTMP :1935 đi thẳng, proxy CF sẽ phá livestream |
| CNAME | `mail` | `pro66.emailserver.vn` | DNS only |
| CNAME | `webmail` | `pro66.emailserver.vn` | DNS only |
| CNAME | `autodiscover` | `pro66.emailserver.vn` | DNS only |
| MX | `timlathay.com` | `pro66.emailserver.vn` (pri 10) | — |
| TXT | `timlathay.com` | `v=spf1 mx include:emailserver.vn -all` | — |

**Phải verify thủ công trong Mắt Bão panel** (DNS query không enumerate được):
- [ ] TXT khác: DKIM (`*._domainkey`), DMARC (`_dmarc`), verification records (Google/FB)
- [ ] SRV / CAA records
- [ ] CNAME khác ngoài mail/webmail/autodiscover

**Tất cả records phải để "DNS only" (grey cloud)** — KHÔNG bật proxy (orange). Lý do: GCP gateway tự terminate TLS bằng certbot; proxy CF sẽ đổi cert chain + phá RTMP/livestream + đổi source IP.

## 2. Các bước thực hiện

```text
[ ] 2.1  CF dashboard → Add site → timlathay.com (Free plan) → nhận 2 NS names
         (dạng xxx.ns.cloudflare.com)
[ ] 2.2  Import records bảng §1 vào CF (Add record tay hoặc API — mọi record grey-cloud)
[ ] 2.3  Verify TRƯỚC khi đổi NS: dig @<cf-ns> timlathay.com + từng record —
         CF trả đúng IP y như Mắt Bão
[ ] 2.4  Hạ rủi ro: chụp màn hình / export zone Mắt Bão (backup evidence)
[ ] 2.5  Mắt Bão panel → đổi nameserver timlathay.com → 2 CF nameservers
[ ] 2.6  Propagation ~5–30ph → verify từ ngoài:
         dig timlathay.com (NS = cloudflare) · api2 vẫn 136.85.94.119
         curl https://timlathay.com · test gửi email nhận được (MX intact)
[ ] 2.7  CF → Zero Trust → Networks → Tunnels → Create tunnel (cloudflared)
         → copy token → CF_TUNNEL_TOKEN
[ ] 2.8  Tunnel → Public Hostnames → thêm:
         *.demo.timlathay.com  → http://nginx:80
         demo.timlathay.com    → http://nginx:80   (apex demo, optional)
         (CF tự tạo CNAME → <tunnel-id>.cfargotunnel.com — proxied)
[ ] 2.9  Laptop: CF_TUNNEL_TOKEN vào .env.demo → compose up -d
[ ] 2.10 Verify demo: curl https://api2.demo.timlathay.com/health
```

## 3. Xung đột wildcard cần biết

- `*.timlathay.com` A → GCP (giữ nguyên) vs `*.demo.timlathay.com` CNAME → tunnel.
  Record `*.demo` **cụ thể hơn** `*` → CF route đúng vào tunnel, `*.timlathay.com`
  khác vẫn về GCP. CF sẽ cảnh báo khi tạo — chấp nhận.
- `demo.timlathay.com` apex demo: nếu tạo A `demo` → đụng wildcard `*` cũng OK
  (explicit thắng wildcard).

## 4. Rollback

Mắt Bão panel → NS về `ns1.matbao.com` + `ns2.matbao.com` → propagation 5–30ph.
Records ở Mắt Bão zone KHÔNG mất khi đổi NS — zone file gốc vẫn đó.

## 5. Sau migrate — laptop không cần gì thêm

TLS terminate ở CF edge → laptop nginx HTTP-only (đã cấu hình sẵn trong
`docker-compose.demo.yml`). Không cần certbot, không cần WG, không cần VPS.
