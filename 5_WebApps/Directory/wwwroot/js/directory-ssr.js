// DIR-C1 (task_dir_c1_ssr_islands): progressive enhancement cho Directory SSR.
// Trang SSR thuần hoạt động hoàn toàn không cần circuit — file này wire lại các
// UX vốn cần Blazor interactivity:
//   - voice → vananVoiceInput (no DotNetRef) → fill input + submit GET form
//   - learned corrections — JS port của SearchCorrectionStore (localStorage
//     vanan_search_corrections) + SearchTextNormalizer — PHẢI giữ đồng bộ schema
//     + normalize với 1_Shared (xem comment bên dưới)
//   - recent searches → render anchor chips từ localStorage + lưu khi submit
//   - geolocation → navigate ?lat=&lng= (StoreFinder)
//   - Leaflet map init từ embedded JSON (StoreFinder)
//
// Mọi feature fail-open: lỗi JS/storage → trang vẫn dùng được bình thường.

window.vananDirectory = (function () {
    // ── SearchTextNormalizer port ────────────────────────────────────────────
    // MUST mirror 1_Shared/Helpers/SearchTextNormalizer.cs — bảng fold giống
    // hệt (C# Normalize lowercase trước rồi fold, nên JS chỉ cần map ký tự thường
    // + uppercase không dùng tới). Sai normalize → lookup correction trượt.
    const FOLD_GROUPS = [
        ['àáảãạăằắẳẵặâầấẩẫậ', 'a'],
        ['èéẻẽẹêềếểễệ', 'e'],
        ['ìíỉĩị', 'i'],
        ['òóỏõọôồốổỗộơờớởỡợ', 'o'],
        ['ùúủũụưừứửữự', 'u'],
        ['ỳýỷỹỵ', 'y'],
        ['đ', 'd'],
        ['äå', 'a'], ['ç', 'c'], ['ë', 'e'], ['îï', 'i'],
        ['ñ', 'n'], ['öø', 'o'], ['üû', 'u'], ['ÿ', 'y']
    ];
    const FOLD = {};
    FOLD_GROUPS.forEach(function (g) {
        for (const ch of g[0]) { FOLD[ch] = g[1]; FOLD[ch.toUpperCase()] = g[1]; }
    });
    function norm(s) {
        if (!s) return '';
        let out = '';
        for (const c of s.toLowerCase()) out += (FOLD[c] || c);
        return out.split(/\s+/).filter(Boolean).join(' ');
    }

    // ── SearchCorrectionStore port (schema: {v, scopes:{scope:{norm:{c,d,n,t,s}}}}) ──
    const CORR_KEY = 'vanan_search_corrections';
    const CORR_TTL_MS = 180 * 24 * 60 * 60 * 1000;
    const CORR_MAX_PER_SCOPE = 200;

    function loadCorr() {
        try {
            const root = JSON.parse(localStorage.getItem(CORR_KEY));
            return (root && root.scopes) ? root : { v: 1, scopes: {} };
        } catch { return { v: 1, scopes: {} }; }
    }
    function saveCorr(root) {
        try { localStorage.setItem(CORR_KEY, JSON.stringify(root)); } catch { /* quota/denied — fail-open */ }
    }
    function resolveCorr(scope, raw) {
        const n = norm(raw);
        if (!n) return null;
        const root = loadCorr();
        const map = root.scopes[scope];
        const e = map && map[n];
        if (!e) return null;
        const now = Date.now();
        if (now - (e.t || 0) > CORR_TTL_MS) { delete map[n]; saveCorr(root); return null; }
        if ((e.n || 0) < 1) return null;
        e.t = now; // LRU recency
        saveCorr(root);
        return e.d || null;
    }
    function recordCorr(scope, raw, sug) {
        const nr = norm(raw), ns = norm(sug);
        if (!nr || !ns || nr === ns) return;
        const root = loadCorr();
        const map = root.scopes[scope] = root.scopes[scope] || {};
        const now = Date.now();
        if (map[nr]) {
            map[nr].n = (map[nr].n || 0) + 1;
            map[nr].c = ns; map[nr].d = sug.trim(); map[nr].t = now;
        } else {
            map[nr] = { c: ns, d: sug.trim(), n: 1, t: now, s: 'ssr' };
        }
        const keys = Object.keys(map);
        while (keys.length > CORR_MAX_PER_SCOPE) {
            let oldest = keys[0];
            keys.forEach(k => { if ((map[k].t || 0) < (map[oldest].t || 0)) oldest = k; });
            delete map[oldest];
            keys.splice(keys.indexOf(oldest), 1);
        }
        saveCorr(root);
    }
    function forgetCorr(scope, raw) {
        const n = norm(raw);
        if (!n) return;
        const root = loadCorr();
        const map = root.scopes[scope];
        if (map && map[n]) { delete map[n]; saveCorr(root); }
    }

    // ── Recent searches (key đồng bộ với Directory trước đây) ────────────────
    const RECENT_KEY = 'directory_recent_searches';
    function readRecent() {
        try { return JSON.parse(localStorage.getItem(RECENT_KEY)) || []; }
        catch { return []; }
    }
    function pushRecent(kw) {
        kw = (kw || '').trim();
        if (!kw) return;
        const list = readRecent().filter(k => k.toLowerCase() !== kw.toLowerCase());
        list.unshift(kw);
        if (list.length > 5) list.length = 5;
        try { localStorage.setItem(RECENT_KEY, JSON.stringify(list)); } catch { }
    }
    function renderRecent() {
        document.querySelectorAll('[data-recent-searches]').forEach(function (box) {
            const prefix = box.getAttribute('data-recent-prefix') || '/';
            const mode = box.getAttribute('data-recent-mode') || '';
            const list = readRecent();
            if (!list.length) return;
            const wrap = box.querySelector('[data-recent-list]');
            if (!wrap) return;
            list.forEach(function (kw) {
                const a = document.createElement('a');
                a.className = 'btn btn-sm btn-outline-secondary';
                a.href = prefix + '?q=' + encodeURIComponent(kw) + (mode ? '&mode=' + encodeURIComponent(mode) : '');
                a.textContent = kw;
                wrap.appendChild(a);
            });
            box.hidden = false;
        });
    }

    // ── Learned-resolve on submit: GET form giữ nguyên native flow, chỉ rewrite ──
    // input + thêm hidden "from" để SSR render note "đã học" + nút Hoàn tác.
    function wireForms() {
        document.querySelectorAll('form[data-learned-scope]').forEach(function (form) {
            form.addEventListener('submit', function () {
                const scope = form.getAttribute('data-learned-scope');
                const input = form.querySelector('input[name="q"]');
                const raw = input && input.value.trim();
                if (!raw || !input) return;
                const learned = resolveCorr(scope, raw);
                // C# semantic: string.Equals(learned, keyword, OrdinalIgnoreCase) —
                // display khác (dấu/chữ) → rewrite + note, norm giống vẫn rewrite.
                if (learned && learned.trim().toLowerCase() !== raw.toLowerCase()) {
                    input.value = learned;
                    const from = document.createElement('input');
                    from.type = 'hidden';
                    from.name = 'from';
                    from.value = raw;
                    form.appendChild(from);
                }
                pushRecent(input.value);
            });
        });
    }

    // Click delegation: anchor accept DidYouMean / undo learned note.
    function wireCorrectionLinks() {
        document.addEventListener('click', function (e) {
            const learn = e.target.closest('[data-learn-to]');
            if (learn) {
                recordCorr(learn.getAttribute('data-learn-scope') || 'tenant',
                    learn.getAttribute('data-learn-from'),
                    learn.getAttribute('data-learn-to'));
                return; // không preventDefault — anchor vẫn navigate
            }
            const forget = e.target.closest('[data-forget-from]');
            if (forget) {
                forgetCorr(forget.getAttribute('data-forget-scope') || 'tenant',
                    forget.getAttribute('data-forget-from'));
            }
        });
    }

    // ── Voice → fill input + submit form (không DotNetRef — callbacks object) ──
    function wireVoice() {
        const vi = window.vananVoiceInput;
        document.querySelectorAll('[data-voice-input]').forEach(function (btn) {
            if (!vi || !vi.isSupported()) { btn.style.display = 'none'; return; }
            const inputId = btn.getAttribute('data-voice-input');
            const input = inputId && document.getElementById(inputId);
            if (!input) return;
            const form = btn.closest('form');
            const status = document.querySelector('[data-voice-status]');
            function setListening(on) {
                btn.classList.toggle('text-danger', on);
                btn.classList.toggle('listening', on);
                if (status) status.hidden = !on;
            }
            btn.addEventListener('click', function () {
                if (vi.isActive()) { vi.stop('manual'); return; }
                const ok = vi.start(null, inputId, {
                    onFinal: function (text) {
                        setListening(false);
                        input.value = text;
                        if (form) {
                            if (form.requestSubmit) form.requestSubmit(); else form.submit();
                        }
                    },
                    onError: function () { setListening(false); },
                    onEnd: function () { setListening(false); }
                });
                if (ok) setListening(true);
            });
        });
    }

    // ── Geolocation → navigate (StoreFinder "Dùng vị trí của tôi") ───────────
    function wireGeo() {
        document.querySelectorAll('[data-geo-template]').forEach(function (btn) {
            btn.addEventListener('click', function () {
                const tmpl = btn.getAttribute('data-geo-template');
                const errBox = document.querySelector('[data-geo-error]');
                btn.disabled = true;
                window.directoryMap.getUserLocation().then(function (pos) {
                    location.href = tmpl.replace('{lat}', pos.lat).replace('{lng}', pos.lng);
                }).catch(function () {
                    btn.disabled = false;
                    if (errBox) {
                        errBox.textContent = 'Không lấy được vị trí. Hãy cấp quyền vị trí cho trình duyệt rồi thử lại.';
                        errBox.hidden = false;
                    }
                });
            });
        });
    }

    // ── Map: SSR embed JSON → vẽ Leaflet không cần circuit ───────────────────
    function initMap() {
        const el = document.getElementById('store-finder-map');
        if (el && document.getElementById('store-finder-map-data') && window.directoryMap) {
            window.directoryMap.renderFromScriptTag('store-finder-map', 'store-finder-map-data');
        }
    }

    function init() {
        try { wireForms(); } catch (e) { console.warn('dir-ssr forms', e); }
        try { wireCorrectionLinks(); } catch (e) { console.warn('dir-ssr corr', e); }
        try { wireVoice(); } catch (e) { console.warn('dir-ssr voice', e); }
        try { wireGeo(); } catch (e) { console.warn('dir-ssr geo', e); }
        try { renderRecent(); } catch (e) { console.warn('dir-ssr recent', e); }
        try { initMap(); } catch (e) { console.warn('dir-ssr map', e); }
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }

    return { init: init, normalize: norm };
})();
