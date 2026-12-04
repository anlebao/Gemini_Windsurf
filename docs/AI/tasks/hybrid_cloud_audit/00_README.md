# HYBRID CLOUD AUDIT — Phase 0 Deliverables

> **SRS:** `docs/requirements/SRS_Van_An_Hybrid_Cloud_Private_Cloud_Infrastructure_v1.0 (1).md`
> **Ngày đánh giá:** 2026-12-04 · **Thực hiện:** Devin · **Trạng thái:** Phase 0 — audit hoàn tất phần read-only; chờ PO review ADR
> **Policy:** LOCAL-ONLY docs (Doc Commit Policy 2026-12-01) — commit local, không push
> **Convention:** mọi claim gắn tag `[VF]` Verified Fact (có bằng chứng) / `[INF]` Inference / `[ASM]` Assumption / `[OQ]` Open Question — theo SRS §1.2

## Evidence đã thu thập (2026-12-04)

| Nguồn | Phạm vi | Kết quả |
|---|---|---|
| `gcloud compute` read-only (project `vanan-prod`) | instances, disks, snapshots, firewall, networks, addresses, Cloud SQL API | ✅ Thành công — inventory đầy đủ |
| SSH read-only `vanan-gateway` | docker ps, psql version/size/WAL, crontab, df | ✅ PG 15.20 · DB 24MB · archive_mode=off · disk 96% |
| SSH read-only `vanan-shop-a` | docker ps, df | ✅ healthy · disk 92% |
| SSH read-only `vanan-metering` | docker ps, volume, df | ✅ metering.db 1.5MB · disk 30% |
| SSH read-only `vanan-accounting` | docker ps, df | ✅ postgres up 2 ngày · no ext IP · disk 11% |
| Repo scan | Dockerfiles, compose, workflows, backup scripts | ✅ 13 Dockerfiles · ~20 compose · 0 backup script |
| Chưa kiểm tra | vanan-ai/voice/live/atrs/khachlink runtime; billing data; IAM; restore test | `Unknown / Not verified` |

## Index deliverables (SRS §15)

1. [CODEBASE_INFRASTRUCTURE_AUDIT.md](CODEBASE_INFRASTRUCTURE_AUDIT.md)
2. [CURRENT_ARCHITECTURE.md](CURRENT_ARCHITECTURE.md)
3. [DEPENDENCY_MAP.md](DEPENDENCY_MAP.md)
4. [GCP_INFRASTRUCTURE_AUDIT.md](GCP_INFRASTRUCTURE_AUDIT.md)
5. [PRIVATE_CLOUD_ARCHITECTURE.md](PRIVATE_CLOUD_ARCHITECTURE.md)
6. [HYBRID_CLOUD_ARCHITECTURE.md](HYBRID_CLOUD_ARCHITECTURE.md)
7. [SECURITY_ASSESSMENT.md](SECURITY_ASSESSMENT.md)
8. [BACKUP_DR_STRATEGY.md](BACKUP_DR_STRATEGY.md)
9. [PERFORMANCE_CAPACITY_PLAN.md](PERFORMANCE_CAPACITY_PLAN.md)
10. [INFRASTRUCTURE_COST_MODEL.md](INFRASTRUCTURE_COST_MODEL.md)
11. [MIGRATION_ROADMAP.md](MIGRATION_ROADMAP.md)
12. [ARCHITECTURE_DECISION_RECORD.md](ARCHITECTURE_DECISION_RECORD.md)
13. [RISK_REGISTER.md](RISK_REGISTER.md)

## Phát hiện nổi bật (TL;DR)

- **Production thực tế nhỏ**: PG 24MB, metering 1.5MB — hệ thống giai đoạn đầu, KHÔNG phải 4M tenants. `[VF]`
- **Backup hiện trạng = disk snapshots** trên 4/10 disk (gateway, shop-a, khachlink, khachlink-đã-terminated), ~14 ngày retention, cùng project — KHÔNG phải backup đầy đủ theo chuẩn SRS (không PITR, không offsite, không immutable, không có bằng chứng restore test). `[VF]`
- **Metering ledger + accounting PG KHÔNG có snapshot nào** — mất VPS = mất sổ phí nền tảng + sổ kế toán mới. `[VF]`
- **vanan-gateway disk 96% full** — rủi ro vận hành NGAY, không chờ audit. `[VF]`
- **SSH 22 + RDP 3389 mở 0.0.0.0/0** qua default rules. `[VF]`
- **PG không public ra Internet** (firewall 5432 chỉ `10.128.0.0/9`) — điểm tốt. `[VF]`
- **NATS 4222** tag-gated (shop-erp→http-server) nhưng không auth/TLS ở tầng app. `[VF]`
- **Không có Cloud SQL** — mọi PG tự quản trong container trên Compute Engine. `[VF]`
- Private Cloud là câu hỏi **chi phí/ops**, không phải câu hỏi kỹ thuật blocking — đáp án nghiêng Hybrid (Option B) xem `ARCHITECTURE_DECISION_RECORD.md`. `[INF]`
