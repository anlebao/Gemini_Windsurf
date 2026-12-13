import { test, expect } from '@playwright/test';

// RV (2026-12-13): concierge timlathay.com — fix `733cd47a`
// ① voice input/TTS hiện (VoiceEnabled=true + voice-tts.js)
// ② auto-scroll sau reply (realtime.js scrollToBottom)
// ③ nút clear chat (btn-clear-chat → session mới, welcome về)
// Surface: https://timlathay.com — AiChatWidget channel=directory_concierge,
// TenantId=Guid.Empty, InteractiveServer island.

const BASE = 'https://timlathay.com';
const SCROLL_ID = 'vanan-ai-scroll';

async function instrumentTts(page: import('@playwright/test').Page) {
  await page.addInitScript(() => {
    (window as any).__ttsCalls = [] as string[];
    const synth = window.speechSynthesis;
    if (synth?.speak) {
      const orig = synth.speak.bind(synth);
      synth.speak = (u: SpeechSynthesisUtterance) => {
        (window as any).__ttsCalls.push(u.text);
        return orig(u);
      };
    }
  });
}

// Island SSR→upgrade gap: click retry-loop (lesson DIR-C1).
async function openConcierge(page: import('@playwright/test').Page) {
  await page.goto(BASE, { waitUntil: 'domcontentloaded' });
  const bubble = page.locator('.vanan-ai-widget .vanan-ai-bubble-btn');
  await expect(bubble).toBeVisible({ timeout: 90000 });
  // click() mặc định timeout 30s — island upgrade gap có thể làm click treo;
  // timeout ngắn + retry tổng ~120s đủ cho cold-start post-deploy.
  const deadline = Date.now() + 120_000;
  while (Date.now() < deadline) {
    await bubble.click({ timeout: 3000 }).catch(() => {});
    if (await page.locator('.vanan-ai-panel').isVisible().catch(() => false)) return;
    await page.waitForTimeout(2000);
  }
  await expect(page.locator('.vanan-ai-panel')).toBeVisible({ timeout: 15000 });
}

// Real msgs = direct child của .vanan-ai-messages; welcome-greeting render bên
// trong .vanan-ai-welcome (cùng class .vanan-ai-msg — chỉ hiện khi list rỗng).
// Đếm .vanan-ai-msg trần sẽ tính cả greeting → assert +2 không bao giờ đạt
// (welcome ẩn khi có msg → count đi 1→2 thay vì 1→3).
const REAL_MSGS = '.vanan-ai-messages > .vanan-ai-msg';

async function sendConciergeChat(page: import('@playwright/test').Page, text: string) {
  const input = page.locator('.vanan-ai-panel input[type="text"], .vanan-ai-panel input:not([type]), .vanan-ai-panel textarea').first();
  const before = await page.locator(REAL_MSGS).count();
  const deadline = Date.now() + 90_000;
  // send click dead khi circuit đang reconnect → retry tới khi user msg lên.
  while (Date.now() < deadline) {
    await input.fill(text).catch(() => {});
    const sendBtn = page.locator('button.vanan-ai-send').first();
    if (await sendBtn.isVisible().catch(() => false)) await sendBtn.click({ timeout: 3000 }).catch(() => {});
    else await input.press('Enter').catch(() => {});
    await page.waitForTimeout(2500);
    if ((await page.locator(REAL_MSGS).count()) > before) break;
  }
  await expect(page.locator(REAL_MSGS)).toHaveCount(before + 2, { timeout: 90000 });
  const b = page.locator(`${REAL_MSGS}.vanan-ai-msg-assistant .vanan-ai-bubble`).last();
  await expect
    .poll(async () => (await b.innerText().catch(() => '')).trim().length, { timeout: 30000 })
    .toBeGreaterThan(10);
}

test.describe('Concierge UX fix RV — timlathay.com prod', () => {
  test('① scripts loaded: vananRealtime + vananVoiceTts tồn tại', async ({ page }) => {
    await page.goto(BASE, { waitUntil: 'domcontentloaded' });
    await expect
      .poll(async () => page.evaluate(() => ({
        rt: typeof (window as any).vananRealtime?.scrollToBottom,
        tts: typeof (window as any).vananVoiceTts?.speak,
        vi: typeof (window as any).vananVoiceInput?.isSupported,
      })), { timeout: 30000 })
      .toEqual({ rt: 'function', tts: 'function', vi: 'function' });
  });

  test('② TTS mode button + mic hiện trong panel (VoiceEnabled=true)', async ({ page }) => {
    await openConcierge(page);
    await expect(page.locator("[data-testid='btn-tts-autospeak']")).toBeVisible({ timeout: 30000 });
    // mic chỉ hiện khi SpeechRecognition có — assert nếu supported
    const speechOk = await page.evaluate(() => (window as any).vananVoiceInput?.isSupported?.() ?? false);
    if (speechOk) await expect(page.locator('.vanan-ai-mic')).toBeVisible({ timeout: 10000 });
  });

  test('③ auto-scroll: sau reply scroll container ở bottom', async ({ page }) => {
    await openConcierge(page);
    // gửi vài tin cho đủ cao overflow
    await sendConciergeChat(page, 'Xin chào, timlathay là gì?');
    await sendConciergeChat(page, 'Tôi muốn tìm quán cafe gần đây, giới thiệu chi tiết.');

    const near = await page.evaluate((id) => {
      const el = document.getElementById(id);
      if (!el) return { found: false, top: 0, height: 0 };
      return { found: true, top: el.scrollTop, height: el.scrollHeight - el.clientHeight };
    }, SCROLL_ID);
    expect(near.found).toBeTruthy();
    expect(near.top).toBeGreaterThan(near.height - 80); // tolerance 80px
    console.log(`[RV] scroll ${near.top}/${near.height}`);
  });

  test('④ clear chat: reply biến mất, welcome state về, session mới', async ({ page }) => {
    await openConcierge(page);
    await sendConciergeChat(page, 'Xin chào');
    const replyCount = await page.locator(`${REAL_MSGS} .vanan-ai-bubble`).count();
    expect(replyCount).toBeGreaterThan(0);
    const oldSession = await page.evaluate(() => localStorage.getItem('vanan_concierge_session'));

    // Circuit reconnect gap → click có thể dead; retry tới khi session
    // thật sự đổi (handler chạy = setItem session mới). Idempotent.
    const deadline = Date.now() + 60_000;
    let newSession = oldSession;
    while (Date.now() < deadline) {
      await page.locator("[data-testid='btn-clear-chat']").click({ timeout: 3000 }).catch(() => {});
      await page.waitForTimeout(1500);
      newSession = await page.evaluate(() => localStorage.getItem('vanan_concierge_session'));
      if (newSession && newSession !== oldSession) break;
    }
    expect(newSession).toBeTruthy();
    expect(newSession).not.toBe(oldSession);

    await expect(page.locator('.vanan-ai-welcome')).toBeVisible({ timeout: 15000 });
    console.log(`[RV] session ${oldSession?.slice(0, 8)}→${newSession?.slice(0, 8)}`);
  });

  test('⑤ TTS hoạt động sau fix scripts: reply → utterance được tạo', async ({ page }) => {
    await instrumentTts(page);
    await openConcierge(page);
    await sendConciergeChat(page, 'Xin chào, bạn là ai?');
    await expect
      .poll(async () => page.evaluate(() => ((window as any).__ttsCalls || []).length), { timeout: 30000 })
      .toBeGreaterThan(0);
    const calls = await page.evaluate(() => (window as any).__ttsCalls);
    expect(calls[0].length).toBeLessThanOrEqual(220); // summary mode default (W3f)
  });
});
