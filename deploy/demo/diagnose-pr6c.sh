#!/usr/bin/env bash
# diagnose-pr6c.sh — chẩn đoán nhanh PR6C migration state trên demo host.
# Chạy trên HP demo host: bash deploy/demo/diagnose-pr6c.sh
# (hoặc remote: ssh -i ~/.ssh/vanan_demo_key vanan@<host> 'bash -s' < deploy/demo/diagnose-pr6c.sh)
set -uo pipefail

echo "=== [1/5] containers ==="
docker ps --format '{{.Names}}\t{{.Status}}' | grep -iE 'gateway|shoperp|postgres|nats' || echo "!! khong thay container nao"

echo
echo "=== [2/5] migration errors trong gateway log (200 dong cuoi) ==="
docker logs demo-gateway-1 --tail 200 2>&1 | grep -iE 'migrat|Npgsql|PostgresException|fail|error' | tail -15 || echo "(khong co dong nao match)"

echo
echo "=== [3/5] PG migration history — 8 cai moi nhat ==="
docker exec demo-postgres-1 psql -U postgres -d vanan -c \
  'SELECT migration_id FROM "__EFMigrationsHistory" ORDER BY migration_id DESC LIMIT 8;' 2>&1 | head -14

echo
echo "=== [4/5] bang PR6C ton tai chua ==="
docker exec demo-postgres-1 psql -U postgres -d vanan -c \
  "SELECT table_name FROM information_schema.tables WHERE table_name IN
   ('PriorityPlanCatalogs','PriorityCreditAccounts','PriorityCreditLedgerEntries','PriorityCreditLots')
   ORDER BY 1;" 2>&1 | head -8

echo
echo "=== [5/5] cot moi tren TenantPriorityConfigs + PriorityPlanCatalogs ==="
docker exec demo-postgres-1 psql -U postgres -d vanan -c \
  "SELECT table_name, column_name FROM information_schema.columns
   WHERE (table_name='TenantPriorityConfigs' AND column_name IN ('VipCheckinFeeVnd','AnnualDiscountPercent'))
      OR (table_name='PriorityPlanCatalogs' AND column_name IN ('ExpiryPolicy','GrantsAnnualDiscount','SortOrder','Mechanism'))
   ORDER BY 1,2;" 2>&1 | head -10

echo
echo "=== ket luan ky vong ==="
echo "- 20261223055232_AddPriorityCreditWallet + 20261223062724_AddVipCheckinPricing trong history"
echo "- 4 bang + 6 cot hien dien"
echo "- Neu history thieu: chay fix bang cach exec vao gateway db migrate (xem project_state)"
