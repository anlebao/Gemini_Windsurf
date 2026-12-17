#!/usr/bin/env bash
# deploy/demo/edge/edge-setup.sh — provision EDGE VPS (public relay cho demo laptop).
# Chạy trên VPS Debian/Ubuntu có public IP (GCP e2-micro, Oracle free, ...):
#   sudo bash edge-setup.sh
# Sau đó: chạy certbot phần cuối thủ công (email/SANs), copy WG pubkey laptop vào.
set -euo pipefail

DEMO_DOMAIN="${DEMO_DOMAIN:-demo.khachvip.online}"
LAPTOP_WG_IP="10.201.0.2"
EDGE_WG_IP="10.201.0.1"

echo "== [1/5] packages =="
export DEBIAN_FRONTEND=noninteractive
apt-get update -qq
apt-get install -y -qq nginx certbot wireguard-tools ufw curl

echo "== [2/5] WireGuard server (10.201.0.0/24 — KHÔNG trùng 10.200/10.99) =="
mkdir -p /etc/wireguard && chmod 700 /etc/wireguard
if [ ! -f /etc/wireguard/wg0.conf ]; then
  umask 077
  wg genkey | tee /etc/wireguard/edge-private.key | wg pubkey > /etc/wireguard/edge-public.key
  cat > /etc/wireguard/wg0.conf <<EOF
[Interface]
Address = ${EDGE_WG_IP}/24
ListenPort = 51820
PrivateKey = $(cat /etc/wireguard/edge-private.key)

# Laptop peer — paste laptop pubkey, sau đó: systemctl restart wg-quick@wg0
#[Peer]
#PublicKey = <LAPTOP_PUBKEY>
#AllowedIPs = ${LAPTOP_WG_IP}/32
EOF
fi
systemctl enable --now wg-quick@wg0

echo "== [3/5] ufw =="
ufw --force reset
ufw default deny incoming
ufw default allow outgoing
ufw allow 22/tcp comment 'SSH'
ufw allow 80/tcp comment 'HTTP certbot+redirect'
ufw allow 443/tcp comment 'HTTPS demo'
ufw allow 51820/udp comment 'WG laptop'
ufw --force enable

echo "== [4/5] nginx vhost =="
mkdir -p /etc/nginx/sites-available /var/www/certbot
cp "$(dirname "$0")/edge-nginx.conf" /etc/nginx/sites-available/demo.conf
sed -i "s/DEMO_DOMAIN/${DEMO_DOMAIN}/g; s/LAPTOP_WG_IP/${LAPTOP_WG_IP}/g" /etc/nginx/sites-available/demo.conf
ln -sf /etc/nginx/sites-available/demo.conf /etc/nginx/sites-enabled/demo.conf
rm -f /etc/nginx/sites-enabled/default
nginx -t && systemctl reload nginx

echo "== [5/5] certbot (4 SANs — HTTP-01, không cần wildcard) =="
cat <<DONE

Chạy thủ công (thay email):
  certbot --nginx -d api2.${DEMO_DOMAIN} -d app2.${DEMO_DOMAIN} \\
    -d www2.${DEMO_DOMAIN} -d diemthuong2.${DEMO_DOMAIN} \\
    --agree-tos -m <email> --redirect --non-interactive

Rồi: paste laptop WG pubkey vào /etc/wireguard/wg0.conf → systemctl restart wg-quick@wg0
Test: ping ${LAPTOP_WG_IP} ; curl -H 'Host: api2.${DEMO_DOMAIN}' http://${LAPTOP_WG_IP}/health
DONE
