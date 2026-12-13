// W3f (2026-12-13): voice-tts.js unit tests — speak modes (off|summary|full),
// persisted mode, summarize() heuristic (first sentence + bullet labels).
// Run: npm run test:unit (node --test unit-tests/) from 6_Testing/.

import { test, beforeEach } from 'node:test';
import assert from 'node:assert/strict';

const storage = new Map();
global.window = {
    localStorage: {
        getItem: (k) => storage.has(k) ? storage.get(k) : null,
        setItem: (k, v) => storage.set(k, String(v)),
        removeItem: (k) => storage.delete(k),
    },
};
global.localStorage = window.localStorage;

// Minimal SpeechSynthesis fake — records utterances, fires onend on request.
const spoken = [];
class FakeUtterance {
    constructor(text) { this.text = text; this.onend = null; this.onerror = null; }
    end() { this.onend?.(); }
}
window.SpeechSynthesisUtterance = FakeUtterance;
global.SpeechSynthesisUtterance = FakeUtterance; // bare ref in voice-tts.js
window.speechSynthesis = {
    speaking: false, pending: false,
    speak: (u) => { spoken.push(u); window.speechSynthesis.speaking = true; },
    cancel: () => { window.speechSynthesis.speaking = false; spoken.push('CANCEL'); },
    getVoices: () => [],
};

await import('../../UI.Platform/wwwroot/js/voice-tts.js');
const tts = window.vananVoiceTts;

beforeEach(() => { storage.clear(); spoken.length = 0; window.speechSynthesis.speaking = false; });

// ── mode persistence ──

test('getMode defaults to "summary" when storage empty', () => {
    assert.equal(tts.getMode(), 'summary');
});

test('setMode/getMode round-trip persists to localStorage', () => {
    tts.setMode('full');
    assert.equal(tts.getMode(), 'full');
    tts.setMode('off');
    assert.equal(storage.get('vanan_ai_tts_mode'), 'off');
});

test('getMode ignores garbage values → default summary', () => {
    storage.set('vanan_ai_tts_mode', 'loud!!');
    assert.equal(tts.getMode(), 'summary');
});

// ── summarize() heuristic ──

test('summarize keeps first sentence only when no bullets', () => {
    const s = tts.summarize('Quán mở 7h sáng. ' + 'Có phở chay và cơm trưa cho bữa trưa hôm nay. ' + 'x'.repeat(150));
    assert.equal(s, 'Quán mở 7h sáng…');
});

test('summarize collects bullet labels after first sentence', () => {
    const md = 'Gợi ý hôm nay:\n- **Phở bò**: 50k\n- **Cơm gà**: 45k\n- **Bún chả**: 40k';
    const s = tts.summarize(md);
    assert.ok(s.startsWith('Gợi ý hôm nay'), `got: ${s}`);
    assert.ok(s.includes('Phở bò'), `got: ${s}`);
    assert.ok(s.includes('Cơm gà'), `got: ${s}`);
});

test('summarize caps at 4 bullet labels', () => {
    // Input phải đủ dài để qua early-return (clean >160 chars mới summarize).
    const md = 'Menu hôm nay của quán có các món sau đây, mời khách tham khảo thêm chi tiết:\n- **A**: mô tả món A rất dài dòng chi tiết\n- **B**: mô tả món B dài\n- **C**: mô tả món C dài\n- **D**: mô tả món D dài\n- **E**: mô tả món E dài\n- **F**: mô tả món F dài';
    const s = tts.summarize(md);
    assert.ok(!s.includes('F'), `label F must be dropped: ${s}`);
    assert.ok(s.includes('D'), `label D kept: ${s}`);
});

test('summarize total length capped ~220 chars', () => {
    const long = 'Xin chào. ' + 'nội dung rất dài '.repeat(30);
    const s = tts.summarize(long);
    assert.ok(s.length <= 230, `len=${s.length}`);
});

test('summarize strips markdown noise', () => {
    const s = tts.summarize('## Chính sách đổi trả. Được đổi trong 7 ngày.');
    assert.ok(!s.includes('#'), `got: ${s}`);
    assert.ok(s.startsWith('Chính sách'), `got: ${s}`);
});

test('summarize still converts currency to words', () => {
    const s = tts.summarize('Giá 50.000đ một phần.');
    assert.ok(s.includes('năm mươi nghìn đồng'), `got: ${s}`);
});

test('summarize falls back to slice when no sentence boundary', () => {
    const s = tts.summarize('không có dấu câu nào cả chỉ là một dòng chữ dài ' + 'x'.repeat(200));
    assert.ok(s.length <= 170, `len=${s.length}`);
});

// ── speak(mode, ref) ──

test('speak with mode off → returns false, nothing spoken', () => {
    assert.equal(tts.speak('hello', 'off'), false);
    assert.equal(spoken.length, 0);
});

test('speak with mode full → full sanitized text', () => {
    tts.speak('Câu một. Câu hai. Câu ba.', 'full');
    const u = spoken.find(x => x instanceof FakeUtterance);
    assert.equal(u.text, 'Câu một. Câu hai. Câu ba.');
});

test('speak with mode summary → summarized text only', () => {
    tts.speak('Câu một. ' + 'Câu hai rất dài. '.repeat(20), 'summary');
    const u = spoken.find(x => x instanceof FakeUtterance);
    assert.equal(u.text, 'Câu một…');
});

test('speak 1-arg legacy call = full (backward compat)', () => {
    tts.speak('Câu một. Câu hai.');
    const u = spoken.find(x => x instanceof FakeUtterance);
    assert.equal(u.text, 'Câu một. Câu hai.');
});

test('speak fires dotnetRef OnTtsEnded on utterance end', async () => {
    const calls = [];
    const ref = { invokeMethodAsync: (n) => { calls.push(n); return Promise.resolve(); } };
    tts.speak('x', 'summary', ref);
    const u = spoken.find(x => x instanceof FakeUtterance);
    u.end();
    await new Promise(r => setImmediate(r));
    assert.deepEqual(calls, ['OnTtsEnded']);
});

test('isSpeaking reflects speechSynthesis state', () => {
    window.speechSynthesis.speaking = true;
    assert.equal(tts.isSpeaking(), true);
    window.speechSynthesis.speaking = false; window.speechSynthesis.pending = true;
    assert.equal(tts.isSpeaking(), true);
});
