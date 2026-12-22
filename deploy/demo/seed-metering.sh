#!/usr/bin/env bash
# seed-metering.sh — repeatable metering catalog seeder (rate-cards + topup-config + packages).
#
# Idempotent: per serviceCode — missing → POST · drifted → PATCH (append-only version mới)
# · head khớp → skip. An toàn chạy lại nhiều lần (yêu cầu seeding lặp lại).
#
# Chạy TRÊN HOST demo (vanan@192.168.1.146) tại ~/repo:
#   ./deploy/demo/seed-metering.sh
# hoặc remote từ Windows:  ssh -i ~/.ssh/vanan_demo_key vanan@192.168.1.146 'bash -s' < deploy/demo/seed-metering.sh
#
# Key admin đọc từ deploy/demo/.env.demo (METERING_ADMIN="sysadmin:<key>") —
# KHÔNG BAO GIỜ in giá trị. HTTP đi qua `docker exec demo-metering-1 curl` vì
# metering chỉ listen internal (vanan-net), không publish port — đúng design.
set -euo pipefail

ENV_FILE="${METERING_ENV_FILE:-$HOME/repo/deploy/demo/.env.demo}"
CTR="${METERING_CTR:-demo-metering-1}"
BASE="http://localhost:5050"

# ── extract admin caller id + key (không echo) ──────────────────────────────
ADMIN_LINE="$(grep -E '^METERING_ADMIN=' "$ENV_FILE" | head -1 | cut -d= -f2-)"
if [ -z "$ADMIN_LINE" ]; then
  echo "FATAL: METERING_ADMIN không có trong $ENV_FILE"; exit 1
fi
CALLER_ID="${ADMIN_LINE%%:*}"
CALLER_KEY="${ADMIN_LINE#*:}"
if [ -z "$CALLER_ID" ] || [ -z "$CALLER_KEY" ] || [ "$CALLER_ID" = "$CALLER_KEY" ]; then
  echo "FATAL: METERING_ADMIN sai format 'id:key'"; exit 1
fi
echo "==> admin caller: $CALLER_ID (key len ${#CALLER_KEY})"

# ── http helpers qua docker exec (metering internal-only) ───────────────────
api() { # api <METHOD> <PATH> [json-body]
  local method="$1" path="$2" body="${3:-}"
  if [ -n "$body" ]; then
    printf '%s' "$body" | docker exec -i "$CTR" sh -c \
      "curl -fsS -X '$method' -H 'X-Caller-Id: $CALLER_ID' -H 'X-Metering-Key: $CALLER_KEY' -H 'Content-Type: application/json' --data-binary @- '$BASE$path'" 2>/dev/null
  else
    docker exec -i "$CTR" sh -c \
      "curl -fsS -X '$method' -H 'X-Caller-Id: $CALLER_ID' -H 'X-Metering-Key: $CALLER_KEY' '$BASE$path'" 2>/dev/null
  fi
}

# health first
if ! api GET /v1/health >/dev/null; then
  echo "FATAL: metering không healthy qua $CTR"; exit 1
fi
echo "==> metering healthy"

# ── catalog: serviceCode|meterUnit|creditRate|enforcement|label ─────────────
# 1 credit = 1,000đ. Deny = chặn khi hết credit; MeterOnly = chỉ đo + cảnh báo.
CATALOG=(
  # Nhóm A — AI/LLM (cost biên thật mỗi lần dùng)
  "concierge.chat|message|2|Deny|AI concierge — tin nhắn chat"
  "concierge.intent|event|1|Deny|AI concierge — xử lý intent"
  "voice.call|minute|3|Deny|Cuộc gọi voice realtime (STT + infra)"
  "feature.ocr|page|3|Deny|OCR hóa đơn/CCCD bằng vision AI"
  "conversation.started|conversation|5|Deny|TenantAI — phiên tư vấn kinh doanh"
  # Nhóm B — media/camera (storage + băng thông thật)
  "live.minutes|minute|0.5|Deny|Xem camera trực tiếp"
  "clip.bytes|byte|0.000000005|Deny|Lưu trữ video clip (~5 credits/GB)"
  "photo.bytes|byte|0.000000002|Deny|Ảnh bằng chứng (~2 credits/GB)"
  "delivery.evidence|event|0.2|Deny|Evidence chain giao hàng"
  # Nhóm C — feature cao cấp (giá trị thay thế lao động/phần mềm)
  "feature.accounting|use|1|Deny|Engine kế toán HKD"
  "feature.financial|use|1|Deny|Báo cáo tài chính"
  "priority.membership|use|2|Deny|Module Priority (USP nền tảng)"
  "feature.loyalty|use|0.5|Deny|Chương trình loyalty"
  "feature.inventory|use|0.5|Deny|Quản lý kho"
  "feature.booking|use|0.5|Deny|Đặt lịch booking"
  # Nhóm D — traffic nền (meter khối lượng, giới hạn free-tier)
  "store.visit|visit|0.05|MeterOnly|Lượt ghé cửa hàng"
  "context.panel.shown|view|0.1|MeterOnly|Customer context panel hiển thị"
  "priority.checkin|checkin|0.1|MeterOnly|Priority check-in"
  # Nhóm E — giá trị thị trường VN cao (seed sẵn, emit sau)
  "einvoice.issue|invoice|1|Deny|Phát hành hóa đơn điện tử (bắt buộc pháp luật)"
  "sms.send|message|0.5|Deny|Gửi SMS thông báo"
  "zns.send|message|0.5|Deny|Gửi Zalo ZNS"
  "email.send|message|0.1|Deny|Gửi email giao dịch"
)

