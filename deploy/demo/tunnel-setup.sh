#!/usr/bin/env bash
# tunnel-setup.sh — (re)provisioning CF Tunnel na laptopie (lokalnie zarządzany)
#
# Użyj TYLKO gdy brak plików w deploy/demo/cloudflared/ (fresh setup / nowy tunel).
# Normalnie tunel już istnieje: vanan-demo = b5233171-26ed-4218-91fa-b4fb9a55b850,
# routes: demo.timlathay.com + *.demo.timlathay.com → http://nginx:80
#
# Wymagania: timlathay.com NS → Cloudflare (patrz cloudflare-migration.md),
#            zalogowana przeglądarka do CF account Dkkd.vanan@gmail.com.
set -euo pipefail

TUNNEL_NAME=${TUNNEL_NAME:-vanan-demo}
DEMO_DIR="$(cd "$(dirname "$0")" && pwd)"
CF_DIR="$DEMO_DIR/cloudflared"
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

# 1. login → ~/.cloudflared/cert.pem (otworzy URL — autoryzuj zone timlathay.com)
if [ ! -f "$HOME/.cloudflared/cert.pem" ]; then
  cloudflared tunnel login
fi

# 2. create tunnel → ~/.cloudflared/<id>.json
if ! cloudflared tunnel list 2>/dev/null | grep -qw "$TUNNEL_NAME"; then
  cloudflared tunnel create "$TUNNEL_NAME"
fi
TUNNEL_ID=$(cloudflared tunnel list 2>/dev/null | grep -w "$TUNNEL_NAME" | awk '{print $1}')
echo "Tunnel: $TUNNEL_NAME = $TUNNEL_ID"

# 3. credentials → CF_DIR (mount dla compose, gitignored)
cp "$HOME/.cloudflared/$TUNNEL_ID.json" "$CF_DIR/"

# 4. config.yml — hostnames cấp-1 (CF Free Universal SSL chỉ cover *.timlathay.com)
cat > "$CF_DIR/config.yml" <<CFG
tunnel: $TUNNEL_ID
credentials-file: /etc/cloudflared/$TUNNEL_ID.json

ingress:
  - hostname: api2-demo.timlathay.com
    service: http://nginx:80
  - hostname: app2-demo.timlathay.com
    service: http://nginx:80
  - hostname: diemthuong2-demo.timlathay.com
    service: http://nginx:80
  - hostname: www2-demo.timlathay.com
    service: http://nginx:80
  - hostname: demo.timlathay.com
    service: http://nginx:80
  - service: http_status:404
CFG

# 5. DNS routes (idempotent — failuje jeśli CNAME już istnieje, wtedy OK)
for h in api2-demo app2-demo diemthuong2-demo www2-demo demo; do
  cloudflared tunnel route dns "$TUNNEL_NAME" "$h.timlathay.com" || true
done

echo "== DONE — pliki w $CF_DIR → compose up -d uruchomi service 'tunnel' =="
