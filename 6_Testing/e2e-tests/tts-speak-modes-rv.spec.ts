import { test, expect } from '@playwright/test';

// TASK W3f — TTS speak modes RV (prod): Tắt | Tóm tắt | Đầy đủ + persist +
// stop affordance. Tenant: An Tâm (e2d91cdf) — Voice_Note_Enabled=true,
// AIChat_Enabled=true. Assert positive-data qua instrumented speechSynthesis
// (headless không phát audio — assert utterance text + call counts).
//
// Card: docs/AI/tasks/universal_ai_assistant/task_w3f_tts_speak_modes.md §7

// /a/{slug} nhận AssistantLink slug (không phải tenant slug) — rvAntamAi01x
// seeded cho An Tâm (e2d91cdf), IsActive=true trong AssistantLinks.
const LINK_URL = 'https://shopai.timlathay.com/a/rvAntamAi01x';
const MODE_KEY = 'vanan_ai_tts_mode';

// Bắt mọi utterance + cancel() → __ttsCalls[] (full text, không cắt).
async function instrumentTts(page: import('@playwright/test').Page) {
  await page.addInitScript(() => {
    (window as any).__ttsCalls = [] as string[];
    (window as any).__ttsCancelled = 0;
    const synth = window.speechSynthesis;
    if (synth?.speak) {
      const orig = synth.speak.bind(synth);
      synth.speak = (u: SpeechSynthesisUtterance) => {
        (window as any).__ttsCalls.push(u.text);
        return orig(u);
      };
    }
    if (synth?.cancel) {
      const origCancel = synth.cancel.bind(synth);
      synth.cancel = () => {
        (window as any).__ttsCancelled++;
        return origCancel();
      };
    }
  });
}

async function ttsCalls(page: import('@playwright/test').Page): Promise<string[]> {
  return page.evaluate(() => (window as any).__ttsCalls || []);
}

async function openWidget(page: import('@playwright/test').Page) {
  await page.goto(LINK_URL, { waitUntil: 'domcontentloaded' });
  // /a/{slug} = hosted assistant page → OpenPanel consume-once mở panel inline
  // (WorkspaceMode) — không có bubble floating; chờ WASM boot + panel render.
  await expect(page.locator('.vanan-ai-widget .vanan-ai-panel')).toBeVisible({ timeout: 90000 });
}

async function sendChat(page: import('@playwright/test').Page, text: string) {
  const widget = page.locator('.vanan-ai-widget');
  const input = widget.locator('.vanan-ai-panel input[type="text"], .vanan-ai-panel input:not([type]), .vanan-ai-panel textarea').first();
  await expect(input).toBeVisible({ timeout: 15000 });
  await input.fill(text);
  const sendBtn = widget.locator('button.vanan-ai-send').first();
  if (await sendBtn.isVisible().catch(() => false)) await sendBtn.click();
  else await input.press('Enter');
  const bubbles = widget.locator('.vanan-ai-msg-assistant .vanan-ai-bubble');
  await expect
    .poll(async () => (await bubbles.last().innerText().catch(() => '')).trim().length, { timeout: 90000 })
    .toBeGreaterThan(10);
}

