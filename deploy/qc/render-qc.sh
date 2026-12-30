#!/usr/bin/env bash
# render-qc.sh — generate QC artifacts từ deploy/demo sources (single source of truth).
#
# QC host = replica của demo host nhưng: hostnames *-qc.timlathay.com, image :latest,
# KHÔNG dev-watch (upgrade có kiểm soát qua qc-upgrade.sh).
#
# Chạy từ repo root (Windows git-bash hoặc Linux đều được):
#   bash deploy/qc/render-qc.sh
# Output vào deploy/qc/generated/ (GITIGNORED — không commit, render lại mỗi lần deploy).
# Rsync/copy generated/ + env.qc.example + qc-upgrade.sh + tunnel-setup-qc.sh ra QC host.
set -euo pipefail

QC_DIR="$(cd "$(dirname "$0")" && pwd)"
DEMO_DIR="$(cd "$QC_DIR/../demo" && pwd)"
OUT="$QC_DIR/generated"
mkdir -p "$OUT/cloudflared"

echo "== render từ $DEMO_DIR → $OUT =="

# Sed rules — THỨ TỰ QUAN TRỌNG:
#  1. `-demo.timlathay.com` → `-qc.timlathay.com`  (api2-demo→api2-qc, hoptacxa-demo→hoptacxa-qc...)
#  2. bare `demo.timlathay.com` → `qc.timlathay.com`  (apex directory host)
#  3. `VANAN_DOMAIN=demo` giá trị env, cookie domain `.timlathay.com` GIỮ NGUYÊN
#     (shared với demo — xem README §known-limitations)
qc_sed() {
  sed -e 's/-demo\.timlathay\.com/-qc.timlathay.com/g' \
      -e 's/\bdemo\.timlathay\.com/qc.timlathay.com/g' \
      -e 's/vanan-demo/vanan-qc/g' \
      "$@"
}

# 1. compose — artifact-mount override KHÔNG copy (QC không dùng artifact deploy)
qc_sed "$DEMO_DIR/docker-compose.demo.yml" > "$OUT/docker-compose.qc.yml"

# 2. nginx edge template + khachlink nginx conf + appsettings
qc_sed "$DEMO_DIR/vanan.demo.http.conf.template" > "$OUT/vanan.qc.http.conf.template"
qc_sed "$DEMO_DIR/khachlink-nginx.demo.conf"      > "$OUT/khachlink-nginx.qc.conf"
qc_sed "$DEMO_DIR/khachlink-appsettings.demo.json" > "$OUT/khachlink-appsettings.qc.json"

# 3. compose references — trỏ tên file qc thay demo
sed -i -e 's|vanan\.demo\.http\.conf\.template|vanan.qc.http.conf.template|g' \
       -e 's|khachlink-nginx\.demo\.conf|khachlink-nginx.qc.conf|g' \
       -e 's|khachlink-appsettings\.demo\.json|khachlink-appsettings.qc.json|g' \
    "$OUT/docker-compose.qc.yml"

# 3b. path depth fix — generated/ sâu hơn demo/ 1 cấp: ../../ → ../../../
# (nginx/, config/, deploy/gateway mounts phải resolve về repo root)
sed -i -e 's|\.\./\.\./|../../../|g' "$OUT/docker-compose.qc.yml"

# 4. cloudflared config template — tunnel id là placeholder, tunnel-setup-qc.sh điền sau
qc_sed "$DEMO_DIR/cloudflared/config.yml" > "$OUT/cloudflared/config.yml.template"
sed -i -e 's/^tunnel: .*/tunnel: __TUNNEL_ID__/' \
       -e 's|^credentials-file:.*|credentials-file: /etc/cloudflared/__TUNNEL_ID__.json|' \
    "$OUT/cloudflared/config.yml.template"

# 5. sanity check — không còn "-demo.timlathay" nào sót trong compose
if grep -q -- '-demo\.timlathay\.com' "$OUT/docker-compose.qc.yml" 2>/dev/null; then
  echo "WARN: còn sót -demo.timlathay.com trong compose — kiểm tra sed rules:" >&2
  grep -n -- '-demo\.timlathay\.com' "$OUT/docker-compose.qc.yml" >&2 || true
fi
LEAK=$(grep -o '[a-z0-9-]*-demo\.timlathay\.com' "$OUT/docker-compose.qc.yml" 2>/dev/null | sort -u | wc -l || true)
echo "== done. demo-hostname còn sót: ${LEAK:-0} (phải = 0) =="
echo "   qc hostnames trong compose:"
grep -o '[a-z0-9.-]*qc\.timlathay\.com' "$OUT/docker-compose.qc.yml" 2>/dev/null | sort -u | sed 's/^/     /' || true
