# SECURITY_ASSESSMENT.md

> Ngày: 2026-12-04 · Nguồn: firewall rules + compose + SSH spot-check + cell doc v1.7 · Phạm vi: threat surface hiện tại + controls cần cho cả 2 phương án

## 1. Attack surface hiện tại (VERIFIED)

| Surface | Trạng thái | Severity |
|---|---|---|
| SSH :22 | `default-allow-ssh` 0.0.0.0/0 — **world-open** (có thêm rule scoped admin-IPv6 + IAP nhưng default rule vẫn mở) | High |
| RDP :3389 | world-open, vô dụng trên Linux | Low (không listener) nhưng nên xóa |
| NATS :4222 | tag-gated, nhưng **no auth/TLS** — bất kỳ ai vào được VPC/tag đều pub/sub | High (lateral) |
| PG :5432 | internal-only ✓ — nhưng app dùng `vanan_admin` (superuser? unverified — SRS §6.4 vi phạm nếu đúng) | Medium |
| ATRS :5080 | world-open | Medium — cần review xem có cần public |
| Redis :6379 | host-exposed, VPC firewalled | Medium |
| Seq :5341 | tag-gated ✓ | OK |
| Voice :5070 + TURN | world-open — cần cho WebRTC | Accept |
| RTMP :1935 | world-open — cần cho ingest | Accept (hook_secret fail-closed) |
| Dev-token endpoint | 404 default (governance rule) | OK |
| Lab containers trên prod gateway | không nên tồn tại | Medium |
| Metering :5050 | internal, qua gateway path ✓ | OK |
| vanan-accounting | no ext IP, IAP-only ✓ | OK |

## 2. Findings vi phạm SRS §6

| SRS control | Hiện trạng | Gap |
|---|---|---|
| §6.4 Không dùng superuser trong app | `POSTGRES_USER=vanan_admin` — role quyền chưa verify | **OQ — check `pg_roles`** |
| §6.4 Tài khoản riêng từng service | 1 user chung cho gateway + shoperp | Vi phạm |
| §6.5 Secrets inventory | Secrets rải `.env.*` trên VPS + GH secrets + compose defaults (`2026@vanan` seed) | Vi phạm nhẹ — có convention nhưng default secrets trong repo |
| §6.3 Non-root/privileged | Chưa audit từng Dockerfile | OQ |
| §6.3 Pin image digest | `image: postgres:15-alpine`, `nats:2.10-alpine` — tag, không digest; app images pin `:SHA` qua CD ✓ | Part |
| Không mount docker socket | Chưa verify | OQ |
| NATS auth | None | **Vi phạm — cell doc §5.1 đã spec remediation** |
| PII data | Customer phone/email — PII-encrypted in DB (project_state); residency = GCP Singapore (§16.7 decided: data plane OK GCP) | OK theo decision |

## 3. Controls cho Private Cloud (nếu triển khai)

- Proxmox GUI: chỉ qua VPN/WireGuard, MFA, tài khoản cá nhân — SRS §6.1
- WireGuard là **single ingress duy nhất**; không mở port khác trên ISP router
- Backup repository: share read-only từ phía prod, quyền delete tách người
- Physical access: khóa phòng/host, BIOS password, full-disk encryption cho backup volume
- Monitoring alert path độc lập (không nằm trên chính host bị giám sát)

## 4. Ưu tiên remediation (độc lập phương án)

1. Disable `default-allow-ssh` + `default-allow-rdp` (giữ IAP + admin-IPv6 rules) `[P0]`
2. NATS auth (user/pass hoặc nkey) trước khi mở rộng federation — cell doc §5.1 `[P1]`
3. Verify `vanan_admin` không phải superuser cho app path; tách user per-service `[P1]`
4. Review `allow-atrs-5080` cần public không `[P2]`
5. Thanh lý lab containers + terminated VM `[P2]`
6. Audit Dockerfile non-root + docker socket mounts `[P3]`