test.describe('W3f TTS speak modes RV — An Tâm prod', () => {
  test('getMode default = summary (storage rỗng)', async ({ page }) => {
    await instrumentTts(page);
    await openWidget(page);
    const mode = await page.evaluate(() => (window as any).vananVoiceTts?.getMode?.());
    expect(mode).toBe('summary');
    // icon mặc định: bi-megaphone (không fill, không mute)
    const icon = page.locator("[data-testid='btn-tts-autospeak'] i");
    await expect(icon).toHaveClass(/bi-megaphone(?!-fill)/, { timeout: 15000 });
  });

  test('auto-speak summary → utterance ≤220 chars (nghe ý chính, không đọc hết)', async ({ page }) => {
    await instrumentTts(page);
    await openWidget(page);
    await sendChat(page, 'Quán có những loại trà nào, giá bao nhiêu? Kể chi tiết giúp tôi.');
    await expect.poll(async () => (await ttsCalls(page)).length, { timeout: 30000 }).toBeGreaterThan(0);
    const calls = await ttsCalls(page);
    const replyText = (await page.locator('.vanan-ai-msg-assistant .vanan-ai-bubble').last().innerText()).trim();
    // POSITIVE-DATA: utterance tồn tại và NGẮN HƠN reply gốc (hoặc ≤220 nếu reply ngắn)
    expect(calls[0].length).toBeLessThanOrEqual(220);
    if (replyText.length > 220) expect(calls[0].length).toBeLessThan(replyText.length);
    console.log(`[RV] summary utterance ${calls[0].length} chars vs reply ${replyText.length} chars`);
  });

  test('cycle → full → auto-speak đọc đầy đủ (không bị cắt 220)', async ({ page }) => {
    await instrumentTts(page);
    await openWidget(page);
    const btn = page.locator("[data-testid='btn-tts-autospeak']");
    await expect(btn.locator('i')).toHaveClass(/bi-megaphone(?!-fill)/, { timeout: 15000 });
    await btn.click(); // summary → full
    await expect(btn.locator('i')).toHaveClass(/bi-megaphone-fill/, { timeout: 10000 });
    const stored = await page.evaluate((k) => localStorage.getItem(k), MODE_KEY);
    expect(stored).toBe('full');

    await sendChat(page, 'Quán có những loại trà nào, giá bao nhiêu? Kể chi tiết giúp tôi.');
    await expect.poll(async () => (await ttsCalls(page)).length, { timeout: 30000 }).toBeGreaterThan(0);
    const calls = await ttsCalls(page);
    const replyText = (await page.locator('.vanan-ai-msg-assistant .vanan-ai-bubble').last().innerText()).trim();
    // full mode → utterance ≈ reply (sau sanitize; cho phép lệch nhỏ)
    expect(calls[0].length).toBeGreaterThan(Math.min(200, replyText.length * 0.5));
    console.log(`[RV] full utterance ${calls[0].length} chars vs reply ${replyText.length}`);
  });

  test('cycle → off → reload → vẫn off (persist) + không speak', async ({ page }) => {
    await instrumentTts(page);
    await openWidget(page);
    const btn = page.locator("[data-testid='btn-tts-autospeak']");
    await btn.click(); // summary → full
    await expect(btn.locator('i')).toHaveClass(/bi-megaphone-fill/, { timeout: 10000 });
    await btn.click(); // full → off
    await expect(btn.locator('i')).toHaveClass(/bi-volume-mute/, { timeout: 10000 });

    // persist qua reload
    await page.reload({ waitUntil: 'domcontentloaded' });
    const stored = await page.evaluate((k) => localStorage.getItem(k), MODE_KEY);
    expect(stored).toBe('off');
    // WASM page — voice-tts.js load async sau domcontentloaded; poll tới khi có.
    await expect
      .poll(async () => page.evaluate(() => (window as any).vananVoiceTts?.getMode?.()), { timeout: 30000 })
      .toBe('off');

    await openWidget(page);
    await expect(page.locator("[data-testid='btn-tts-autospeak'] i")).toHaveClass(/bi-volume-mute/, { timeout: 15000 });
    await sendChat(page, 'Xin chào');
    await page.waitForTimeout(4000); // chừng chắc không có utterance nào
    expect((await ttsCalls(page)).length).toBe(0);
  });

  test('đang đọc → nút Dừng → cancel() được gọi', async ({ page }) => {
    await instrumentTts(page);
    await openWidget(page);
    await sendChat(page, 'Kể cho tôi câu chuyện dài về quán, nguồn gốc và triết lý.');
    await expect.poll(async () => (await ttsCalls(page)).length, { timeout: 30000 }).toBeGreaterThan(0);
    const btn = page.locator("[data-testid='btn-tts-autospeak']");
    // đang đọc → icon stop
    await expect(btn.locator('i')).toHaveClass(/bi-stop-circle-fill/, { timeout: 15000 });
    await btn.click();
    await expect.poll(async () => page.evaluate(() => (window as any).__ttsCancelled), { timeout: 10000 }).toBeGreaterThan(0);
    await expect(btn.locator('i')).toHaveClass(/bi-megaphone(?!-fill)/, { timeout: 10000 }); // về summary icon
  });

  test('manual speaker per-message → đọc FULL dù mode off (D-W3f-5)', async ({ page }) => {
    await instrumentTts(page);
    await openWidget(page);
    const btn = page.locator("[data-testid='btn-tts-autospeak']");
    await btn.click(); await btn.click(); // summary→full→off
    await expect(btn.locator('i')).toHaveClass(/bi-volume-mute/, { timeout: 10000 });
    await sendChat(page, 'Quán có những loại trà nào? Kể chi tiết.');
    expect((await ttsCalls(page)).length).toBe(0); // auto-speak off

    const speaker = page.locator(".vanan-ai-msg-assistant [data-testid^='btn-tts-']").last();
    await speaker.click();
    await expect.poll(async () => (await ttsCalls(page)).length, { timeout: 15000 }).toBeGreaterThan(0);
    const calls = await ttsCalls(page);
    const replyText = (await page.locator('.vanan-ai-msg-assistant .vanan-ai-bubble').last().innerText()).trim();
    // manual = full — không phải bản 220-cap
    if (replyText.length > 230) expect(calls[0].length).toBeGreaterThan(220);
    console.log(`[RV] manual full utterance ${calls[0].length} chars`);
  });
});
