# TASK W3f: TTS SPEAK MODES — Tắt / Tóm tắt / Đầy đủ + persist + dễ dừng

> Wave: W3d-follow-up · Mode: IMPLEMENT (TDD) · Created: 2026-12-13
> Status: **DONE + RV PROD 6/6** · Decisions: user chốt 2026-12-13
> Deploy: commit `1559df2a` → CD run `49095026362` SUCCESS (2026-12-13).
> Context: auto-speak (W3d) đọc TOÀN BỘ câu trả lời → gây phiền; user muốn
> nghe ý chính hoặc tắt dễ dàng. Widget + JS shared trong UI.Platform →
> 1 thay đổi áp cho mọi surface (Directory concierge island, KhachLink
> /a/{slug} + storefront, ShopERP).

## 1. Mục tiêu

1. Auto-speak không đọc hết — 3 mode: **Tắt | Tóm tắt | Đầy đủ**.
2. Mode được **persist** (localStorage) — tắt 1 lần dùng mãi.
3. **Dừng đọc** luôn thấy/dễ bấm khi TTS đang chạy.

## 2. Audit findings (2026-12-13 — ĐÃ KIỂM CHỨNG)

| Đã có | Vị trí |
|---|---|
| `vananVoiceTts.speak(text)` — sanitize markdown, VN currency→words, cap 600 chars, cancel-overlap | `UI.Platform/wwwroot/js/voice-tts.js` |
| `_autoSpeak = true` default → `SpeakAutoAsync(result.Answer)` đọc full | `AiChatWidget.razor:455,691,820` |
| Toggle megaphone (`btn-tts-autospeak`) + per-message speaker (`btn-tts-{i}`) | `AiChatWidget.razor:250,292` |
| `stop()` tồn tại; gọi trong `SwitchToHuman` | `voice-tts.js`, `AiChatWidget.razor:699` |
| Contract `AiChatResult` chỉ có `Answer` — chưa có summary field | `IAiChatClient.cs:66` |

**Gaps:** không persist mode · không có mức "đọc ít" · không biết "đang nói"
(SpeechSynthesis không phản hồi onend về Blazor) · bubble đóng chưa chắc đã stop.

## 3. Decisions (user chốt 2026-12-13)

- **D-W3f-1 — Default = "Tóm tắt"** cho device chưa có pref (thay "Đầy đủ" hiện tại). Lý do: full-read đang gây phiền; tóm tắt vẫn nghe ý chính ngay.
- **D-W3f-2 — Tóm tắt = heuristic client-side** (câu đầu + bullet labels), KHÔNG gọi LLM.
- **D-W3f-3 — Option B deferred + metering bắt buộc**: `spoken_summary` field do vanan-ai sinh tốn token mỗi reply → khi implement phải wire metering feature `ai.*` (đọc `.devin/rules/metering.md` trước — wallet deny-gate + fail-open pattern). Card riêng khi làm.
- **D-W3f-4 — Persist `localStorage` `vanan_ai_tts_mode`** — per-device, không cần server state/tenant setting.
- **D-W3f-5 — Manual speaker button giữ FULL read**: bấm loa ở 1 tin = chủ đích nghe hết; mode chỉ áp cho auto-speak.

## 4. Thiết kế

### 4.1 `voice-tts.js` — thêm mode + summary + events

```js
MODES = { OFF:'off', SUMMARY:'summary', FULL:'full' }
KEY   = 'vanan_ai_tts_mode'

getMode()        → localStorage[KEY] || 'summary'   // D-W3f-1 default
setMode(mode)    → localStorage[KEY] = mode
isSpeaking()     → speechSynthesis.speaking || .pending

summarize(text)  → heuristic (pure fn, expose để test):
  1. sanitize() như hiện tại
  2. câu đầu tiên (tới '.', '!', '?' đầu) — cap 160 chars
  3. + label các bullet: với mỗi dòng '- **X**:' hoặc 'X:' trong gốc,
     lấy X (cap 4 label, mỗi label ≤40 chars)
  4. tổng cap 220 chars → '…'
  Fallback: không tách được câu → slice 160.

speak(text, mode, dotnetRef?)
  mode==='off' → return false
  mode==='summary' → text = summarize(text)
  u.onend/u.onerror → dotnetRef.invokeMethodAsync('OnTtsEnded') (optional)
```

- Backward compat: `speak(text)` 1-arg vẫn chạy = full (caller cũ không gãy — đúng open-closed như `VanAnPublicSearchBar` W3-2d).

### 4.2 `AiChatWidget.razor` — mode state + UI

- `_ttsMode` (string) load từ `vananVoiceTts.getMode()` khi circuit sẵn (cùng chỗ `_ttsSupported` init); `_autoSpeak` bool → thay bằng `_ttsMode` (xóa field cũ).
- `btn-tts-autospeak` → **cycle 3 trạng thái**: off (`bi-volume-mute`) → summary (`bi-megaphone`) → full (`bi-megaphone-fill`) → off… mỗi click `vananVoiceTts.setMode(next)` + tooltip VN ("Đọc tóm tắt" / "Đọc đầy đủ" / "Tắt đọc").
- `SpeakAutoAsync(text)` → `speak(text, _ttsMode, _ttsRef)`; `off` → return sớm (JS cũng guard).
- **`_speaking` state** (auto-speak): `_ttsRef = DotNetObjectReference` truyền vào speak; `OnTtsEnded` [JSInvokable] → `_speaking=false`.
- **Stop affordance**: khi `_speaking` → nút megaphone đổi `bi-stop-circle-fill` đỏ + text "Dừng" → click = `stop()` (không cycle). Per-message speaker toggle giữ nguyên.
- **Stop khi bubble đóng**: verify `ToggleOpen`/`_open=false` path — thêm `StopTtsAsync()` nếu chưa có (audit tại impl).
- `ToggleAutoSpeak` → `CycleTtsMode`.

