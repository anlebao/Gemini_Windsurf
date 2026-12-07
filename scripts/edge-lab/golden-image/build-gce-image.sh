#!/usr/bin/env bash
# build-gce-image.sh — build the `vanan-cell` golden GCE image (lab path for
# PA-5; the SAME cell-image-prep.sh is the recipe for physical dd/autoinstall).
#
#   fresh build VM → cell-image-prep.sh (+ payload) → prep --reset →
#   stop → `gcloud compute images create` (family: vanan-cell) → delete build VM
#
# Usage: bash scripts/edge-lab/golden-image/build-gce-image.sh [--version vX]
set -euo pipefail
cd "$(dirname "$0")/../../.."
REPO_ROOT="$(pwd)"

PROJECT="${PROJECT:-vanan-prod}"
ZONE="${CELL_ZONE:-asia-southeast2-a}"
BUILD_VM="${BUILD_VM:-vanan-cell-golden-build}"
VERSION="pa5-golden-v1"
[ "${1:-}" = "--version" ] && VERSION="$2"
IMAGE="vanan-cell-golden-$(echo "$VERSION" | tr -cd 'a-z0-9-' | tr 'A-Z' 'a-z')"
MACHINE_TYPE="${MACHINE_TYPE:-e2-small}"

gssh() { gcloud compute ssh "$1" --zone="$ZONE" --project="$PROJECT" --command="$2" --quiet; }
echo "=== build-gce-image → image=$IMAGE vm=$BUILD_VM zone=$ZONE ==="

# ── 1. Payload tarball: everything the box needs staged in /opt/vanan-cell ────
PAY=/tmp/cell-payload.tar.gz
tar -czf "$PAY" -C "$REPO_ROOT" \
    docker-compose.cell.yml \
    --transform='s,^deploy/cell/,,' \
    deploy/cell/cell-agent.sh deploy/cell/cell-agent.service \
    deploy/cell/nats-leafnode.conf deploy/cell/backup-sidecar.sh \
    deploy/cell/.env.cell.example
tar -tzf "$PAY" | sort
echo "[payload] $(du -h "$PAY" | cut -f1)"

# ── 2. Build VM (fresh Ubuntu 22.04 — same baseline a physical box gets) ─────
if ! gcloud compute instances describe "$BUILD_VM" --zone="$ZONE" --project="$PROJECT" >/dev/null 2>&1; then
    gcloud compute instances create "$BUILD_VM" --zone="$ZONE" --project="$PROJECT" \
        --machine-type="$MACHINE_TYPE" --image-family=ubuntu-2204-lts \
        --image-project=ubuntu-os-cloud --boot-disk-size=20GB \
        --tags=vanan-cell --quiet
    echo "[vm] created $BUILD_VM — waiting for ssh"
    for i in $(seq 1 36); do
        gssh "$BUILD_VM" 'true' 2>/dev/null && break || sleep 5
    done
else
    echo "[vm] reuse existing $BUILD_VM"
fi

# ── 3. Prep on the VM ────────────────────────────────────────────────────────
gcloud compute scp "$PAY" "$BUILD_VM:/tmp/cell-payload.tar.gz" --zone="$ZONE" --project="$PROJECT" --quiet
gcloud compute scp "$REPO_ROOT/scripts/edge-lab/golden-image/cell-image-prep.sh" \
    "$BUILD_VM:/tmp/cell-image-prep.sh" --zone="$ZONE" --project="$PROJECT" --quiet
gssh "$BUILD_VM" "sudo bash /tmp/cell-image-prep.sh --payload /tmp/cell-payload.tar.gz --version $VERSION"

# ── 4. Capture-time reset → image → cleanup ─────────────────────────────────
gssh "$BUILD_VM" "sudo bash /tmp/cell-image-prep.sh --reset"
gcloud compute instances stop "$BUILD_VM" --zone="$ZONE" --project="$PROJECT" --quiet
echo "[image] creating $IMAGE (family vanan-cell) — takes a few minutes"
gcloud compute images create "$IMAGE" --project="$PROJECT" \
    --source-disk="$BUILD_VM" --source-disk-zone="$ZONE" \
    --family=vanan-cell --storage-location=asia --quiet
gcloud compute instances delete "$BUILD_VM" --zone="$ZONE" --project="$PROJECT" --quiet

echo "=== DONE: image $IMAGE (family vanan-cell, version $VERSION) ==="
echo "Boot test:  bash scripts/edge-lab/verify/pa-5-golden-image.sh"
