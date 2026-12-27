# TASK CARD QC-C — QC ops runbook + demo-tenant guards

> Status: 🔵 READY (2026-12-27) — Depends: QC-A (scripts), gộp chung session với QC-A được.
> Phạm vi: `deploy/demo/README.md` section "QC mode" + guard snippet dùng chung
> + `qc-run.log` convention. KHÔNG code app.

---

## 1. README section "QC mode" (`deploy/demo/README.md`)

Thêm sau block "Lessons 2026-12-27":

```markdown
## QC mode (qc-environment-plan.md)

HP host = demo + QC target trên CÙNG stack — tách bằng tenant `0c0ffee0-…-c0fe`
(qc-cafe). Demo tenant `be8afcb1-…` là PROTECTED — mọi QC script refuse chạy vào đó.

### QC run chuẩn
1. `sudo systemctl stop dev-watch.timer`     # pin version — không auto-pull giữa run
2. `bash deploy/demo/qc-reset.sh snapshot pre-qc`
3. `bash deploy/demo/qc-seed.sh`              # idempotent, in QC_ENV block
4. `./dev-otp-window.sh 30`                   # hoặc DEV_SECRET_VALUE=... khớp GH secret
5. Chạy e2e TỪ NGOÀI: GH Actions `e2e-qc.yml` dispatch (hoặc spec từ máy dev)
6. `./dev-otp-window.sh`-đóng tự động hết giờ; verify: env count 0 + endpoint 404
7. `bash deploy/demo/qc-clean.sh`             # xoá transactional data QC tenant
   hoặc `qc-reset.sh restore pre-qc`          # nặng hơn: về nguyên snapshot
8. `sudo systemctl start dev-watch.timer`

### HARD RULES
- Demo tenant `be8afcb1` KHÔNG được ghi/xoá bởi QC flow — guard ở đầu mọi qc-*.sh.
- QC objects: tenant/plan/customer prefix `qc-`/`rv-` — dọn bằng qc-clean.sh.
- QC không chạy khi đang demo cho khách — check `~/demo-booked` hoặc hỏi trước.
- Forge webhook / backfill outbox / sqlite trực tiếp: CHỈ phạm vi QC tenant.
```

## 2. Guard snippet dùng chung (copy vào đầu mọi `qc-*.sh`)

```bash
DEMO_TENANT=be8afcb1-bdd3-4f24-9147-c1568c90b9b9
QC_TENANT="${QC_TENANT:-0c0ffee0-0000-4000-8000-00000000c0fe}"
if [ "$QC_TENANT" = "$DEMO_TENANT" ]; then
  echo "REFUSE: QC_TENANT trỏ vào demo tenant — abort." >&2; exit 2
fi
if systemctl is-active --quiet dev-watch.timer; then
  echo "WARN: dev-watch.timer đang chạy — version sẽ bị pull giữa QC run." >&2
  echo "      sudo systemctl stop dev-watch.timer trước khi QC." >&2
fi
```

## 3. `qc-run.log` convention

Mọi `qc-*.sh` append 1 dòng `~/qc-run.log`:
`2026-12-27T05:00Z qc-seed PASS tenant=qc-cafe steps=8`
Pattern PASS/FAIL count theo `rv-pr5b.sh` (hàm `ok()`/`bad()` + exit code = FAIL>0).

## 4. Acceptance criteria

- README có section QC mode + runbook đủ 8 bước.
- Guard refuse đúng: `QC_TENANT=be8afcb1… bash qc-seed.sh` → exit 2.
- dev-watch warning hiện khi timer active.
- qc-run.log append sau mỗi script run (PASS/FAIL parse được bằng grep).
