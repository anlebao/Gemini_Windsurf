# Reconciliation Note — Cell-Based Regional Scale ↔ SRS Hybrid/Private Cloud

> **Trạng thái:** NOTE v1.0 — nối 2 proposal, không phải quyết định mới
> **Policy:** LOCAL-ONLY (Doc Commit Policy 2026-12-01) — commit local, không push
> **Nguồn:** `docs/design/cell-based-regional-scale.md` (v1.8 spec freeze) · `docs/requirements/SRS_Van_An_Hybrid_Cloud_Private_Cloud_Infrastructure_v1.0 (1).md`
> **Ngày:** 2026-12-04

---

## 1. Quan hệ giữa 2 doc

| | Cell doc | SRS Hybrid/Private Cloud |
|---|---|---|
| Loại | Design spec (đã freeze, 14 quyết định D1–D14) | Requirement cho đợt AUDIT (chưa phải design) |
| Câu hỏi trả lời | Scale ra sao khi 4M tenants / 40 tỉnh? | Hạ tầng nên ở GCP, Private Cloud, hay Hybrid? |
| Trục phân hoạch | Theo **tải** (cell = blast-radius boundary) | Theo **nơi chạy** (GCP vs on-prem per workload) |

→ **Không cạnh tranh trực tiếp** — 2 doc cắt hệ thống theo 2 trục khác nhau. Cell doc trả lời "partition như thế nào", SRS hỏi "đặt ở đâu". Mâu thuẫn chỉ phát sinh vì cell doc đã mặc định câu trả lời cho câu hỏi của SRS (data plane = GCP).

## 2. Điểm chung (không tranh chấp)

- Cùng service inventory: Gateway, ShopERP, KhachLink, Metering, ATRS, Voice, TenantAI, PG, NATS.
- Cùng triết lý evidence-first: SRS bắt buộc Verified Fact / Assumption; cell doc v1.7 đã tự đính chính 6–7 lỗi bằng đối chiếu codebase.
- Cùng lo SPOF/blast radius, PG là điểm nghẽn chí mạng, TLS/secrets hygiene, idempotency, phased rollout có gate.
- Cùng thừa nhận năng lực vận hành là ràng buộc thật (team nhỏ).

## 3. Xung đột cần giải

| # | Xung đột | Cell doc | SRS | Giải đề xuất |
|---|---|---|---|---|
| C1 | **Data plane ở đâu** | §16.7 DECIDED: GCP Singapore | Audit mới quyết | Ghi chú: §16.7 là quyết định **residency**, không phải quyết định provider. SRS audit có quyền re-open nếu TCO/ops evidence đủ mạnh — khi đó cell model vẫn đứng (cell ≠ cloud-specific), chỉ runbook P-1 đổi từ `gcloud` sang Proxmox VM provision. |
| C2 | **Provision elasticity** | "Insert row → tạo VPS" giả định cloud API | On-prem = hardware cố định | Cell plug-in yêu cầu provision **nhanh**, không nhất thiết cloud. Nếu chọn Hybrid: cell data-plane vẫn cần môi trường provision được bằng API/script → Private Cloud chỉ hợp vai trò dev/staging/backup/DR, KHÔNG hợp làm cell host trừ khi dư headroom lớn. |
| C3 | **Mốc quy mô** | 4M tenants / 3 cells / ~20–24 VPS | Capacity model tới 10K shops | SRS nên thêm kịch bản "Growth" khớp giả định cell doc (hoặc cell doc trích sizing xuống mốc 10K shops cho TCO so sánh được). Hai doc dùng chung 1 bộ giả định tải. |
| C4 | **Backup/DR/retention** | Gần như không spec (chỉ archive path §16.6) | RPO ≤5' / RTO ≤1h cho CoreHub+PG, 3-2-1-1-0, restore drill | **Gap của cell doc** — SRS §7 là spec sẵn để back-fill: mỗi cell PG cần WAL archive + PITR + immutable copy ngoài VM. Private Cloud là ứng viên tự nhiên cho immutable/offsite tier. |
| C5 | **WAN cho federation** | NATS leaf↔hub qua internet là hard requirement | Cảnh báo ISP/CGNAT/no-SLA tại chỗ đặt máy | Nếu bất kỳ cell hoặc NATS hub nào đặt on-prem → phải qua gate §8 của SRS (verify ISP, public IP, đường truyền dự phòng) TRƯỚC khi assign cell. Control plane + hub nên ở nơi có SLA mạng. |
| C6 | **Accounting placement** | §16.7/§16.9: ưu tiên VPS **trong nước** cho accounting (residency), track độc lập cell | Private Cloud vật lý ở VN | **Điểm giao nhau mạnh nhất**: nếu Private Cloud được duyệt, accounting DB là workload đầu tiên nên cân nhắc host ở đó — vừa đạt residency VN, vừa là workload low-QPS phù hợp on-prem, vừa tách khỏi blast radius cloud. Điều kiện: pass các gate backup/DR/network của SRS. |

## 4. Quy trình đề xuất

```
SRS Phase 0 audit (bắt buộc trước)
   │  → CODEBASE_INFRASTRUCTURE_AUDIT + DEPENDENCY_MAP + GCP_AUDIT
   │  → output này ĐỒNG THỜI là evidence cell doc đang thiếu
   ▼
ADR quyết định placement (Option A / B)
   │
   ├─ Nếu Hybrid (kỳ vọng):  Private Cloud = dev/staging/backup-immutable/DR
   │                         + candidate host cho accounting-VN (§16.9/C6)
   │                         Cell data-plane giữ GCP — cell decisions D1–D14 đứng
   │
   └─ Nếu Private Cloud production (ít khả năng):
                             cell model vẫn áp dụng được nhưng phải pass:
                             provision gate (C2), WAN gate (C5), RPO/RTO gate (C4)
                             — realistic chỉ khi ≥2 host + redundant ISP
   ▼
Back-fill vào cell doc: backup/DR per cell (từ SRS §7),
TCO per cell (từ SRS §12), network diagram (từ SRS §8)
```

## 5. Action items

- [ ] Khi bắt đầu SRS audit: include cell-doc assumptions làm 1 kịch bản capacity (C3)
- [ ] Cell doc: thêm section backup/DR per cell hoặc tham chiếu output `BACKUP_DR_STRATEGY.md` của SRS (C4)
- [ ] ADR của SRS phải nêu rõ ảnh hưởng (hoặc confirm) quyết định §16.7 của cell doc — tránh 2 doc "quyết" độc lập cùng một câu hỏi (C1)
- [ ] Nếu Private Cloud được duyệt ở bất kỳ vai trò nào: accounting-VN (§16.9) là pilot workload ưu tiên số 1 (C6)

---

*LOCAL-ONLY doc. Không push.*
