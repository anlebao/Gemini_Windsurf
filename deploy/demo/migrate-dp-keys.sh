#!/usr/bin/env bash
# migrate-dp-keys.sh — one-shot: hợp nhất DataProtection keyrings vào shared volume dp_keys.
#
# Bối cảnh (DPDEFECT 2026-12-24): customer ciphertext trong shared PG được encrypt bởi
# DataProtection với keyring riêng mỗi service (gateway_keys / shoperp_data). Shared keyring
# dp_keys là fix — nhưng ciphertext CŨ chỉ decrypt được nếu ring mới chứa ĐỦ các key cũ.
# DataProtection decrypt theo key-id embedded trong payload → union 2 keyrings là đủ,
# không cần re-encrypt data.
#
# Chạy TRƯỚC khi docker compose up lần đầu với compose mới:
#   bash deploy/demo/migrate-dp-keys.sh
# Idempotent — copy key chưa có, bỏ qua key đã tồn tại. KHÔNG xóa volume cũ.
set -euo pipefail

PROJECT="${COMPOSE_PROJECT_NAME:-demo}"
SHARED_VOL="${PROJECT}_dp_keys"
GW_VOL="${PROJECT}_gateway_keys"
SHOPERP_VOL="${PROJECT}_shoperp_data"

echo "== migrate-dp-keys: union keyrings vào ${SHARED_VOL} =="

# Tạo shared volume nếu chưa có
docker volume inspect "${SHARED_VOL}" >/dev/null 2>&1 || docker volume create "${SHARED_VOL}" >/dev/null
echo "[ok] shared volume ${SHARED_VOL}"

copy_keys() {
  local src_vol="$1" label="$2"
  if ! docker volume inspect "${src_vol}" >/dev/null 2>&1; then
    echo "[skip] ${label}: volume ${src_vol} không tồn tại"
    return 0
  fi
  # key-*.xml nằm ngay root của key directory (PersistKeysToFileSystem flat layout)
  docker run --rm \
    -v "${src_vol}:/src:ro" \
    -v "${SHARED_VOL}:/dst" \
    alpine:3.20 sh -c '
      copied=0; skipped=0
      for f in /src/key-*.xml; do
        [ -e "$f" ] || continue
        base="$(basename "$f")"
        if [ -e "/dst/$base" ]; then
          skipped=$((skipped+1))
        else
          cp "$f" "/dst/$base" && copied=$((copied+1))
        fi
      done
      echo "    copied=${copied} skipped=${skipped}"
    ' | sed "s/^/  [${label}]/"
}

copy_keys "${GW_VOL}" "gateway_keys"
copy_keys "${SHOPERP_VOL}" "shoperp_data"

# Verify: liệt kê keys trong shared ring
echo "== keys trong ${SHARED_VOL} =="
docker run --rm -v "${SHARED_VOL}:/keys:ro" alpine:3.20 sh -c 'ls -1 /keys/key-*.xml 2>/dev/null | wc -l; ls -1 /keys/key-*.xml 2>/dev/null | head -5'

echo ""
echo "DONE. Bước tiếp theo:"
echo "  1. docker compose -f deploy/demo/docker-compose.demo.yml up -d gateway shoperp"
echo "  2. Verify: docker logs demo-shoperp-1 2>&1 | grep -i cryptographic  (không còn crash)"
echo "  3. Khi đã ổn định vài ngày: có thể xóa volume legacy gateway_keys (giữ backup)"
