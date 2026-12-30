# Dev Environment Plan — HP Demo Host as Development Environment

> Created: 2026-12-20 · Status: **CORE IMPLEMENTED** (scope cut 2026-12-20)
> **Audit 2026-12-29:** Phase 1 thực tế ĐÃ implement xong (dev-watch.timer active, cd-dev.yml tồn tại, host chạy :dev). Phase 4 `dev-otp-window.sh` cũng đã có. Cập nhật checkbox bên dưới.
> **Scope quyết định:** chỉ làm lõi §4 (artifact-deploy) + §5 (backup) — 80% benefit
> cho ~20% công. Phần còn lại (develop branch + cd-dev.yml + dev-watch + Dozzle…)
> giữ trong plan, implement khi thấy đau thực sự.
> Goal: dùng HP demo host (4GB, 16 containers, Cloudflare Tunnel `*-demo.timlathay.com`)
> làm môi trường development chính — vòng lặp nhanh, an toàn dữ liệu, CI/CD song song main.

## 0. Constraints (không phá)

- `main` branch + `cd-multivps.yml` + prod deploy flow: **giữ nguyên 100%**
- CI gate hiện có (guard-check pre-commit, ci-smoke pre-push, ci.yml full): giữ nguyên
- Secrets chỉ trong `.env.demo` trên host — KHÔNG commit (governance)
- `DevToken__Secret` rỗng mặc định; chỉ set inline khi mở RV window + revert
- RAM host 4GB — không chạy >1 `dotnet watch` cùng lúc; mọi thêm service phải có memory limit
- Demo path (CI image) vs dev path (artifact-mount/dev tag): **không demo khách trên artifact-mount build**
- prod-parity config trong `deploy/demo/` (O-registry) không được phá — dev chỉ thêm lớp riêng

## 1. Branch strategy — `develop` (chốt)

