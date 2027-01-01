#!/usr/bin/env bash
# qc-seed-accounting.sh — seed 4 QC tenant (mỗi regime kế toán 1 tenant) cho đợt
# QC nghiệp vụ kế toán (plan: docs/AI/plans/accounting-qc-test-plan.md).
#
# IDEMPOTENT: INSERT ... ON CONFLICT DO UPDATE — chạy lại an toàn, drift-correct.
# FAIL-CLOSED (qc-environment-plan rule 4): refuse chạy nếu tenant == demo tenant.
#
# Chạy:  ssh -i ~/.ssh/vanan_demo_key vanan@192.168.1.146 'bash -s' < deploy/demo/qc-seed-accounting.sh
#   hoặc trên host: bash ~/repo/deploy/demo/qc-seed-accounting.sh
#
# 4 tenant (GUID deterministic, prefix qc-):
#   qc-dn   Type=3 Enterprise_SME   Standard=1 TT133_2016   (DN vừa/nhỏ — baseline SRS v1.2)
#   qc-hkd  Type=1 HKD              Standard=NULL (TT152 implied)  HKDGroup=1
#   qc-htx  Type=5 HTX              Standard=3 TT71_2024
#   qc-dnsn Type=2 Enterprise_SuperSmall  Standard=2 TT58_2026  DnsnTaxMethod=1 (chỉ S1-DNSN)
#
# Mỗi tenant: 1 row PG "Tenants" + 1 row SQLite mirror "Tenants" (regime-lock UI
# đọc mirror — TenantSyncSubscriber SKIP nếu mirror chưa có row) + 1 owner user
# SQLite "Users" (password hash copy từ REF_USERNAME — dùng chung password demo).
set -euo pipefail

CTR="${POSTGRES_CTR:-demo-postgres-1}"
DB="${POSTGRES_DB:-VanAnCoreHub}"
USER="${POSTGRES_USER:-vanan_admin}"
SQLITE_DB="${SHOPERP_SQLITE:-/var/lib/docker/volumes/demo_shoperp_data/_data/vanan_shoperp.db}"
SHOP_INSTANCE="00000000-0000-0000-0000-000000000001"  # Default Local
REF_USERNAME="${REF_USERNAME:-demo-owner}"            # copy PasswordHash từ user này

DEMO_TENANT="be8afcb1-bdd3-4f24-9147-c1568c90b9b9"

DN_ID="0c0ffee0-0000-4000-8000-0000000000d0"
HKD_ID="0c0ffee0-0000-4000-8000-0000000000a1"
HTX_ID="0c0ffee0-0000-4000-8000-0000000000b2"
DNSN_ID="0c0ffee0-0000-4000-8000-0000000000c3"

# ── fail-closed ─────────────────────────────────────────────────────────────
for t in "$DN_ID" "$HKD_ID" "$HTX_ID" "$DNSN_ID"; do
  if [ "$t" = "$DEMO_TENANT" ]; then
    echo "FATAL: QC tenant id trùng demo tenant — refuse (qc-environment-plan rule 4)"; exit 1
  fi
done

run_sql() { docker exec -i "$CTR" psql -U "$USER" -d "$DB" -v ON_ERROR_STOP=1 "$@"; }
run_lite() { sudo sqlite3 "$SQLITE_DB" "$@"; }

if ! sudo test -f "$SQLITE_DB"; then
  echo "FATAL: không thấy $SQLITE_DB (SHOPERP_SQLITE env override nếu khác path)"; exit 1
fi

echo "==> [1/4] seed 4 tenant vào PG $DB (container $CTR)"
run_sql <<'SQL'
INSERT INTO "Tenants"
  ("Id","Name","Type","AccountingStandard","BusinessType","HKDGroup","Status",
   "TenantId","ShopInstanceId","CreatedAt","UpdatedAt","IsDeleted",
   "Settings_Theme","Settings_CommerceModeOverride","Settings_StorefrontVertical",
   "Settings_DnsnTaxMethod")
VALUES
  ('0c0ffee0-0000-4000-8000-0000000000d0','QC DN TT133',  3, 1,    1, NULL, 1,
   '0c0ffee0-0000-4000-8000-0000000000d0','00000000-0000-0000-0000-000000000001',
   NOW(),NOW(),false, 0,0,0, NULL),
  ('0c0ffee0-0000-4000-8000-0000000000a1','QC HKD TT152', 1, NULL, 2, 1,    1,
   '0c0ffee0-0000-4000-8000-0000000000a1','00000000-0000-0000-0000-000000000001',
   NOW(),NOW(),false, 0,0,0, NULL),
  ('0c0ffee0-0000-4000-8000-0000000000b2','QC HTX TT71',  5, 3,    1, NULL, 1,
   '0c0ffee0-0000-4000-8000-0000000000b2','00000000-0000-0000-0000-000000000001',
   NOW(),NOW(),false, 0,0,0, NULL),
  ('0c0ffee0-0000-4000-8000-0000000000c3','QC DNSN TT58', 2, 2,    1, NULL, 1,
   '0c0ffee0-0000-4000-8000-0000000000c3','00000000-0000-0000-0000-000000000001',
   NOW(),NOW(),false, 0,0,0, 1)
