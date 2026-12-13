import { test, expect, Page } from '@playwright/test';

// Task AI-P12 RV — 4-tab knowledge UX + file upload on production.
// Two auth contexts:
//   auth/rv-platformai-admin.json — rv-sysadmin, NO impersonate (platform-ai = SystemAdmin policy)
//   auth/rv-tenantai-admin.json   — rv-sysadmin impersonating An Tâm (tenant-ai = Owner context)
// Positive-data asserts: tabs render, file upload fills textarea, RBAC deny while impersonated.

test.describe('Platform AI knowledge — SystemAdmin surface', () => {
  test.use({ storageState: 'auth/rv-platformai-admin.json' });

  test('sitemap shows platform-ai link (SystemAdmin only)', async ({ page }) => {
    await page.goto('/sitemap');
    await page.waitForLoadState('networkidle');
    await expect(page.getByTestId('link-admin-platform-ai')).toBeVisible({ timeout: 20000 });
  });

  test('hub /admin/platform-ai renders', async ({ page }) => {
    await page.goto('/admin/platform-ai');
    await page.waitForLoadState('networkidle');
    await expect(page).not.toHaveURL(/login|denied|sitemap/i);
    await expect(page.locator('body')).toContainText(/AI|Trợ lý/i, { timeout: 20000 });
  });

  test('knowledge page renders 4 tabs', async ({ page }) => {
    await page.goto('/admin/platform-ai/knowledge');
    await page.waitForLoadState('networkidle');
    await expect(page.getByTestId('tenant-ai-knowledge')).toBeVisible({ timeout: 20000 });
    for (const t of ['tab-add', 'tab-extract', 'tab-pending', 'tab-docs'])
      await expect(page.getByTestId(t)).toBeVisible();
    // default = pending
    await expect(page.getByTestId('tab-pending')).toHaveClass(/active/);
  });

  test('file upload fills content + auto-title (.txt)', async ({ page }) => {
    await page.goto('/admin/platform-ai/knowledge');
    await page.waitForLoadState('networkidle');
    await page.getByTestId('tab-add').click();
    await expect(page.getByTestId('input-doc-file')).toBeVisible({ timeout: 15000 });
    const body = 'Chính sách đổi trả: khách được đổi trong 7 ngày nếu còn hoá đơn.';
    const file = { name: 'chinh-sach-doi-tra.txt', mimeType: 'text/plain', buffer: Buffer.from(body, 'utf-8') };
    // Retry: setInputFiles can fire while Blazor's InputFile change-wiring is still
    // being registered after the tab render — a change event in that gap is dropped.
    for (let i = 0; i < 4; i++) {
      await page.setInputFiles('[data-testid="input-doc-file"]', file);
      try {
        await expect(page.getByTestId('input-doc-content')).toHaveValue(body, { timeout: 8000 });
        break;
      } catch (e) { if (i === 3) throw e; }
    }
    await expect(page.getByTestId('input-doc-title')).toHaveValue(/chinh-sach-doi-tra/i);
  });

  test('extract tab retains extract card', async ({ page }) => {
    await page.goto('/admin/platform-ai/knowledge');
    await page.waitForLoadState('networkidle');
    await page.getByTestId('tab-extract').click();
    await expect(page.getByTestId('card-extract')).toBeVisible({ timeout: 15000 });
    await expect(page.getByTestId('input-extract-source')).toBeVisible();
  });

  test('docs tab lazy-loads doc list', async ({ page }) => {
    await page.goto('/admin/platform-ai/knowledge');
    await page.waitForLoadState('networkidle');
    await page.getByTestId('tab-docs').click();
    // list card or empty-state — either proves the tab switched without error
    await expect(page.locator('[data-testid="card-docs"], [data-testid="tenant-ai-knowledge"] .alert-info').first())
      .toBeVisible({ timeout: 20000 });
  });
});

test.describe('Tenant AI knowledge — Owner surface + RBAC negative', () => {
  test.use({ storageState: 'auth/rv-tenantai-admin.json' });

  test('/admin/tenant-ai/knowledge renders 4 tabs (impersonated owner)', async ({ page }) => {
    await page.goto('/admin/tenant-ai/knowledge');
    await page.waitForLoadState('networkidle');
    await expect(page.getByTestId('tenant-ai-knowledge')).toBeVisible({ timeout: 20000 });
    for (const t of ['tab-add', 'tab-extract', 'tab-pending', 'tab-docs'])
      await expect(page.getByTestId(t)).toBeVisible();
  });

  test('platform-ai hidden from sitemap + page denied while impersonated', async ({ page }) => {
    await page.goto('/sitemap');
    await page.waitForLoadState('networkidle');
    await expect(page.getByTestId('link-admin-platform-ai')).toHaveCount(0);

    await page.goto('/admin/platform-ai/knowledge');
    await page.waitForLoadState('networkidle');
    // denied → must NOT contain the knowledge component
    await expect(page.getByTestId('tenant-ai-knowledge')).toHaveCount(0);
  });
});