- Branch tên **`develop`** — `ci.yml`, `test-accounting.yml`, `pr-check.yml` đã cover sẵn (trigger `branches: [main, develop, 'feature/**']`) → full gate mỗi push, zero config thêm.
- Flow: work trên `develop` (hoặc feature/* → merge develop) → khi ổn → PR `develop` → `main`.
- `cd-multivps.yml` chỉ chạy `main` → prod deploy không bị ảnh hưởng.

## 2. CD cho develop — `.github/workflows/cd-dev.yml` (MỚI)

- Trigger: `push` branches `[develop]` + `workflow_dispatch` (input image_tag override).
- Reuse impact-analysis pattern từ `cd-multivps.yml` (tính deploy_set từ files changed).
- Build matrix giống cd-multivps (gateway, shoperp, khachlink, directory, crawler, metering, tenantai, voice, atrs) — chỉ app nào trong deploy_set.
- Tags mỗi image: **`dev`** (mutable — pull-based deploy cần digest mới detect được) + **`dev-<sha>`** (trace/rollback).
- **KHÔNG có deploy job** — host pull-based (runner không SSH được vào LAN).
- Push cần `contents: read` + `packages: write` (GHCR) — giống cd-multivps.

## 3. Pull-based deploy trên host — `dev-watch.sh` + systemd timer

- File: `deploy/demo/dev-watch.sh` (commit vào repo, rsync ra host; host chạy bản trong `~/repo`).
- Logic:
  1. Với mỗi image trong set (`vanan-{gateway,shoperp,khachlink,directory,crawler,metering,ai,voice,atrs}`): `docker manifest inspect ghcr.io/anlebao/<img>:dev` → digest remote.
  2. So với digest local (`docker image inspect --format '{{.RepoDigests}}'`).
  3. Khác → `IMAGE_TAG=dev docker compose -f deploy/demo/docker-compose.demo.yml --env-file deploy/demo/.env.demo pull <svc>` + `up -d --no-deps <svc>`.
  4. Health check service (curl /health internal) → log `~/dev-deploy.log` (rotate 1MB).
- GHCR auth: nếu package private → `docker login ghcr.io` 1 lần bằng PAT `read:packages` (lưu ở `~/.docker/config.json`, document trong mass-provision, KHÔNG commit token).
- Timer: `/etc/systemd/system/dev-watch.timer` OnUnitActiveSec=2min + `dev-watch.service` oneshot. Script idempotent, flock chống overlap.
- Compose: demo services dùng `${IMAGE_TAG:-latest}` — dev-watch truyền `IMAGE_TAG=dev`. Container đang chạy `latest`/`sha` vẫn OK cho đến khi dev-watch pull lần đầu.

## 4. Inner loop nhanh — artifact-deploy (bỏ qua cả CD khi iterate mật độ cao)

- `deploy/demo/dev-deploy.sh` (chạy từ Windows qua bash; hoặc từ máy dev bất kỳ):
  - Tham số: service name (khachlink|gateway|shoperp|directory|atrs...).
  - Local: `dotnet publish -c Release` project tương ứng → tarball → scp lên `~/dev-artifacts/<svc>/` trên host.
  - Host: extract + `docker compose up -d --no-deps <svc>` với mount override.
- Mount override: `deploy/demo/docker-compose.artifacts.yml` (compose file thứ 2, `-f demo -f dev`):
  - khachlink: `./dev-artifacts/khachlink/wwwroot:/usr/share/nginx/html:ro` (WASM publish output).
  - gateway/shoperp/directory/atrs/metering/tenantai: `./dev-artifacts/<svc>:/app:ro` (publish output, cần entrypoint `dotnet <Svc>.dll` — kiểm từng Dockerfile).
- Lưu ý WASM publish: output là `bin/Release/net8.0/publish/wwwroot` — copy nguyên gồm `_framework`.
- Mode switch: `DEV_MODE=artifact|image` env trong `.env.demo` hoặc biến khi gọi up — artifact mode chỉ cho dev, demo khách quay lại image path.

## 5. Safety net dữ liệu

- `deploy/demo/dev-backup.sh`: `pg_dump` VanAnCoreHub + vanan_atrs (docker exec postgres) + copy `/app/keys/vanan_shoperp.db` → `~/backups/<date>/` — cron daily 02:00, rotate 7 ngày (`find -mtime +7 -delete`).
- `deploy/demo/dev-snapshot.sh` + `dev-restore.sh`: snapshot nhanh trước test rủi ro (migration/seed); restore = stop stack → restore dump + db → up.
- `deploy/demo/dev-reset-seed.sh`: trả data về trạng thái demo sạch (2 tenants + slugs + products + demo users + instances) — dựng từ SQL đã từng chạy tay trong các phiên O21.

## 6. Observability

- **Dozzle** container (`amir20/dozzle`, ~10MB): service mới trong compose demo — `DOZZLE_BASE=/`, volume `/var/run/docker.sock:ro`, memory limit 64m. Route `logs-demo.timlathay.com` qua tunnel + ingress + `route dns` (như các host khác). Đặt auth basic qua cloudflare Access hoặc để LAN-only? — chốt: public qua tunnel + CF Access sau (v1: tunnel + restrict bằng dozzle --username/--password env).
- `deploy/demo/dev-status.sh`: 1 lệnh xem container health + `docker stats --no-stream` RAM + disk `df -h` + `systemctl status cloudflared` + digest dev tag hiện tại.
- OOM guard: cảnh báo trong dev-status khi RAM total >3.2GB.

## 7. PG access cho dev tools

- Doc + alias SSH tunnel: `ssh -i ~/.ssh/vanan_demo_key -L 5433:localhost:5433 vanan@192.168.1.146` — host chạy socat forward `5433 → postgres:5432` (container `alpine/socat` mới trong compose, LAN-only bind `127.0.0.1:5433`? — chốt: bind `0.0.0.0:5433` trên LAN, password PG đã có).
- Mục đích: DBeaver/EF tools/migration inspect từ Windows.

## 8. DevToken RV-window helper

- `deploy/demo/dev-otp-window.sh <minutes>`: set `DevToken__Secret` inline → `up -d --no-deps shoperp` → sleep → revert về rỗng + recreate → log vào `task_card_04_dev_otp_gate.md` theo governance.

## 9. Host hardening

- Verify `cloudflared` systemd: `Restart=always` + enabled (check, sửa nếu thiếu).
- `~/repo` sync guard: cron `git fetch` + cảnh báo diff compose/conf so với `origin/main` (tránh drift → lặp bug O20–O24).
- Cron weekly `docker system prune -f` + alert disk >80% (log vào dev-deploy.log).

## 10. Registry update

- `mass-provision.md` thêm:
  - O25: dev tag mutable → luôn `pull` trước `up -d`; sha tag cho trace.
  - O26: `dev` ≠ `develop` trong CI triggers — branch phải tên `develop`.
  - Mục "Dev environment" link tới file này.

## 11. Implementation checklist (đánh dấu khi xong)

### Phase 1 — CD/branch (deploy tự động) — ✅ DONE 2026-12-21
- [x] Tạo branch `develop` từ main (pushed origin)
- [x] `.github/workflows/cd-dev.yml` (build → GHCR `:dev` + `:dev-<sha>`, no deploy job)
- [x] `deploy/demo/dev-watch.sh` + `dev-watch.service/timer` trên host (`~/repo/deploy/demo/` + systemd)
- [x] GHCR pull auth trên host (`~/.docker/config.json` đã có — `imagetools inspect` verified)
- [ ] Test: push 1 commit nhỏ lên develop → host tự pull trong ≤2 phút (verifying lần merge đầu)
- [x] mass-provision O25/O26

### Phase 2 — inner loop — ✅ DONE 2026-12-20
- [x] `docker-compose.artifacts.yml` (artifact mounts khachlink/gateway/shoperp/directory/atrs)
- [x] `deploy/demo/dev-deploy.sh` (publish → scp → mount → restart; khachlink 0 restart)
- [x] Verify: khachlink artifact-deploy end-to-end OK (publish ~3min local + deploy ~20s;
      thay đổi code → live <4 phút vs 15–25 phút qua CI image)
- Ghi chú: `dev-artifacts/khachlink/html` giữ `guard/` (copy từ image lần init);
  `appsettings.json` file-mount vẫn override được vì mount point chỉ tồn tại trong
  container namespace — host-side cp/rm an toàn.

### Phase 3 — safety + observability — PARTIAL
- [x] `dev-backup.sh` + cron daily 02:00 trên host (PG ×2 + shoperp keys, rotate 7d — verified 3.0MB)
- [ ] `dev-snapshot.sh` + `dev-restore.sh`
- [ ] `dev-reset-seed.sh`
- [ ] Dozzle service + `logs-demo` tunnel + auth
- [ ] `dev-status.sh`

### Phase 4 — tiện ích — DEFERRED
- [ ] PG forward (socat service + doc)
- [x] `dev-otp-window.sh` (2026-12-21 — inline env, auto-close, verify 401→404, gate log)
- [ ] Hardening: cloudflared restart, repo sync guard, disk prune

## 12. Verification cuối

- [ ] Push lên `develop` → CI xanh + image `:dev` có trên GHCR + host tự deploy ≤2 phút
- [ ] Push lên `main` → cd-multivps chạy đúng như cũ (prod path không đổi)
- [ ] Artifact-deploy khachlink <60s end-to-end
- [ ] Backup/restore thực chiến 1 lần
- [ ] `demo-rv-sweep.mjs` + `demo-rv-internal.sh` PASS sau mỗi dev deploy
