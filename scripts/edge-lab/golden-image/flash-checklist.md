# VanAn Cell — Golden Image: Flash & Build Checklist (PA-5)

One provisioning script, three delivery paths. `cell-image-prep.sh` is the
single recipe — it runs **on the box** and turns any fresh Ubuntu 22.04+ into
golden state; `--reset` wipes identity before capture.

## What the golden state contains

- Ubuntu Server 22.04+ · docker.io + compose v2 · wireguard · avahi (PA-6)
- `cell-agent.service` **enabled** → first boot auto-announces (zero-touch)
- `/opt/vanan-cell/`: `docker-compose.cell.yml`, `nats-leafnode.conf`,
  `backup-sidecar.sh`, `.env.cell.example`, `cell-agent.sh`
- 6 images pre-pulled (shoperp, postgres, nats, redis, restic, alpine)
- `unattended-upgrades` on · `/etc/vanan-cell-image` = version marker
- **No** secrets/keys/env — `--reset` guarantees identity is per-box

## Path A — GCE image (lab + any cloud host)

```bash
bash scripts/edge-lab/golden-image/build-gce-image.sh [--version vX]
# → creates vanan-cell-golden-<ver> in family `vanan-cell`
```

Verify: `bash scripts/edge-lab/verify/pa-5-golden-image.sh`

## Path B — physical N100 box: dd-clone (recommended for batches)

1. Prepare ONE master box: install Ubuntu Server 22.04 minimal (defaults),
   then:
   ```bash
   sudo bash cell-image-prep.sh --payload cell-payload.tar.gz --version vX
   sudo bash cell-image-prep.sh --reset   # then shutdown -h now
   ```
2. Pull the SSD (or boot master from Clonezilla USB) → `dd`/Clonezilla the
   disk to an image file on the imaging station.
3. Flash N target SSDs (USB-NVMe dock): `dd if=golden.img of=/dev/sdX bs=64M`
   or balenaEtcher. machine-id is empty → each box regenerates on first boot;
   fingerprint stays unique (machine-id + NIC MAC composite).
4. Asset-tag each box (serial/MAC) — admin cross-checks at approve time.

## Path C — physical box: USB autoinstall (no master needed)

1. Build autoinstall USB: Ubuntu 22.04 ISO + `user-data` whose
   `late-commands` curls `cell-image-prep.sh` + payload tarball from a URL
   (GCS `gs://vanan-cell-images/` or a laptop HTTP share) and runs it, ending
   with `--reset` + poweroff.
2. Plug USB into each box → ~20 min unattended → box shuts down → ship.
   (Vendor pre-flash at 50+ boxes: send them the dd image — same artifact.)

## BIOS checklist (every physical box)

- [ ] **Restore on AC power loss = Power ON** (UPS + auto-boot — the box is an appliance)
- [ ] Boot order: internal SSD first; USB boot enabled for imaging only
- [ ] Secure Boot: OK to keep on (Ubuntu signed kernel + WG module); TPM not required v1
- [ ] Fanless box: verify thermal — N100 idles fine, check under `stress-ng` once per batch
- [ ] Asset tag on chassis + record serial/MAC in pre-register sheet

## Shop-side (the whole point)

Open box → plug power (through mini UPS) → plug ethernet → done.
No monitor, no keyboard, no SSH, no OS setup at the shop.
