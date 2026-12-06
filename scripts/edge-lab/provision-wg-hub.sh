#!/bin/bash
# S2-1 provision: vanan-wg-hub e2-micro + firewall UDP 51820 + wireguard install.
# Idempotent: skips steps already done. Run from dev box with gcloud access.
set -euo pipefail
HUB="vanan-wg-hub"
ZONE="asia-southeast2-a"
PROJECT=$(gcloud config get-value project)
echo "project=$PROJECT"

# 1. firewall rule for wireguard UDP 51820
if gcloud compute firewall-rules describe allow-wireguard &>/dev/null; then
  echo "[skip] firewall allow-wireguard exists"
else
  echo "[create] firewall allow-wireguard udp:51820"
  gcloud compute firewall-rules create allow-wireguard \
    --direction=INGRESS --priority=1000 --network=default \
    --action=ALLOW --rules=udp:51820 --source-ranges=0.0.0.0/0 \
    --target-tags=wireguard-hub --quiet
fi

# 2. instance
if gcloud compute instances describe "$HUB" --zone="$ZONE" &>/dev/null; then
  echo "[skip] instance $HUB exists"
else
  echo "[create] instance $HUB e2-micro debian-12"
  gcloud compute instances create "$HUB" \
    --zone="$ZONE" --machine-type=e2-micro \
    --image-family=debian-12 --image-project=debian-cloud \
    --boot-disk-size=10GB --boot-disk-type=pd-standard \
    --tags=wireguard-hub \
    --labels=purpose=edge-lab-wg-hub,stage=s2 \
    --quiet
fi

# 3. wireguard install + interface config (keys generated ON the hub, never leave it)
echo "[config] wireguard on hub"
gcloud compute ssh "$HUB" --zone="$ZONE" --quiet --command='
set -e
if ! command -v wg >/dev/null 2>&1; then
  sudo apt-get update -qq && sudo apt-get install -y -qq wireguard >/dev/null 2>&1
fi
sudo sysctl -w net.ipv4.ip_forward=1 >/dev/null
echo "net.ipv4.ip_forward=1" | sudo tee /etc/sysctl.d/99-wg-forward.conf >/dev/null
if [ ! -f /etc/wireguard/wg0.conf ]; then
  sudo mkdir -p /etc/wireguard && sudo chmod 700 /etc/wireguard
  umask 077
  wg genkey | sudo tee /etc/wireguard/hub-private.key | wg pubkey | sudo tee /etc/wireguard/hub-public.key >/dev/null
  sudo chmod 600 /etc/wireguard/hub-private.key
  PRIV=$(sudo cat /etc/wireguard/hub-private.key)
  cat <<WGC | sudo tee /etc/wireguard/wg0.conf >/dev/null
[Interface]
Address = 10.99.0.1/24
ListenPort = 51820
PrivateKey = $PRIV
WGC
  sudo chmod 600 /etc/wireguard/wg0.conf
fi
if ! ip link show wg0 >/dev/null 2>&1; then
  sudo wg-quick up wg0
fi
sudo systemctl enable wg-quick@wg0 >/dev/null 2>&1 || true
echo "hub-public-key: $(sudo cat /etc/wireguard/hub-public.key)"
sudo wg show wg0 | head -4
'
echo "PROVISION-WG-HUB: done"
