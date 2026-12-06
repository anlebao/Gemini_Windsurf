#!/bin/bash
# S2-2 prereq: gateway VPS join WG mesh làm peer 10.99.0.2 — cần cho relay
# upstream tới cell (api-<code>.khachvip.online → http://10.99.0.10:5000).
# Idempotent. Keys gen on-VM, pubkey push về repo-runtime để add vào hub.
set -euo pipefail
GW="vanan-gateway"
GW_ZONE="${GW_ZONE:-asia-southeast1-a}"
HUB="vanan-wg-hub"
HUB_ZONE="${HUB_ZONE:-asia-southeast2-a}"
GW_WGIP="10.99.0.2"
HUB_WGIP="10.99.0.1"
SUBNET="10.99.0.0/24"

gssh() { echo y | gcloud compute ssh "$1" --zone="$2" --quiet --command="$3"; }
gscp() { echo y | gcloud compute scp --zone="$2" --quiet "$1" "$3"; }

echo "== gateway-join-wg: $GW ($GW_ZONE) → $GW_WGIP/$SUBNET via $HUB ($HUB_ZONE) =="

# 1. WG tools + keypair trên gateway (idempotent)
gssh "$GW" "$GW_ZONE" '
  command -v wg >/dev/null 2>&1 || sudo apt-get install -y wireguard-tools
  sudo mkdir -p /etc/wireguard
  [ -f /etc/wireguard/gw.key ] || (umask 077 && wg genkey | sudo tee /etc/wireguard/gw.key | wg pubkey | sudo tee /etc/wireguard/gw.pub)
'

# 2. Hub pubkey + endpoint (hub ở zone khác — phải query riêng)
HUB_PUB=$(gssh "$HUB" "$HUB_ZONE" 'sudo cat /etc/wireguard/hub-public.key' | tr -d '[:space:]')
HUB_EXT=$(gcloud compute instances describe "$HUB" --zone="$HUB_ZONE" --format="get(networkInterfaces[0].accessConfigs[0].natIP)")
echo "  hub: pub=${HUB_PUB:0:12}... ext=$HUB_EXT"

# 3. Render wg0.conf on-box qua scp'd script (tránh nested heredoc qua SSH)
TMPSH=$(mktemp /tmp/gw-wg0-XXXXXX.sh)
cat > "$TMPSH" <<'REMOTE'
#!/bin/bash
set -euo pipefail
HUB_PUB="$1"; HUB_EXT="$2"; GW_WGIP="$3"; SUBNET="$4"
sudo tee /etc/wireguard/wg0.conf >/dev/null <<EOF
[Interface]
Address = $GW_WGIP/24
PrivateKey = $(sudo cat /etc/wireguard/gw.key)
ListenPort = 51820

[Peer]
# wg-hub
PublicKey = $HUB_PUB
Endpoint = $HUB_EXT:51820
AllowedIPs = $SUBNET
PersistentKeepalive = 25
EOF
sudo wg-quick down wg0 2>/dev/null || true
sudo wg-quick up wg0
sudo systemctl enable wg-quick@wg0
REMOTE
gscp "$TMPSH" "$GW_ZONE" "$GW:/tmp/gw-wg0.sh"
rm -f "$TMPSH"
gssh "$GW" "$GW_ZONE" "chmod +x /tmp/gw-wg0.sh && /tmp/gw-wg0.sh '$HUB_PUB' '$HUB_EXT' '$GW_WGIP' '$SUBNET'"

# 4. Gateway pubkey → add vào hub qua hub-add-peer.sh (chạy TRÊN hub, env-var interface)
GW_PUB=$(gssh "$GW" "$GW_ZONE" 'sudo cat /etc/wireguard/gw.pub' | tr -d '[:space:]')
echo "GATEWAY_PUBKEY=$GW_PUB"
gscp "$(dirname "$0")/hub-add-peer.sh" "$HUB_ZONE" "$HUB:/tmp/hub-add-peer.sh"
gssh "$HUB" "$HUB_ZONE" \
  "sudo PEER_PUBKEY='$GW_PUB' PEER_WG_IP='$GW_WGIP' bash /tmp/hub-add-peer.sh"

# 5. Verify handshake từ phía gateway
sleep 5
gssh "$GW" "$GW_ZONE" 'sudo wg show wg0 latest-handshakes'
echo "== gateway-join-wg DONE =="
