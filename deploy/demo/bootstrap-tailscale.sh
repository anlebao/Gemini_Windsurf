#!/usr/bin/env bash
# bootstrap-tailscale.sh — cài Tailscale + mở SSH trên tailnet cho một host bất kỳ.
#
# Mục đích: chuẩn hoá bước join tailnet cho MỌI node trong mô hình phân tán
# (demo host, shop VPS tương lai, dev laptop). Sau khi chạy, node truy cập được
# từ mọi nơi qua IP tailnet (100.x.y.z) — không cần IP public, port-forward,
# hay VPN server tự dựng.
#
# Cách chạy (trên chính host):
#   bash bootstrap-tailscale.sh
#
# Hoặc remote từ máy quản trị:
#   ssh -i ~/.ssh/vanan_demo_key vanan@<lan-ip> 'bash -s' < bootstrap-tailscale.sh
#
# Sau khi script xong, nếu chưa có TS_AUTHKEY thì tailscale in ra URL đăng nhập —
# mở URL đó trong trình duyệt (tài khoản tailnet) để duyệt node.
#
# Tuỳ chọn qua env:
#   TS_AUTHKEY=tskey-auth-...   auth key (reusable, có thể ephemeral) — bỏ qua bước login tương tác
#   TS_HOSTNAME=vanan-demo      tên node trong tailnet (mặc định: hostname máy)
#   SKIP_UFW=1                  không đụng vào ufw
set -euo pipefail

log() { echo "[tailscale-bootstrap] $*"; }

# ── 1. Cài tailscale nếu chưa có ────────────────────────────────────────────
if command -v tailscale >/dev/null 2>&1; then
  log "tailscale đã cài: $(tailscale version | head -1)"
else
  log "cài tailscale..."
  curl -fsSL https://tailscale.com/install.sh | sh
fi

# ── 2. tailscale up ─────────────────────────────────────────────────────────
if tailscale status --json 2>/dev/null | grep -q '"BackendState":"Running"'; then
  log "tailscale đã Running — bỏ qua bước up"
else
  UP_ARGS=()
  [ -n "${TS_HOSTNAME:-}" ] && UP_ARGS+=(--hostname "$TS_HOSTNAME")
  if [ -n "${TS_AUTHKEY:-}" ]; then
    UP_ARGS+=(--authkey "$TS_AUTHKEY")
    log "tailscale up với authkey (không cần login tương tác)..."
    sudo tailscale up "${UP_ARGS[@]}"
  else
    log "tailscale up — sẽ in URL đăng nhập, mở URL trong trình duyệt để duyệt node:"
    sudo tailscale up "${UP_ARGS[@]}" || true
  fi
fi

# ── 3. Mở SSH trên tailnet (ufw) ────────────────────────────────────────────
if [ "${SKIP_UFW:-0}" != "1" ] && command -v ufw >/dev/null 2>&1; then
  if sudo ufw status 2>/dev/null | grep -q "Status: active"; then
    if ! sudo ufw status | grep -q "tailscale0"; then
      log "ufw: allow ssh in trên tailscale0"
      sudo ufw allow in on tailscale0 to any port 22 proto tcp comment 'SSH tailnet' || true
    else
      log "ufw: rule tailscale0 đã có"
    fi
  else
    log "ufw không active — bỏ qua"
  fi
fi

# ── 4. Báo cáo ──────────────────────────────────────────────────────────────
log "--- trạng thái ---"
tailscale ip -4 2>/dev/null | xargs -r -I{} echo "tailnet IPv4: {}"
tailscale status 2>/dev/null | head -5 || true
log "xong. Kiểm tra từ máy quản trị: ssh vanan@<tailnet-ip>"
