#!/usr/bin/env bash
# dev-deploy.sh — inner-loop deploy: publish local → scp → host mount → restart.
# Bỏ qua CI build image (~15 phút) cho thay đổi code khi dev trên HP demo host.
#
# Chạy từ repo root trên Windows Git Bash:
#   ./deploy/demo/dev-deploy.sh khachlink
#   ./deploy/demo/dev-deploy.sh gateway|shoperp|directory|atrs|tenantai
#
# Lần đầu cho service: script init artifact dir + recreate container với
# compose.artifacts.yml mount. Các lần sau: chỉ scp + restart (khachlink: 0 restart).
set -euo pipefail

SVC="${1:?usage: dev-deploy.sh <khachlink|gateway|shoperp|directory|atrs|tenantai>}"
HOST="${VANAN_HOST:-vanan@192.168.1.146}"
KEY="${VANAN_KEY:-$HOME/.ssh/vanan_demo_key}"
REPO_REMOTE="~/repo"
# IMAGE_TAG=dev: env file defaults to :latest; dev environment pins :dev
# (same tag dev-watch manages). Override with IMAGE_TAG env.
COMPOSE="IMAGE_TAG=${IMAGE_TAG:-dev} docker compose -f deploy/demo/docker-compose.demo.yml -f deploy/demo/docker-compose.artifacts.yml --env-file deploy/demo/.env.demo"
SSH="ssh -i $KEY -o StrictHostKeyChecking=no $HOST"
SCP="scp -i $KEY -o StrictHostKeyChecking=no"

# service → { csproj, container, artifact-subdir, needs-restart }
case "$SVC" in
  khachlink) PROJ="5_WebApps/KhachLink/VanAn.KhachLink.csproj"; CTR="demo-khachlink-1";  RESTART=0 ;;
  gateway)   PROJ="2_Gateway/VanAn.Gateway.csproj";           CTR="demo-gateway-1";   RESTART=1 ;;
  shoperp)   PROJ="5_WebApps/ShopERP/VanAn.ShopERP.csproj";   CTR="demo-shoperp-1";   RESTART=1 ;;
  directory) PROJ="5_WebApps/Directory/VanAn.Directory.csproj"; CTR="demo-directory-1"; RESTART=1 ;;
  atrs)      PROJ="11_Atrs/vanan-atrs/src/VanAn.Atrs.Api/VanAn.Atrs.Api.csproj"; CTR="demo-atrs-1"; RESTART=1 ;;
  tenantai)  PROJ="9_TenantAI/vanan-ai/src/VanAn.TenantAi.Api/VanAn.TenantAi.Api.csproj"; CTR="demo-tenantai-1"; RESTART=1 ;;
  *) echo "unknown service: $SVC"; exit 1 ;;
esac

OUT="$(pwd)/.devin/dev-publish/$SVC"
REMOTE_ART="$REPO_REMOTE/deploy/demo/dev-artifacts/$SVC"

echo "==> publish $PROJ"
rm -rf "$OUT"
dotnet publish "$PROJ" -c Release -o "$OUT" -v q

echo "==> upload → $HOST:dev-artifacts/$SVC"
$SSH "mkdir -p $REMOTE_ART/stage"
# rsync nếu host có, fallback tar-stream (không phụ thuộc rsync host-side)
if $SSH "command -v rsync >/dev/null"; then
  RSYNC_RSH="ssh -i $KEY -o StrictHostKeyChecking=no"
  if [ "$SVC" = khachlink ]; then SRC="$OUT/wwwroot/"; else SRC="$OUT/"; fi
  rsync -az --delete -e "$RSYNC_RSH" "$SRC" "$HOST:$REMOTE_ART/stage/"
else
  if [ "$SVC" = khachlink ]; then SRC_DIR="$OUT/wwwroot"; else SRC_DIR="$OUT"; fi
  tar -czf - -C "$SRC_DIR" . | $SSH "rm -rf $REMOTE_ART/stage && mkdir -p $REMOTE_ART/stage && tar -xzf - -C $REMOTE_ART/stage"
fi

if [ "$SVC" = khachlink ]; then
  echo "==> merge vào html/ (giữ guard/ + file-mounts khác)"
  $SSH "cd $REPO_REMOTE && \
    ART=deploy/demo/dev-artifacts/khachlink; \
    mkdir -p \$ART/html; \
    # init lần đầu: lấy guard/ từ image (publish wwwroot không chứa GuardApp)
    [ -d \$ART/html/guard ] || docker cp $CTR:/usr/share/nginx/html/guard \$ART/html/guard; \
    # clear html trừ guard, rồi copy stage vào
    find \$ART/html -mindepth 1 -maxdepth 1 ! -name guard -exec rm -rf {} + ; \
    cp -r \$ART/stage/. \$ART/html/; \
    # mount-order fix: dir mount (artifacts.yml) shadow file-mount appsettings.demo.json
    # → publish bản prod URL ghi đè; ép về demo appsettings sau mỗi deploy.
    cp deploy/demo/khachlink-appsettings.demo.json \$ART/html/appsettings.json"
else
  echo "==> promote stage → live"
  $SSH "cd $REPO_REMOTE && \
    ART=deploy/demo/dev-artifacts/$SVC; \
    find \$ART -mindepth 1 -maxdepth 1 ! -name stage -exec rm -rf {} + ; \
    cp -r \$ART/stage/. \$ART/"
fi

# Ensure container chạy với dev mounts (recreate nếu compose file đổi).
echo "==> up -d --no-deps $SVC (dev mounts)"
$SSH "cd $REPO_REMOTE && $COMPOSE up -d --no-deps $SVC"

if [ "$RESTART" = 1 ]; then
  echo "==> restart $CTR (load dll mới)"
  $SSH "docker restart $CTR"
fi

# O27: demo nginx resolve proxy_pass host 1 lần lúc start — recreate/restart đổi IP → 502
echo "==> nginx reload (O27 stale-IP fix)"
$SSH "docker exec demo-nginx-1 nginx -s reload" || echo "WARN: nginx reload failed"

# Smoke: health endpoint — retry tới 30s (container có thể chưa listen ngay)
echo "==> health check"
ok=0
for i in $(seq 1 10); do
  sleep 3
  case "$SVC" in
    khachlink) $SSH "docker exec $CTR wget -q --spider http://localhost/" 2>/dev/null && ok=1 ;;
    gateway)   curl -sf -o /dev/null "https://api2-demo.timlathay.com/health" 2>/dev/null && ok=1 ;;
    shoperp)   curl -sf -o /dev/null "https://app2-demo.timlathay.com/health" 2>/dev/null && ok=1 ;;
    *)         $SSH "docker exec $CTR true" 2>/dev/null && ok=1 ;;
  esac
  [ "$ok" = 1 ] && break
done
if [ "$ok" = 1 ]; then echo "OK $SVC healthy"; else echo "WARN: $SVC chưa healthy — check: ssh $HOST 'docker logs $CTR --tail 30'"; fi
echo "==> DONE $SVC"
