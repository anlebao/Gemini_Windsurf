# TASK CARD PU1 — CDN & CAPACITY GATE (điều kiện tiên quyết)

> Status: ⬜ TODO · SRS: FR-PU1 · Audit: M1
> Bài toán: `vanan-live` e2-small ~150-200 viewer direct — kéo traffic thành công = crash node = worst first impression. CDN cache HLS segments → capacity gần như vô hạn.
> Phạm vi: OPS/infra only — KHÔNG đổi code app.

---

## 1. MỤC TIÊU

`live.timlathay.com` đặt sau CDN; `.ts`/`.m4s` segments được cache tại edge; `.m3u8` near-realtime (≤2s). Verify bằng số: ≥500 viewer mô phỏng không làm origin quá tải.

**KHÔNG làm:** transcode/360p ladder · đổi mediamtx · đổi TLS origin.

## 2. THIẾT KẾ

### 2.1 Cloudflare approach (Q5 — khuyến nghị)

- `live.timlathay.com` hiện DNS A-record trên matbao → chuyển DNS zone hoặc dùng CNAME setup qua CF partner/hosting — **quyết định thực tế: nếu không muốn move cả zone `timlathay.com` sang CF, dùng subdomain riêng `cdn-live.timlathay.com` trên CF** (zone riêng hoặc CF for SaaS). Chốt ở kickoff.
- Cache rules: `Cache Everything` cho `*.ts`,`*.m4s`,`*.aac`,`*.mp4` + Edge TTL ~30s (segment live chỉ cần cache ngắn vẫn offload 90%+ requests); `.m3u8` → `Cache Level: Bypass` hoặc TTL 2s.
- Origin giữ nguyên nginx:443 → cert origin vẫn certbot (CF SSL mode = Full Strict).
- LL-HLS caveat: `.m3u8`/`_HLS_msn`/`_HLS_part` blocking reload requests (`blocking playlist reload`) PHẢI bypass cache — CF cache chúng sẽ phá low-latency. Rule: bypass query `*_HLS_*` + `.m3u8`.

### 2.2 Capacity verify

- Trước: đo baseline = curl loop N parallel `/hls/{id}/index.m3u8` + segment fetch → xem origin hit ratio.
- Sau CDN: repeat → CF `Cf-Cache-Status: HIT` trên segments; origin bandwidth ≈ flat khi tăng số request.
- Ngưỡng pass: origin rps cho segments ≈ 1× mỗi TTL window (không scale theo viewer).

## 3. FILES/ARTIFACT

- Sửa: DNS matbao (hoặc zone CF) · nginx conf không đổi (CF terminate TLS→ origin HTTPS) · `6_Testing/rv-scripts/livestream-infra-sweep.mjs` += check `Cf-Cache-Status` header + `.m3u8` không cache.
- Docs: `livestream-architecture.md` §2 topology += CDN layer; ops lessons.

## 4. ACCEPTANCE CRITERIA

- [ ] AC1 `curl -I https://live.timlathay.com/hls/{id}/seg.ts` → `cf-cache-status` HIT sau 2 requests
- [ ] AC2 `.m3u8` + `?_HLS_msn=` KHÔNG bị cache (cf-cache-status MISS/BYPASS/DYNAMIC)
- [ ] AC3 Playback E2E không đổi: hls.js vẫn play, latency không tăng >1s
- [ ] AC4 RTMP :1935 KHÔNG đi qua CF (raw TCP — CF không proxy port này; giữ DNS-only cho RTMP record hoặc publish qua IP riêng) — **verify seller vẫn publish được**
- [ ] AC5 Sweep script pass với CDN checks mới

## 5. RỦI RO

- CF proxy che port 1935 → cần tách record: `live.timlathay.com` (CF, :443) vs `rtmp.timlathay.com` hoặc IP trực tiếp (DNS-only) cho ingest — **cập nhật IngestBaseUrl nếu đổi hostname publish**.
- `.m3u8` bị cache → viewer thấy stream treo → phải test AC2 kỹ.

## 6. RV

- Layer 2: sweep mở rộng (cache-status, m3u8 bypass, RTMP port open)
- Layer 4: seller publish → viewer qua CF domain play OK
