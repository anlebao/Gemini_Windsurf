#!/usr/bin/env bash
# vps-backup.sh — daily logical backup for VanAn VPS hosts (run as root via cron)
#
#  - Auto-detects running postgres* containers -> pg_dump -Fc streamed to host
#  - Auto-scans docker volumes for SQLite files -> sqlite3 .backup (online-safe)
#  - Retention: deletes backup dirs older than RETENTION_DAYS (default 14)
#
# Env overrides:
#   BACKUP_DIR      destination root            (default /backup)
#   RETENTION_DAYS  days to keep daily dirs     (default 14)
#   SQLITE_MAX_MB   skip sqlite files > N MB    (default 1024)
#   EXTRA_SQLITE    space-sep extra host paths to back up (outside volumes)
#
# Cron (root):  0 4 * * * /usr/local/bin/vps-backup.sh >> /var/log/vps-backup.log 2>&1

set -uo pipefail

BACKUP_DIR="${BACKUP_DIR:-/backup}"
RETENTION_DAYS="${RETENTION_DAYS:-14}"
SQLITE_MAX_MB="${SQLITE_MAX_MB:-1024}"
EXTRA_SQLITE="${EXTRA_SQLITE:-}"
STAMP="$(date +%Y%m%d-%H%M%S)"
OUT="$BACKUP_DIR/$STAMP"
FAILMARK="$OUT/.failures"

mkdir -p "$OUT"
echo "=== vps-backup $STAMP on $(hostname) -> $OUT ==="

# ---------- PostgreSQL containers ----------
# detect via POSTGRES_DB/POSTGRES_USER env (image tag may be an untagged ID)
# local socket inside the postgres container uses trust auth (image default) -> no password
while read -r cid; do
  [ -n "$cid" ] || continue
  name=$(docker inspect --format '{{.Name}}' "$cid" | tr -d '/')
  envs=$(docker inspect --format '{{range .Config.Env}}{{println .}}{{end}}' "$cid")
  echo "$envs" | grep -qE '^POSTGRES_(DB|USER|PASSWORD)=' || continue
  user=$(echo "$envs" | awk -F= '$1=="POSTGRES_USER"{print $2}')
  user="${user:-postgres}"
  dbs=$(docker exec "$cid" psql -U "$user" -d postgres -Atc \
        "SELECT datname FROM pg_database WHERE NOT datistemplate AND datname <> 'postgres'" 2>/dev/null)
  for db in $dbs; do
    f="$OUT/pg-${name}-${db}.dump"
    if docker exec "$cid" pg_dump -U "$user" -Fc "$db" > "$f" && [ -s "$f" ]; then
      echo "  OK  pg_dump $name/$db -> $(basename "$f") ($(du -h "$f" | cut -f1))"
    else
      echo "  FAIL pg_dump $name/$db"
      rm -f "$f"
      echo "pg:$name/$db" >> "$FAILMARK"
    fi
  done
done < <(docker ps -q)

# ---------- SQLite: auto-scan docker volumes ----------
{
  for v in /var/lib/docker/volumes/*/_data; do
    [ -d "$v" ] || continue
    find "$v" -type f \( -name '*.db' -o -name '*.sqlite' -o -name '*.sqlite3' \) \
      -size -"${SQLITE_MAX_MB}M" 2>/dev/null
  done
  for p in $EXTRA_SQLITE; do [ -f "$p" ] && echo "$p"; done
} | while read -r db; do
  command -v sqlite3 >/dev/null 2>&1 || { echo "sqlite3:$db (no sqlite3 binary)" >> "$FAILMARK"; continue; }
  [ -n "$db" ] || continue
  # only real SQLite files (magic header "SQLite format 3")
  head -c 15 "$db" 2>/dev/null | grep -q "SQLite format 3" || continue
  vol=$(echo "$db" | awk -F'/volumes/|/_data' '{print $2}' | tr '/' '_')
  base="$OUT/sqlite-${vol}-$(basename "$db")"
  if sqlite3 "$db" ".backup '$base'" && [ -s "$base" ]; then
    echo "  OK  sqlite $db -> $(basename "$base") ($(du -h "$base" | cut -f1))"
  else
    echo "  FAIL sqlite $db"
    rm -f "$base"
    echo "sqlite:$db" >> "$FAILMARK"
  fi
done

# ---------- Retention ----------
find "$BACKUP_DIR" -mindepth 1 -maxdepth 1 -type d -mtime +"$RETENTION_DAYS" -exec rm -rf {} +

COUNT=$(find "$OUT" -type f ! -name '.failures' | wc -l)
TOTAL=$(du -sh "$OUT" | cut -f1)
if [ -s "$FAILMARK" ]; then
  echo "=== DONE WITH FAILURES ($COUNT file(s), $TOTAL) — failed: $(tr '\n' ' ' < "$FAILMARK")==="
  exit 1
elif [ "$COUNT" -eq 0 ]; then
  echo "=== DONE (WARN: 0 files — nothing backed up) ==="
  exit 1
fi
echo "=== DONE: $COUNT file(s), $TOTAL ==="
exit 0
