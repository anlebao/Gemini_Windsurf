# tools/bct — Ops tooling hồ sơ TMĐT (Bộ Công Thương)

Internal ops scripts cho dịch vụ concierge "hồ sơ TMĐT trọn gói".
Xem `SOP.md` cho quy trình đầy đủ, `docs/AI/tasks/bct_compliance/task_bct_concierge_mvp.md` cho contract.

## Setup

```bash
cd tools/bct
npm i
npx playwright install chromium   # hoặc truyền --chrome "/path/to/chrome" khi chạy
```

## Scripts

| Script | Việc |
|---|---|
| `generate-pages.mjs` | Render 10 trang legal từ skill templates + profile → upsert admin endpoint (hoặc `--dry-run`) |
| `audit-site.cjs` | Audit storefront: legal pages 200+nội dung thật, footer đủ field, checkbox checkout |
| `capture-pages.cjs` | Chụp các trang → 8 PDF đúng thứ tự dòng đính kèm (`dossier-map.json`) |

## Không commit

`tmdt-profile.json`, `out/`, secrets — đã gitignore. Token qua env `BCT_ADMIN_TOKEN` hoặc `--token`, không hardcode.
