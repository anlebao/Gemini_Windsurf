#!/usr/bin/env bash
# cell-image-prep.sh — turn a fresh Ubuntu 22.04+ into the VanAn golden cell.
# Runs ON the box/VM being prepared (autoinstall late-commands, dd-master, or
# the GCE build VM — same script for every path). Idempotent.
#
#   sudo bash cell-image-prep.sh --payload /tmp/cell-payload.tar.gz [--version vX]
#   sudo bash cell-image-prep.sh --reset        # capture-time: wipe identity/secrets
#
# Payload tarball contents (staged by caller):
#   docker-compose.cell.yml · cell-agent.sh · cell-agent.service
#   nats-leafnode.conf · backup-sidecar.sh · .env.cell.example
set -euo pipefail

PAYLOAD=""
VERSION="pa5-golden-v1"
RESET=0
while [ $# -gt 0 ]; do
    case "$1" in
        --payload) PAYLOAD="$2"; shift 2;;
        --version) VERSION="$2"; shift 2;;
        --reset)   RESET=1; shift;;
        *) echo "unknown arg: $1" >&2; exit 2;;
    esac
done
[ "$(id -u)" = "0" ] || { echo "must run as root" >&2; exit 1; }

CELL_DIR=/opt/vanan-cell

if [ "$RESET" = "1" ]; then
    echo "[reset] wipe per-box state → golden (identity regenerates on next boot)"
    systemctl stop cell-agent 2>/dev/null || true
    # compose down BEFORE deleting .env.cell (down needs it); -v drops PG volume —
    # tenant data must never bake into the image.
    if [ -f "$CELL_DIR/.env.cell" ]; then
        (cd "$CELL_DIR" && docker compose -f docker-compose.cell.yml --env-file .env.cell down -v) || true
    fi
    wg-quick down wg0 2>/dev/null || true
    rm -f /etc/wireguard/wg0.conf /etc/wireguard/cell-private.key
    rm -f "$CELL_DIR/.env.cell" "$CELL_DIR/.enrolled"
    rm -rf "$CELL_DIR/secrets"; mkdir -p "$CELL_DIR/secrets"; chmod 700 "$CELL_DIR/secrets"
    # machine-id: clones share it otherwise (fingerprint has MAC too — defense in depth)
    if command -v cloud-init >/dev/null 2>&1; then
        cloud-init clean --logs --machine-id 2>/dev/null || cloud-init clean --logs || true
    fi
    : > /etc/machine-id
    rm -f /var/lib/dbus/machine-id
    apt-get clean
    rm -f /root/.bash_history /home/*/.bash_history 2>/dev/null || true
    echo "[reset] done — image is safe to capture (STOP the box before imaging)"
    exit 0
fi

echo "=== cell-image-prep: version=$VERSION ==="

# ── 1. Packages ──────────────────────────────────────────────────────────────
apt-get update -qq
apt-get install -y -qq wireguard wireguard-tools docker.io docker-compose-v2 \
    avahi-daemon avahi-utils curl python3 jq unattended-upgrades \
    ca-certificates 2>/dev/null \
  || apt-get install -y -qq wireguard wireguard-tools docker.io \
    avahi-daemon curl python3 jq unattended-upgrades ca-certificates
systemctl enable --now docker

# docker compose v2 plugin fallback (Debian/Ubuntu docker.io may lack the plugin)
if ! docker compose version >/dev/null 2>&1; then
    echo "[install] docker compose v2 plugin binary (v2.30.3)"
    ARCH="$(uname -m)"; case "$ARCH" in aarch64|arm64) ARCH=aarch64;; x86_64) ARCH=x86_64;; esac
    mkdir -p /usr/local/libexec/docker/cli-plugins
    curl -fsSL "https://github.com/docker/compose/releases/download/v2.30.3/docker-compose-linux-${ARCH}" \
        -o /usr/local/libexec/docker/cli-plugins/docker-compose
    chmod +x /usr/local/libexec/docker/cli-plugins/docker-compose
fi
docker compose version >/dev/null || { echo "ERROR: docker compose unavailable" >&2; exit 1; }

# ── 2. Unattended security upgrades (box is an appliance — must self-patch) ────
cat > /etc/apt/apt.conf.d/20auto-upgrades <<'EOF'
APT::Periodic::Update-Package-Lists "1";
APT::Periodic::Unattended-Upgrade "1";
APT::Periodic::AutocleanInterval "7";
EOF

# ── 3. Stage /opt/vanan-cell from payload ────────────────────────────────────
mkdir -p "$CELL_DIR" "$CELL_DIR/secrets"; chmod 700 "$CELL_DIR/secrets"
if [ -n "$PAYLOAD" ]; then
    tar -xzf "$PAYLOAD" -C "$CELL_DIR"
elif [ -d /tmp/cell-payload ]; then
    cp -a /tmp/cell-payload/. "$CELL_DIR/"
else
    echo "ERROR: no payload (--payload tar.gz or /tmp/cell-payload/ dir)" >&2; exit 1
fi
chmod +x "$CELL_DIR/cell-agent.sh" "$CELL_DIR/backup-sidecar.sh" 2>/dev/null || true

# ── 4. cell-agent systemd unit (starts at first boot → zero-touch announce) ──
install -m 644 "$CELL_DIR/cell-agent.service" /etc/systemd/system/cell-agent.service
systemctl daemon-reload
systemctl enable cell-agent   # enable, NOT start — box must come up fresh per install

# ── 5. Image version marker (announce sends it → fleet UI + verify filter) ──
echo "$VERSION" > /etc/vanan-cell-image

# ── 6. Pre-pull stack images (first-boot speed: ~2 min instead of ~8 min pull) ─
for img in alpine:3.20 postgres:15-alpine nats:2.10-alpine redis:7-alpine \
           restic/restic:0.17.3 ghcr.io/anlebao/vanan-shoperp:latest; do
    docker pull -q "$img" >/dev/null 2>&1 && echo "  pulled $img" || echo "  WARN pull failed: $img (box will pull at first boot)"
done

cat <<'CHECKLIST'

=== golden prep done ===
BIOS/flashing checklist (physical box):
  [ ] BIOS: Restore-on-AC-Power-Loss = Power ON (auto-boot sau mất điện)
  [ ] BIOS: boot order — internal SSD first, USB boot allowed for imaging only
  [ ] BIOS: secure boot OK (Ubuntu signed WG module), TPM not required v1
  [ ] Flash: balenaEtcher/dd the golden image → SSD, or USB autoinstall recipe
  [ ] Asset tag: serial/MAC on chassis (đối chiếu khi approve trong /admin/cells)
  [ ] Ship: box + mini UPS DC + 1-trang hướng dẫn (cắm điện + ethernet)
Run AFTER image build (capture-time):  sudo bash cell-image-prep.sh --reset
CHECKLIST
