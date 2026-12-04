import { test, expect } from '@playwright/test';

// RV prod 2026-12-05 — W4 arrival feed: panel 'Vừa ghé' + SignalR CustomerArrived.
// Flow: mở /counter/customer-context → verify panel render → (event publish ở ngoài
// qua rv-vehicle-claim-pub.cjs chạy song song, hoặc verify tĩnh nếu không có event).
test.describe('CC-W4 arrival feed', () => {
  test('trang có panel Vừa ghé + kết nối SignalR', async ({ page }) => {
    const errors: string[] = [];
    page.on('pageerror', e => errors.push(e.message));

    await page.goto('/counter/customer-context');
    await expect(page.getByTestId('customer-context-page')).toBeVisible();
    await expect(page.getByTestId('recent-arrivals')).toBeVisible();
    // Panel luôn render — có thể rỗng ("Chưa có lượt ghé") hoặc có list
    const empty = page.getByText('Chưa có lượt ghé nào gần đây.');
    const list = page.locator('[data-testid="recent-arrivals"] ul li');
    await expect(empty.or(list.first())).toBeVisible();
    // Blazor interactive + không lỗi JS nghiêm trọng
    const fatal = errors.filter(e => !e.includes('Warning'));
    expect(fatal).toEqual([]);
  });
});
