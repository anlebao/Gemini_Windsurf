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

## 2. Các bước thực hiện — STAN 2026-12-19

```text
[x] 2.1  CF dashboard → Add site → timlathay.com (Free plan)
         → NS: adel.ns.cloudflare.com + pete.ns.cloudflare.com
[x] 2.2  Import records → CF scan znalazł 11/11 (w tym wildcard * + SRV
         _autodiscover._tcp + MX + SPF TXT). Wszystkie ustawione "DNS only"
         (grey cloud) — zgodne z §1 (dodatkowo: autoconfig CNAME znalazł się w scan).
[ ] 2.3  Verify TRƯỚC khi đổi NS: dig @adel.ns.cloudflare.com timlathay.com
         + từny record — CF trả IP jak Mắt Bão
[ ] 2.4  Hạ rủi ro: chụp màn hình / export zone Mắt Bão (backup evidence)
[ ] 2.5  Mắt Bão panel → đổi nameserver timlathay.com → adel + pete   [USER]
[ ] 2.6  Propagation ~5–30ph → verify từ ngoài:
         dig timlathay.com (NS = cloudflare) · api2 vẫn 136.85.94.119
         curl https://timlathay.com · test email (MX intact)
[x] 2.5  Mắt Bão → NS đổi → adel + pete — PROPAGATION xong ngay (~2ph),
         verified qua 8.8.8.8 + 1.1.1.1; prod records resolve đúng
[x] 2.6  timlathay.com → 136.85.94.119 · live → 34.142.181.60 · MX intact
[x] 2.7  Tunel: LOKALNIE zarządzany (bez Zero Trust — ZT Free wymaga karty).
         cloudflared tunnel login → tunnel create vanan-demo
         = b5233171-26ed-4218-91fa-b4fb9a55b850
         cert.pem + creds w ~/.cloudflared (kopia creds → deploy/demo/cloudflared/)
[x] 2.8  DNS routes (CNAME → <id>.cfargotunnel.com, proxied):
         ⚠️ PHÁT HIỆN: CF Free Universal SSL chỉ cover *.timlathay.com (1 cấp)
         → api2.demo.timlathay.com (cấp-2) KHÔNG có cert (TLS handshake fail).
         Đã bỏ *.demo → routes mới cấp-1:
         api2-demo / app2-demo / www2-demo / diemthuong2-demo .timlathay.com
         + demo.timlathay.com (apex, vào được vì khớp *.timlathay.com)
         → tất cả → http://nginx:80 (ingress: cloudflared/config.yml)
         Verify TLS: cả 4 names trả 530 = handshake OK, tunnel chưa connect ✓
[ ] 2.9  Laptop: katalog deploy/demo/cloudflared/ (config.yml + <id>.json)
         → compose up -d → service 'tunnel' startuje sam
[ ] 2.10 Verify demo: curl https://api2-demo.timlathay.com/health
```

## 2b. Quyết định naming (2026-12-19)

`api2-demo.timlathay.com` thay `api2.demo.timlathay.com` — lý do:
CF Free Universal SSL = `timlathay.com` + `*.timlathay.com` (1 cấp wildcard).
Subdomain cấp-2 (`*.demo.timlathay.com`) cần Advanced Cert Manager ($10/th).
Names mới là label duy nhất → khớp wildcard cert, $0, không đụng prod
(prod wildcard *.timlathay.com → GCP vẫn intact; các name `*-demo` là mới, không collision).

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
