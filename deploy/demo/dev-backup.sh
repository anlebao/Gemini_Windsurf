#!/usr/bin/env bash
# dev-backup.sh — snapshot PG (VanAnCoreHub + vanan_atrs) + ShopERP SQLite.
# Chạy trên host: bash ~/repo/deploy/demo/dev-backup.sh
# Cron daily:  0 2 * * * bash ~/repo/deploy/demo/dev-backup.sh >> ~/backups/backup.log 2>&1
set -euo pipefail

TS="$(date +%Y%m%d-%H%M%S)"
DIR="$HOME/backups/$TS"
mkdir -p "$DIR"

# pg_dump qua env có sẵn trong container (POSTGRES_USER/POSTGRES_PASSWORD)
docker exec demo-postgres-1 sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" pg_dump -U "$POSTGRES_USER" VanAnCoreHub' | gzip > "$DIR/vanan_corehub.sql.gz"
docker exec demo-postgres-1 sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" pg_dump -U "$POSTGRES_USER" vanan_atrs' | gzip > "$DIR/vanan_atrs.sql.gz"

# ShopERP SQLite (per-tenant DB nằm trong /app/keys)
docker cp demo-shoperp-1:/app/keys "$DIR/shoperp-keys" 2>/dev/null || true

# SHARED DataProtection keyring (dp_keys) — ciphertext KHÔNG decrypt được nếu mất ring này.
docker cp demo-shoperp-1:/app/dp-keys "$DIR/dp-keys" 2>/dev/null || true

# Rotate: giữ 7 ngày
find "$HOME/backups" -mindepth 1 -maxdepth 1 -type d -mtime +7 -exec rm -rf {} +

echo "backup → $DIR ($(du -sh "$DIR" | cut -f1))"
