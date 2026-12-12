import { test, expect } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

// QR-FIX (2026-12-12): entry "Quét QR" luôn hiện trên Home cho returning user
// (trước chỉ nằm trong new-user hero → user đã vào store không còn thấy scanner).
// Gated NavFlags.ShowScan — Reseller profile = true trên cả 2 instance prod.
//
// Public render test — không cần auth/seed. Self-gating theo tier.

const config = loadEnvConfig();
const reporter = new TestReporter('KhachLink Scan Entry E2E');

const KHACHLINK = process.env.KHACHLINK_URL || config.KHACHLINK_URL;

test.describe.configure({ mode: isTierEnabled('e2e') ? 'serial' : 'skip' });

test.describe('KhachLink Home scan entry (QR-FIX-2, Gate 4)', () => {
  test.beforeAll(async () => {
    if (!isTierEnabled('e2e')) {
      reporter.setArchitectDecision('Bypassed by Architect - E2E tests disabled');
      test.skip();
    }
    reporter.log(`Starting scan-entry E2E on ${KHACHLINK}/ ...`);
  });

  test('chip Quét QR hiện trên Home (ShowScan=true) → navigate /scan', async ({ page }) => {
    await page.goto(`${KHACHLINK}/`);
    await page.waitForLoadState('networkidle');

    // WASM boot: chờ commerce home render xong (search card luôn hiện).
    const chip = page.locator('[data-testid="home-scan-cta"]');
    await expect(chip).toBeVisible({ timeout: 30000 });
    await expect(chip).toHaveAttribute('href', '/scan');

    await chip.click();
    await page.waitForURL('**/scan', { timeout: 15000 });
    expect(page.url()).toContain('/scan');
  });
});
