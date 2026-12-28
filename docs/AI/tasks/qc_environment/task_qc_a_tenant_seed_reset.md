# TASK CARD QC-A — QC tenant + seed/reset scripts trên demo host

> Status: 🔵 READY (2026-12-27) — Depends: qc-environment-plan.md §2 (approved).
> Phạm vi: CHỈ scripts trong `deploy/demo/` + chạy trên host. KHÔNG code app, KHÔNG workflow.
> Demo tenant `be8afcb1-bdd3-4f24-9147-c1568c90b9b9` (Vạn An Cafe) là PROTECTED —
> mọi script refuse chạy vào tenant đó.

---

## 1. `deploy/demo/qc-seed.sh` (MỚI) — idempotent seed QC tenant

Chuẩn theo `seed-priority-plans.sh` (psql `ON CONFLICT ... DO UPDATE`, env overridable
`POSTGRES_CTR/POSTGRES_DB/POSTGRES_USER`).

### 1.1 Fixed IDs (deterministic — spec e2e + reset phụ thuộc)

```bash
QC_TENANT=0c0ffee0-0000-4000-8000-00000000c0fe   # qc-cafe
QC_OWNER=<uuid cố định>    # qc-owner@vanan.vn / Owner role
QC_STAFF=<uuid cố định>    # qc-staff@vanan.vn / Staff + VIP-flagged
QC_PLAN=qc-silo-tuan       # 45.000đ / 7 ngày — mirror rv-silo-tuan
```

### 1.2 Seed steps (mỗi step idempotent)

1. **Guard:** `if [ "$QC_TENANT" == "be8afcb1-..." ]; then exit 2` + check
   `dev-watch.timer` active → warn "version không pinned khi QC chạy".
2. `Tenants` row `qc-cafe` (Name "QC Cafe", Type=Cafe — check enum int từ row demo).
3. `ShopInstances` row trỏ về shoperp instance hiện tại.
4. `Users` owner + staff (BCrypt `$2a$` — **KHÔNG inline qua ssh**, pipe SQL qua
   stdin file như lesson đã ghi; hoặc tạo qua đăng ký API rồi UPDATE role).
5. `TenantFeatureFlags`/`SystemSettings`: `Priority_Enabled=1` cho QC tenant.
6. `TenantPriorityConfigs`: `VipSiloEnabled=true` + `VipCheckinFeeVnd=10000`
   (versioned row — Version=1, EffectiveTo null).
7. `PriorityPlanCatalogs` row TenantId=QC_TENANT, Code `qc-silo-tuan` (mechanism
   VipTicket=2, ExpiryPolicy ExpiresWithDuration=1).
8. Optional `--with-customer`: mở dev-token window nếu chưa mở → mint QC customer
   cố định → đóng window ngay trong cùng script (governance).

### 1.3 Output contract

In `QC_ENV` block cuối script (paste-ready cho e2e env):
```
QC_TENANT_ID=0c0ffee0-...
QC_OWNER_EMAIL=qc-owner@vanan.vn
QC_PLAN_CODE=qc-silo-tuan
```

## 2. `deploy/demo/qc-reset.sh` (MỚI) — snapshot/restore

```
qc-reset.sh snapshot [label]   → ~/qc-snapshots/<ts>[-label]/ (pg_dump custom format
                                 VanAnCoreHub + tar demo_shoperp_data volume)
qc-reset.sh restore <ts>       → compose stop gateway shoperp khachlink metering →
                                 pg_restore --clean --if-exists → restore volume →
                                 up -d → nginx -s reload (O27) → health gate ×3
qc-reset.sh list               → liệt kê snapshots
```

- Giữ tối đa 3 snapshot (disk 43G — mỗi snapshot ~vài trăm MB).
- Restore PHẢI confirm `--yes` hoặc prompt — destructive op.
- Reuse `run_sql` + compose pattern từ `dev-backup.sh`/`dev-otp-window.sh`.
- Health gate sau restore: `/health` 200 trên api2 + app2 qua nginx local
  (Host header pattern như dev-otp-window VERIFY_URL).

## 3. QC cleanup script — `qc-clean.sh` (MỚI, nhẹ)

Xoá data QC theo TenantId thay vì full restore (khi chỉ cần reset giữa runs):
- `DELETE` theo `TenantId=QC_TENANT` trên: PriorityCreditLedgerEntries,
  PriorityCreditLots, PrioritySubscriptions, PriorityMemberships, PriorityConsents,
  PrioritySessions, GatewayPayments (join theo sub), Customers (QC prefix phones).
- Thứ tự delete theo FK (ledger → lots → subs → memberships → sessions → payments → customers).
- **KHÔNG** đụng bảng config (Tenants, TenantPriorityConfigs, PriorityPlanCatalogs) —
  giữ seed, chỉ xoá transactional data.

## 4. Acceptance criteria

- `qc-seed.sh` chạy 2 lần: lần 2 idempotent, không duplicate row.
- Owner QC login được qua UI demo + vào `/settings/vip-silo` (PR7F page).
- `qc-reset.sh snapshot` + `restore` → `PriorityCreditLots` count khớp snapshot.
- `qc-clean.sh` → 0 rows QC tenant trong transactional tables; demo tenant
  row-count KHÔNG đổi (assert trước/sau trong script).
- Guard test: chạy script với QC_TENANT override = demo tenant → refuse, exit 2.

## 5. Gotchas đã biết (ghi vào script header)

- sqlite3 không trong container → host path `/var/lib/docker/volumes/demo_shoperp_data/_data/` + sudo.
- SQLite GUID TEXT UPPERCASE; PG uuid lowercase — normalize khi JOIN/đối chiếu.
- Sau mọi recreate container: `docker exec demo-nginx-1 nginx -s reload`.
- Compose tay PHẢI `--env-file deploy/demo/.env.demo` + `IMAGE_TAG=dev` (incident 2026-12-27).
