# TASK CARD PU1 — CAPACITY GATE (điều kiện tiên quyết)

> Status: ⬜ TODO · SRS: FR-PU1 · Audit: M1
> Bài toán: `vanan-live` e2-small — con số "~150-200 viewer direct" là ƯỚC TÍNH chưa đo. Kéo traffic thành công mà node gãy = worst first impression.
> Phương án CHỐT (2026-12-01): **đo trước → resize → CDN khi cần** — impact tối thiểu thay vì move DNS zone sang Cloudflare.

---

## 1. MỤC TIÊU

Biết **con số thật** của node hiện tại, nâng capacity tới ≥500 viewer đồng thời với impact tối thiểu. CDN là bước scale, không bắt buộc trước pilot nếu resize đã đủ.

**KHÔNG làm:** move zone `timlathay.com` sang CF · transcode/360p · đổi mediamtx.

## 2. THIẾT KẾ — 3 bước tăng dần impact

### Bước 1 — Load test hiện trạng ($0, 1 buổi)

- Tool: `k6`/`vegeta`/script parallel từ nhiều client (hoặc 1 box ngoài VPC để đo đường WAN thật).
- Kịch bản: session live thật → N clients đồng thời pull `/hls/{id}/index.m3u8` + segments liên tục (giả lập viewer thật — m3u8 poll ~2s + segment fetch).
- Đo: error rate, p95 latency segment, origin CPU/bandwidth tại điểm gãy.
- Nhớ: mediamtx remuxing = per-stream không per-viewer; nginx static serve rẻ → nghi nút cổ chai là NIC egress (e2-small burst ~2Gbps theo spec GCP).

### Bước 2 — Resize (nếu Bước 1 < ~300-500 viewer)

```
gcloud compute instances stop vanan-live --zone asia-southeast1-b
gcloud compute instances set-machine-type vanan-live --machine-type e2-medium --zone asia-southeast1-b
gcloud compute instances start vanan-live --zone asia-southeast1-b
```

- +~$13.6/tháng · downtime ~1-2 phút · zero thay đổi DNS/code/cert.
- e2-medium egress ~2Gbps sustained → ~600-1300 viewer @1500kbps.
- Verify sau resize: containers auto-start (`restart: unless-stopped`) + sweep `livestream-infra-sweep.mjs` pass.

### Bước 3 — CDN khi cần >~1000 viewer (BunnyCDN, KHÔNG move zone)

- **BunnyCDN pull zone**: `live.timlathay.com` CNAME → `{zone}.b-cdn.net` tại matbao (**chỉ đổi 1 record — zone không move**, khác CF Free bắt move zone).
- Thêm records: `origin-live.timlathay.com` A → IP VPS (Bunny pull từ đây) + `rtmp.timlathay.com` A → IP (ingest tách vì CDN không proxy :1935).
- Cache rules: `.ts/.m4s/.aac` edge TTL ~30s; `.m3u8` + query `*_HLS_*` bypass (LL-HLS blocking reload sẽ gãy nếu cache).
- SSL: Bunny free Let's Encrypt cho custom hostname.
- Chi phí: ~$0.01/GB → 1.4TB/tháng ≈ $14 · 5.4TB ≈ $54.

### Option phương án dự phòng (ghi để sau)

- Cloudflare Free move zone ($0/tháng nhưng phải recreate toàn bộ DNS records) — chỉ khi scale ổn định + muốn $0 dài hạn.
- CF partial/CNAME-only = Business $200/tháng — loại.

## 3. FILES/ARTIFACT

- Bước 1: `6_Testing/rv-scripts/livestream-capacity-test.{mjs|k6.js}` (load script)
- Bước 2: gcloud commands (không file) + update docs
- Bước 3: DNS records matbao · sweep += `cf-cache-status`/CDN checks · `LivestreamOptions.IngestBaseUrl` đổi `rtmp.timlathay.com` nếu đổi hostname publish + `livestream-guide.md`/`livestream-architecture.md`
- Docs: cập nhật `livestream-architecture.md` §2 topology + ops lessons (con số capacity ĐO ĐƯỢC thay ước tính)

## 4. ACCEPTANCE CRITERIA

- [ ] AC1 Load test có số đo: error rate/p95/origin NIC tại N viewer mô phỏng (ghi vào docs)
- [ ] AC2 Sau bước áp dụng: capacity ≥500 viewer (synthetic) với error <1%
- [ ] AC3 Playback E2E không đổi: hls.js play, latency không tăng >1s
- [ ] AC4 RTMP :1935 vẫn publish được (tách DNS-only nếu dùng CDN)
- [ ] AC5 Nếu CDN: `.ts` cache HIT; `.m3u8`+`_HLS_*` KHÔNG cache; sweep pass

## 5. RỦI RO

- Đo sai (test từ LAN/idc gần) → phỏng đoán lạc quan → test từ ngoài internet thật
- Resize restart → mediamtx/nginx phải tự bật (`restart: unless-stopped` — đã có); verify sweep sau reboot
- Bunny `.m3u8` bị cache → viewer thấy stream treo → AC5 bắt buộc

## 6. RV

- Layer 2: sweep + capacity script trên prod sau mỗi bước
- Layer 4: seller publish → N viewer thật play đồng thời (pilot)