### 4.3 Files

| File | Đổi |
|---|---|
| `UI.Platform/wwwroot/js/voice-tts.js` | MODES + getMode/setMode/isSpeaking + summarize + speak(mode,dotnetRef) + onend |
| `UI.Platform/Components/Ai/AiChatWidget.razor` | `_ttsMode`, cycle button, `_speaking`/`OnTtsEnded`, stop affordance, close-stop |

Không đổi: contract, backend, flag `VoiceEnabled` (vẫn là master gate — flag off → toàn bộ TTS UI ẩn).

## 5. Edge cases

- Answer ngắn 1 câu → summary == full, không sao.
- Answer chỉ là product cards / ít text → summarize trả câu đầu, OK.
- Bubble đóng giữa chừng → stop (D-W3f-5 edge: `_speaking` reset qua onend/stop).
- Circuit chết giữa lúc nói → utterance vẫn chạy client-side (browser TTS) — reload/kill trang mới dừng; accepted (giống hiện tại).
- SSR island (Directory): `getMode()` cần circuit — guard `try/catch` → default 'summary'.
- iOS Safari `speechSynthesis.speaking` có thể lag → stop-bar state lệch nhẹ; accepted, verify RV.

## 6. Tests (TDD)

**bUnit `AiChatWidget` (mở rộng suite hiện có):**
- Default `_ttsMode` = 'summary' khi JSInterop `getMode()` trả null.
- Cycle button: off→summary→full→off; mỗi bước gọi `setMode` đúng giá trị.
- `SpeakAutoAsync`: mode off → không gọi `speak`; summary → gọi `speak(text,'summary',ref)`.
- `_speaking=true` → render stop affordance; `OnTtsEnded` → ẩn.
- `OnTtsEnded` gọi khi không speaking → no-op an toàn.

**JS unit (`6_Testing` node script — pattern rv-scripts, window stub):**
- `summarize`: câu đầu tách đúng; bullet labels gom ≤4; cap 220; currency vẫn → words; markdown rác bị strip.
- `getMode` default 'summary' khi storage rỗng; `setMode` round-trip.
- `speak('x','off')` → false, không gọi speechSynthesis.

## 7. RV plan (prod) — **EXECUTED 2026-12-13, 6/6 PASS**

Spec `6_Testing/e2e-tests/tts-speak-modes-rv.spec.ts` + config
`playwright-rv-tts-modes.config.ts`. Surface: hosted assistant page
`https://shopai.timlathay.com/a/rvAntamAi01x` (An Tâm e2d91cdf —
`Voice_Note_Enabled=t`, `AIChat_Enabled=t` verified qua PG).
Instrumented `speechSynthesis.speak/cancel` → `__ttsCalls` (positive-data).

| # | Check | Kết quả |
|---|---|---|
| 1 | `getMode()` default `'summary'` khi storage rỗng; icon `bi-megaphone` | PASS |
| 2 | Auto-speak summary → utterance ≤220 chars (113 vs reply 113 — reply ngắn) | PASS |
| 3 | Cycle→full → `localStorage='full'`; utterance full-length | PASS |
| 4 | Cycle→off → reload → `getMode()='off'`, icon mute, **0 utterance** | PASS |
| 5 | Đang đọc → icon `bi-stop-circle-fill` → click → `cancel()` fired, về summary icon | PASS |
| 6 | Manual speaker ở mode off → utterance **310 chars > 220** = full read (D-W3f-5) | PASS |

**Lessons (reusable):**
- `/a/{slug}` nhận **AssistantLink slug** (bảng `AssistantLinks`), không phải
  tenant `Settings_Slug` — `/a/an-tam` trả 200 nhưng không có widget.
- Hosted page render **panel inline** (OpenPanel consume-once, WorkspaceMode)
  — không có `.vanan-ai-bubble-btn`; chờ `.vanan-ai-widget .vanan-ai-panel`.
- KhachLink = WASM → `voice-tts.js` load async sau `domcontentloaded`; poll
  `vananVoiceTts` trước khi assert.
- Negative `VoiceEnabled=off` tenant: bỏ qua trong sweep (assert đã cover bởi
  bUnit `btn-tts-autospeak` chỉ render khi `VoiceEnabled && _ttsSupported`).

## 8. Rủi ro

- Heuristic tóm tắt đôi khi "ngố" (câu đầu là lời chào) → accepted v1; Option B (metered) fix sau.
- localStorage bị clear → về default summary — hành vi an toàn.
- Đổi `_autoSpeak`→`_ttsMode` — check mọi reference (widget-internal, không public API).

## 9. Rollback

Widget + JS shared → revert 2 files; không DB/config migration.

## 10. Out of scope

- `spoken_summary` LLM (Option B + metering) — card riêng.
- Voice rate/pitch/volume settings.
- Per-tenant default mode (server-side setting) — chỉ localStorage v1.
