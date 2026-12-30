#!/usr/bin/env bash
# tunnel-setup-qc.sh — provisioning CF Tunnel vanan-qc trên QC laptop (lokalnie zarządzany)
#
# Chạy 1 lần trên QC host. Adapted từ deploy/demo/tunnel-setup.sh.
# Wymagania: timlathay.com NS → Cloudflare (đã xong cho demo),
#            cloudflared tunnel login với CF account Dkkd.vanan@gmail.com.
# Kết quả: deploy/qc/generated/cloudflared/{config.yml,<id>.json} → compose mount.
set -euo pipefail

TUNNEL_NAME=${TUNNEL_NAME:-vanan-qc}
QC_DIR="$(cd "$(dirname "$0")" && pwd)"
CF_DIR="$QC_DIR/generated/cloudflared"
mkdir -p "$CF_DIR"

if ! command -v cloudflared >/dev/null 2>&1; then
  echo "== install cloudflared (apt repo) =="
  sudo install -m 0755 -d /etc/apt/keyrings
  curl -fsSL https://pkg.cloudflare.com/cloudflare-public-v2.gpg \
    | sudo tee /etc/apt/keyrings/cloudflare-public-v2.gpg >/dev/null
  echo "deb [signed-by=/etc/apt/keyrings/cloudflare-public-v2.gpg] https://pkg.cloudflare.com/cloudflared any main" \
    | sudo tee /etc/apt/sources.list.d/cloudflared.list >/dev/null
  sudo apt-get update -qq && sudo apt-get install -y -qq cloudflared
fi

# 1. login → ~/.cloudflared/cert.pem (mở URL — authorize zone timlathay.com)
if [ ! -f "$HOME/.cloudflared/cert.pem" ]; then
  cloudflared tunnel login
fi

# 2. create tunnel
if ! cloudflared tunnel list 2>/dev/null | grep -qw "$TUNNEL_NAME"; then
  cloudflared tunnel create "$TUNNEL_NAME"
fi
TUNNEL_ID=$(cloudflared tunnel list 2>/dev/null | grep -w "$TUNNEL_NAME" | awk '{print $1}')
echo "Tunnel: $TUNNEL_NAME = $TUNNEL_ID"

# 3. credentials → CF_DIR
cp "$HOME/.cloudflared/$TUNNEL_ID.json" "$CF_DIR/"

# 4. config.yml từ template render (hoặc generate trực tiếp nếu thiếu)
if [ -f "$CF_DIR/config.yml.template" ]; then
  sed "s/__TUNNEL_ID__/$TUNNEL_ID/g" "$CF_DIR/config.yml.template" > "$CF_DIR/config.yml"
else
  echo "WARN: thiếu config.yml.template (chạy render-qc.sh trước) — generate minimal"
  cat > "$CF_DIR/config.yml" <<CFG
tunnel: $TUNNEL_ID
credentials-file: /etc/cloudflared/$TUNNEL_ID.json

ingress:
  - service: http://nginx:80
CFG
  echo "⚠️  config minimal — hostname nào cũng forward nginx. Nên render lại đúng template."
fi

# 5. DNS routes — full hostname set của QC (mirror demo, thay -demo → -qc)
HOSTS="api2-qc app2-qc diemthuong2-qc www2-qc qc dir-qc trading-qc priority-qc voice-qc live-qc hoptacxa-qc"
for h in $HOSTS; do
  cloudflared tunnel route dns "$TUNNEL_NAME" "$h.timlathay.com" 2>/dev/null \
    && echo "  dns: $h.timlathay.com OK" \
    || echo "  dns: $h.timlathay.com — đã tồn tại hoặc lỗi (kiểm tra CF dashboard)"
done

echo "== DONE — files ở $CF_DIR. Verify: grep hostname $CF_DIR/config.yml =="
echo "   Tiếp theo: cp env.qc.example → .env.qc, điền secrets, compose up -d"
