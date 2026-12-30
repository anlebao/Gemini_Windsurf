#!/usr/bin/env bash
# seed-priority-plans.sh — PR6C (SRS v2.2): seed 3 VIP plans vào PriorityPlanCatalogs (PG).
# REPEATABLE + idempotent: INSERT ... ON CONFLICT (Code) DO UPDATE drift-correct.
# Chạy: bash ~/repo/deploy/demo/seed-priority-plans.sh (trên demo host)
#   hoặc ssh vanan@192.168.1.146 'bash ~/repo/deploy/demo/seed-priority-plans.sh'
#
# Plans (user decisions 2026-12-23):
#   vip-ticket-week    50.000đ / 7 ngày — vé pilot, credit HẾT HẠN sau 7d, không renew
#   vip-member-monthly 300.000đ / 30 ngày — membership, credit không hết hạn, auto-renew(link)
#   vip-member-annual  1.900.000đ / 365 ngày — membership + discount checkin 10–15% tenant-set
#
# Enum ints: CreditExpiryPolicy {ExpiresWithDuration=1, NeverExpires=2}
#            PriorityMechanism  {Subscription=1, VipTicket=2}
# Mechanism gates: seed xong vẫn cần SystemAdmin bật global toggle Subscription/VipTicket
#   qua /admin/priority-mechanisms (hoặc UPDATE SystemSettings trực tiếp — xem cuối script).
set -euo pipefail

CTR="${POSTGRES_CTR:-demo-postgres-1}"
DB="${POSTGRES_DB:-VanAnCoreHub}"
USER="${POSTGRES_USER:-vanan_admin}"

run_sql() {
  docker exec -i "$CTR" psql -U "$USER" -d "$DB" -v ON_ERROR_STOP=1 "$@"
}

echo "==> seed 3 priority plans vào $DB (container $CTR)"

run_sql <<'SQL'
INSERT INTO "PriorityPlanCatalogs"
  ("Id","Code","NameVi","DurationDays","PriceVnd","AutoRenew","IsActive",
   "ExpiryPolicy","GrantsAnnualDiscount","SortOrder","Mechanism",
   "TenantId","CreatedAt","UpdatedAt","IsDeleted")
VALUES
  (gen_random_uuid(),'vip-ticket-week','Vé VIP tuần (pilot)',7,50000,false,true,
   1,false,1,2,
   '00000000-0000-0000-0000-000000000000',NOW(),NOW(),false),
  (gen_random_uuid(),'vip-member-monthly','VIP theo tháng',30,300000,true,true,
   2,false,2,1,
   '00000000-0000-0000-0000-000000000000',NOW(),NOW(),false),
  (gen_random_uuid(),'vip-member-annual','VIP theo năm',365,1900000,true,true,
   2,true,3,1,
   '00000000-0000-0000-0000-000000000000',NOW(),NOW(),false)
ON CONFLICT ("Code") DO UPDATE SET
  "NameVi" = EXCLUDED."NameVi",
  "DurationDays" = EXCLUDED."DurationDays",
  "PriceVnd" = EXCLUDED."PriceVnd",
  "AutoRenew" = EXCLUDED."AutoRenew",
  "ExpiryPolicy" = EXCLUDED."ExpiryPolicy",
  "GrantsAnnualDiscount" = EXCLUDED."GrantsAnnualDiscount",
  "SortOrder" = EXCLUDED."SortOrder",
  "Mechanism" = EXCLUDED."Mechanism",
  "UpdatedAt" = NOW();
SQL

# Mechanism global toggles — vé + subscription ON cho pilot demo (SystemAdmin có thể tắt lại qua UI).
# Key format theo PR6A gate: Priority:Global:{Mechanism}:Enabled trong SystemSettings.
echo "==> bật global mechanism toggles (Subscription + VipTicket) cho pilot"
run_sql <<'SQL'
-- Gate đọc rows.ToDictionary(Key) — duplicate key là crash → INSERT-only-if-absent, KHÔNG bao giờ tạo trùng.
INSERT INTO "SystemSettings" ("Id","TenantId","Key","Value","CreatedAt","UpdatedAt","IsDeleted")
SELECT gen_random_uuid(),'00000000-0000-0000-0000-000000000000','Priority:Global:Subscription:Enabled','true',NOW(),NOW(),false
WHERE NOT EXISTS (SELECT 1 FROM "SystemSettings" WHERE "Key"='Priority:Global:Subscription:Enabled');
INSERT INTO "SystemSettings" ("Id","TenantId","Key","Value","CreatedAt","UpdatedAt","IsDeleted")
SELECT gen_random_uuid(),'00000000-0000-0000-0000-000000000000','Priority:Global:VipTicket:Enabled','true',NOW(),NOW(),false
WHERE NOT EXISTS (SELECT 1 FROM "SystemSettings" WHERE "Key"='Priority:Global:VipTicket:Enabled');
UPDATE "SystemSettings" SET "Value"='true',"UpdatedAt"=NOW()
WHERE "Key" IN ('Priority:Global:Subscription:Enabled','Priority:Global:VipTicket:Enabled');
SQL

echo "==> verify:"
run_sql -c "SELECT \"Code\",\"PriceVnd\",\"DurationDays\",\"AutoRenew\",\"ExpiryPolicy\",\"GrantsAnnualDiscount\",\"Mechanism\",\"IsActive\" FROM \"PriorityPlanCatalogs\" ORDER BY \"SortOrder\";"
run_sql -c "SELECT \"Key\",\"Value\" FROM \"SystemSettings\" WHERE \"Key\" LIKE 'Priority:Global%';"
echo "==> DONE — plans đã seed, gates ON. Repeatable: chạy lại script bất cứ lúc nào (upsert drift-correct)."