EFFECTIVE_FROM="2026-01-01T00:00:00Z"
AUDIT="actor:seed-metering.sh | repeat-seed catalog v1"

echo "==> seed rate-cards (${#CATALOG[@]} mã)"
EXISTING="$(api GET '/v1/rate-cards?includeInactive=true' || echo '[]')"

created=0; patched=0; skipped=0; failed=0
for row in "${CATALOG[@]}"; do
  IFS='|' read -r code unit rate enforce label <<< "$row"

  # tìm head hiện tại của serviceCode (active mới nhất)
  head_json="$(python3 -c "
import json, sys
try: cards = json.loads(sys.argv[1])
except Exception: cards = []
cands = [c for c in cards if c.get('serviceCode') == '$code']
if cands:
    c = cands[0]
    print(json.dumps({'id': c['id'], 'rate': str(c['creditRate']), 'enf': c['enforcement']}))
" "$EXISTING" 2>/dev/null)"

  if [ -z "$head_json" ]; then
    body="$(python3 -c "
import json
print(json.dumps({'serviceCode': '$code', 'meterUnit': '$unit', 'creditRate': float('$rate'),
  'enforcement': '$enforce', 'effectiveFrom': '$EFFECTIVE_FROM', 'label': '''$label''',
  'auditNote': '$AUDIT'}))")"
    if api POST /v1/rate-cards "$body" >/dev/null; then
      echo "  + $code ($rate/$unit, $enforce) — created"; created=$((created+1))
    else
      echo "  ! $code — POST FAILED"; failed=$((failed+1))
    fi
    continue
  fi

  # so khớp head: rate + enforcement đúng → skip; sai → PATCH version mới
  match="$(python3 -c "
import json, sys
h = json.loads(sys.argv[1])
same = abs(float(h['rate']) - float('$rate')) < 1e-12 and h['enf'] == '$enforce'
print('yes' if same else 'no')
" "$head_json" 2>/dev/null)"

  if [ "$match" = "yes" ]; then
    echo "  = $code — khớp, skip"; skipped=$((skipped+1))
  else
    hid="$(python3 -c "import json,sys; print(json.loads(sys.argv[1])['id'])" "$head_json")"
    body="$(python3 -c "
import json
print(json.dumps({'creditRate': float('$rate'), 'meterUnit': '$unit', 'enforcement': '$enforce',
  'label': '''$label''', 'auditNote': '$AUDIT'}))")"
    if api PATCH "/v1/rate-cards/$hid" "$body" >/dev/null; then
      echo "  ~ $code — drifted, patched version mới"; patched=$((patched+1))
    else
      echo "  ! $code — PATCH FAILED"; failed=$((failed+1))
    fi
  fi
done
echo "==> rate-cards: +$created created · ~$patched patched · =$skipped skipped · !$failed failed"

# ── topup-config: 1 credit = 1,000đ, VA Tingee demo ─────────────────────────
echo "==> seed topup-config"
TC_BODY='{"bankCode":"MB","bankName":"MB Bank","accountNumber":"VQRQANSQG9134","accountName":"VANAN DEMO","vndPerCredit":1000,"vaPollEnabled":false}'
if api PUT /v1/topup-config "$TC_BODY" >/dev/null; then
  echo "  + topup-config ok (1 credit = 1,000đ)"
else
  echo "  ! topup-config FAILED"; failed=$((failed+1))
fi

# ── packages: gói càng lớn càng rẻ/credit (P11) ─────────────────────────────
echo "==> seed packages"
# code|name|priceVnd|credits|validityDays|sortOrder
PACKAGES=(
  "goi-starter|Gói Khởi Đầu — 1.000 credits|1100000|1000|30|1"
  "goi-pro|Gói Chuyên Nghiệp — 5.000 credits|5000000|5000|90|2"
  "goi-business|Gói Doanh Nghiệp — 20.000 credits|18000000|20000|180|3"
)
for row in "${PACKAGES[@]}"; do
  IFS='|' read -r code name price credits days sort <<< "$row"
  body="$(python3 -c "
import json
print(json.dumps({'name': '$name', 'priceVnd': float('$price'), 'credits': float('$credits'),
  'validityDays': int('$days'), 'sortOrder': int('$sort'), 'isActive': True}))")"
  if api PUT "/v1/admin/packages/$code" "$body" >/dev/null; then
    echo "  + $code ($credits credits / ${price}đ / ${days}d)"
  else
    echo "  ! $code FAILED"; failed=$((failed+1))
  fi
done

# ── verify: đếm lại trạng thái cuối ─────────────────────────────────────────
echo "==> verify"
FINAL="$(api GET '/v1/rate-cards?includeInactive=false' || echo '[]')"
python3 -c "
import json
cards = json.loads('''$FINAL''') if '''$FINAL''' else []
print(f'  active rate-cards: {len(cards)}')
seen = {}
for c in cards: seen.setdefault(c['serviceCode'], 0)
print(f'  distinct service codes: {len(seen)}')
" 2>/dev/null || echo "  (verify parse skipped)"

echo ""
if [ "$failed" = 0 ]; then
  echo "SEED OK — repeatable, chạy lại bất cứ lúc nào"
else
  echo "SEED CÓ $failed LỖI — xem dòng '!' phía trên"; exit 1
fi
