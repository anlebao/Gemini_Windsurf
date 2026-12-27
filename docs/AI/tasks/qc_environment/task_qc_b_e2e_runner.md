# TASK CARD QC-B — E2E runner ngoài box (GitHub Actions workflow_dispatch → demo)

> Status: 🔵 READY (2026-12-27) — Depends: QC-A (QC tenant + owner đã seed).
> Phạm vi: `.github/workflows/e2e-qc.yml` + env-ization specs trong `6_Testing/e2e-tests/`.
> KHÔNG cài Playwright lên host HP (2 cores/4GB — plan §0), KHÔNG lên máy dev local.

---

## 1. `.github/workflows/e2e-qc.yml` (MỚI)

```yaml
name: E2E QC (demo host)
on:
  workflow_dispatch:
    inputs:
      spec:        { default: "priority-vip-silo*.spec.ts" }
      base_url:    { default: "https://app2-demo.timlathay.com" }
      api_url:     { default: "https://api2-demo.timlathay.com" }
      tenant_id:   { default: "0c0ffee0-0000-4000-8000-00000000c0fe" }
environment: qc-demo        # secrets scoped — xem §3
jobs:
  e2e:
    runs-on: ubuntu-latest
    timeout-minutes: 30
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-node@v4
        with: { node-version: 20, cache: npm, cache-dependency-path: 6_Testing/package-lock.json }
      - run: npm ci
        working-directory: 6_Testing
      - run: npx playwright install --with-deps chromium
        working-directory: 6_Testing
      - run: npx playwright test ${{ inputs.spec }} --reporter=line
        working-directory: 6_Testing
        env:
          QC_BASE_URL: ${{ inputs.base_url }}
          QC_API_URL: ${{ inputs.api_url }}
          QC_TENANT_ID: ${{ inputs.tenant_id }}
          DEV_SECRET: ${{ secrets.QC_DEV_SECRET }}
          SYSADMIN_EMAIL: ${{ secrets.QC_SYSADMIN_EMAIL }}
          SYSADMIN_PASSWORD: ${{ secrets.QC_SYSADMIN_PASSWORD }}
          INTERNAL_API_KEY: ${{ secrets.QC_INTERNAL_API_KEY }}
      - uses: actions/upload-artifact@v4
        if: always()
        with: { name: qc-e2e-${{ github.run_id }}, path: 6_Testing/test-results/, retention-days: 14 }
```

- `environment: qc-demo` → secrets/vars scoped, có thể gắn required reviewers sau.
- `concurrency: qc-demo` (group cố định) — chặn 2 run song song đập vào cùng stack 4GB.

## 2. Spec env-ization (`6_Testing/e2e-tests/`)

Specs hiện hardcode/guess base-url + tenant. Chuẩn hoá:

- `playwright.config.ts`: đọc `QC_BASE_URL`/`QC_API_URL` (fallback giá trị demo
  hiện có — giữ chạy được ngoài QC context).
- `priority-vip-silo.spec.ts` + `priority-vip-silo-owner.spec.ts`: tenant id từ
  `QC_TENANT_ID`; customer fixture đổi pattern phone `qc-*` prefix.
- Contract cũ giữ nguyên — spec phải vẫn graceful-skip khi thiếu secret
  (owner spec skip trên Release không có dev-login — giữ hành vi PR7F).
- **Mask rule:** spec KHÔNG print token/secret vào stdout — đã log thì redact.

## 3. GitHub `qc-demo` environment secrets (ops, nhập tay — KHÔNG commit)

| Secret | Nguồn |
|---|---|
| `QC_DEV_SECRET` | giá trị ngẫu nhiên — khi chạy: mở dev-otp-window với CÙNG giá trị trên host |
| `QC_SYSADMIN_EMAIL`/`QC_SYSADMIN_PASSWORD` | rv-sysadmin@vanan.vn (disposable account đã có) |
| `QC_INTERNAL_API_KEY` | `INTERNAL_API_KEY` từ `.env.demo` trên host |

**Discipline:** `QC_DEV_SECRET` trên GH là giá trị CHUẨN BỊ sẵn; window trên host
vẫn mở/đóng bằng tay (`dev-otp-window.sh <min>`) — workflow không SSH vào LAN host.
Đổi secret → đổi cả hai chỗ. (Tương lai: tunnel SSH runner → có thể tự động; defer.)

## 4. DevSecret mismatch giữa GH và host?

`dev-otp-window.sh` hiện tự sinh secret → cần sửa nhỏ: chấp nhận override
`DEV_SECRET_VALUE` env (`SECRET="${DEV_SECRET_VALUE:-$(openssl rand -hex 16)}"`)
để truyền giá trị khớp `QC_DEV_SECRET` trên GH. Đây là change duy nhất vào
script hiện có — giữ backward compat (không set → random như cũ).

## 5. Acceptance criteria

- Dispatch `e2e-qc.yml` với defaults → `priority-vip-silo.spec.ts` xanh từ runner GH.
- Spec chạy local (`QC_BASE_URL=... npx playwright test`) vẫn hoạt động như cũ.
- Artifact test-results upload kể cả khi fail.
- Không secret nào xuất hiện trong workflow log (GH auto-mask env secrets, verify bằng mắt 1 run).
- 2 dispatch liên tiếp: run 2 queue/serialized (concurrency group), không đá nhau.

## 6. Out of scope (ghi rõ)

- Playwright trên host HP hay máy dev — KHÔNG (plan §0).
- Tự động mở/đóng dev-token window từ workflow — cần SSH vào LAN; defer đến khi
  có tunnel/bastion (edge-cell WG hub là candidate sau S2).
