#!/bin/bash
# S2-3a provision: chạy TRÊN hub VM (vanan-wg-hub). Idempotent.
# Đăng ký 1 cell peer vào wg0 của hub: runtime `wg set` + persist vào wg0.conf.
# Được gọi bởi join-cell.sh — KHÔNG chạy tay.
#
# Env bắt buộc:
#   PEER_PUBKEY — cell public key (từ CELL-PUBKEY output của provision-cell.sh)
#   PEER_WG_IP  — WG IP của cell, vd "10.99.0.10" (không kèm /32)
set -euo pipefail

: "${PEER_PUBKEY:?missing PEER_PUBKEY}"
: "${PEER_WG_IP:?missing PEER_WG_IP}"

echo "== hub-add-peer: peer ${PEER_WG_IP} pubkey=${PEER_PUBKEY:0:12}... =="

# Runtime add (idempotent — wg set on existing peer just re-sets allowed-ips)
sudo wg set wg0 peer "$PEER_PUBKEY" allowed-ips "${PEER_WG_IP}/32"
echo "[set] runtime peer added"

# Persist vào wg0.conf nếu chưa có block cho pubkey này
if sudo grep -q "PublicKey = ${PEER_PUBKEY}" /etc/wireguard/wg0.conf 2>/dev/null; then
  echo "[skip] peer already in wg0.conf"
else
  cat <<WGC | sudo tee -a /etc/wireguard/wg0.conf >/dev/null

[Peer]
PublicKey = ${PEER_PUBKEY}
AllowedIPs = ${PEER_WG_IP}/32
WGC
  echo "[persist] peer block appended to wg0.conf"
fi

sudo wg show wg0 peers
echo "== hub-add-peer: done =="
