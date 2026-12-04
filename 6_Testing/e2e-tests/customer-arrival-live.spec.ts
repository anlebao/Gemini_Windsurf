import { test, expect } from '@playwright/test';
import { execSync } from 'child_process';

// RV prod realtime — mở panel, publish claim event qua NATS tunnel,
// verify dòng mới TỰ XUẤT HIỆN không cần reload (SignalR CustomerArrived).
test.describe('CC-W4 realtime', () => {
  test('claim event → panel tự cập nhật', async ({ page }) => {
    await page.goto('/counter/customer-context');
    await expect(page.getByTestId('recent-arrivals')).toBeVisible();
    const before = await page.locator('[data-testid="recent-arrivals"] ul li').count();

    // Publish claim — biển số synthetic duy nhất
    const plate = '59P1' + String(Date.now()).slice(-5);
    execSync(
      `node rv-vehicle-claim-pub.cjs --tenant 6aaf19e4-8b55-48cd-94d7-b61c96a2d66d ` +
      `--session ${crypto.randomUUID()} --customer ${crypto.randomUUID()} --plate ${plate} --issued-min-ago 2`,
      { cwd: __dirname + '/..' }
    );

    // Panel tự cập nhật qua SignalR — đợi tối đa 15s
    const row = page.locator('[data-testid="recent-arrivals"] ul li', { hasText: plate });
    await expect(row).toBeVisible({ timeout: 15000 });
    expect(await page.locator('[data-testid="recent-arrivals"] ul li').count()).toBeGreaterThan(before);

    // V5b: Confirmed claim → popup card tự bật (arrival-popups), 15s sau tự thu nhỏ
    const popup = page.locator('[data-testid="arrival-popup"]', { hasText: plate });
    await expect(popup).toBeVisible({ timeout: 5000 });
    await popup.getByRole('button', { name: 'Xem chi tiết' }).click();
    await page.waitForTimeout(1500);
  });
});