ON CONFLICT ("Id") DO UPDATE SET
  "Type" = EXCLUDED."Type",
  "AccountingStandard" = EXCLUDED."AccountingStandard",
  "BusinessType" = EXCLUDED."BusinessType",
  "HKDGroup" = EXCLUDED."HKDGroup",
  "Status" = EXCLUDED."Status",
  "ShopInstanceId" = EXCLUDED."ShopInstanceId",
  "Settings_DnsnTaxMethod" = EXCLUDED."Settings_DnsnTaxMethod",
  "UpdatedAt" = NOW();
SQL

echo "==> [2/4] seed 4 mirror rows vào SQLite $SQLITE_DB (uppercase Id theo convention)"
run_lite <<SQL
INSERT INTO "Tenants"
  ("Id","Name","Type","AccountingStandard","BusinessType","HKDGroup","Status",
   "TenantId","ShopInstanceId","CreatedAt","UpdatedAt","IsDeleted",
   "Settings_Theme","Settings_CommerceModeOverride","Settings_StorefrontVertical",
   "Settings_DnsnTaxMethod")
VALUES
  (upper('$DN_ID'),'QC DN TT133',  3, 1,    1, NULL, 1,
   upper('$DN_ID'),upper('$SHOP_INSTANCE'),datetime('now'),datetime('now'),0, 0,0,0, NULL),
  (upper('$HKD_ID'),'QC HKD TT152', 1, NULL, 2, 1,    1,
   upper('$HKD_ID'),upper('$SHOP_INSTANCE'),datetime('now'),datetime('now'),0, 0,0,0, NULL),
  (upper('$HTX_ID'),'QC HTX TT71',  5, 3,    1, NULL, 1,
   upper('$HTX_ID'),upper('$SHOP_INSTANCE'),datetime('now'),datetime('now'),0, 0,0,0, NULL),
  (upper('$DNSN_ID'),'QC DNSN TT58', 2, 2,    1, NULL, 1,
   upper('$DNSN_ID'),upper('$SHOP_INSTANCE'),datetime('now'),datetime('now'),0, 0,0,0, 1)
ON CONFLICT("Id") DO UPDATE SET
  "Type"=excluded."Type","AccountingStandard"=excluded."AccountingStandard",
  "BusinessType"=excluded."BusinessType","HKDGroup"=excluded."HKDGroup",
  "Status"=excluded."Status","ShopInstanceId"=excluded."ShopInstanceId",
  "Settings_DnsnTaxMethod"=excluded."Settings_DnsnTaxMethod","UpdatedAt"=datetime('now');
SQL

echo "==> [3/4] seed 4 owner user (hash copy từ '$REF_USERNAME' — cùng password demo)"
REF_HASH=$(run_lite "SELECT PasswordHash FROM Users WHERE Username='$REF_USERNAME' LIMIT 1")
if [ -z "$REF_HASH" ]; then
  echo "FATAL: không tìm thấy user tham chiếu '$REF_USERNAME' — truyền REF_USERNAME=<user có sẵn>"; exit 1
fi
seed_user() { # seed_user <username> <tenant-guid>
  run_lite "INSERT INTO Users
    (Id,Username,PasswordHash,DisplayName,Role,IsActive,TenantId,CreatedAt,UpdatedAt,IsDeleted)
    SELECT lower(hex(randomblob(4)))||'-'||lower(hex(randomblob(2)))||'-4'||substr(lower(hex(randomblob(2))),2)||'-8'||substr(lower(hex(randomblob(2))),2)||'-'||lower(hex(randomblob(6))),
    '$1','$REF_HASH','QC Owner $1',1,1,upper('$2'),datetime('now'),datetime('now'),0
    WHERE NOT EXISTS (SELECT 1 FROM Users WHERE Username='$1');"
}
seed_user "qc-owner-dn"   "$DN_ID"
seed_user "qc-owner-hkd"  "$HKD_ID"
seed_user "qc-owner-htx"  "$HTX_ID"
seed_user "qc-owner-dnsn" "$DNSN_ID"

echo "==> [4/4] verify"
run_sql -c "SELECT \"Name\",\"Type\",\"AccountingStandard\",\"BusinessType\",\"HKDGroup\",\"Settings_DnsnTaxMethod\",\"Status\" FROM \"Tenants\" WHERE \"Id\"::text LIKE '0c0ffee0%' ORDER BY \"Name\";"
run_lite "SELECT Name,Type,AccountingStandard,Settings_DnsnTaxMethod FROM Tenants WHERE Id LIKE '0C0FFEE0%' ORDER BY Name;"
run_lite "SELECT Username,Role,TenantId FROM Users WHERE Username LIKE 'qc-owner-%' ORDER BY Username;"

echo ""
echo "==> DONE — 4 QC tenant + owners seeded."
echo "    Login (ShopERP): qc-owner-dn / qc-owner-hkd / qc-owner-htx / qc-owner-dnsn"
echo "    Password: cùng password với user '$REF_USERNAME'"
echo "    COA (AccountCharts) là reference data global — auto-seed, không cần gì thêm."
echo "    B2 data prep (KH/NCC/hàng hóa/số dư đầu kỳ) làm qua UI/API theo plan B2."
