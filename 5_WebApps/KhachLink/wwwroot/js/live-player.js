// LIVESTREAM W2 (SRS G2): hls.js lazy-load + player wrapper.
// hls.js load từ CDN chỉ khi viewer mở /live/{id} — không nằm trong lazy bundle
// (tránh ~500KB cho mọi khách). Safari hỗ trợ HLS native → bỏ qua hls.js.
(function () {
    'use strict';
    var HLS_CDN = 'https://cdn.jsdelivr.net/npm/hls.js@1.5.13/dist/hls.min.js';
    var _hlsPromise = null;
    var _instance = null;

    function loadHls() {
        if (window.Hls) return Promise.resolve();
        if (!_hlsPromise) {
            _hlsPromise = new Promise(function (resolve, reject) {
                var s = document.createElement('script');
                s.src = HLS_CDN;
                s.onload = resolve;
                s.onerror = function () { reject(new Error('hls.js CDN load failed')); };
                document.head.appendChild(s);
            });
        }
        return _hlsPromise;
    }

    window.vananLive = {
        // Gắn stream vào <video>. Trả true nếu attach được (hls.js hoặc native).
        init: function (videoEl, url) {
            if (!videoEl || !url) return Promise.resolve(false);
            this.destroy(videoEl);
            if (videoEl.canPlayType('application/vnd.apple.mpegurl')) {
                videoEl.src = url; // Safari native HLS
                return Promise.resolve(true);
            }
            return loadHls().then(function () {
                if (!window.Hls || !window.Hls.isSupported()) return false;
                _instance = new window.Hls({ lowLatencyMode: true, backBufferLength: 30 });
                _instance.loadSource(url);
                _instance.attachMedia(videoEl);
                return true;
            }).catch(function () { return false; });
        },

        setMuted: function (videoEl, muted) {
            if (videoEl) {
                videoEl.muted = muted;
                if (!muted) videoEl.volume = 1;
            }
        },

        // W5: Web Share API → fallback clipboard copy.
        share: function (title, url) {
            if (navigator.share) {
                return navigator.share({ title: title, url: url }).catch(function () { });
            }
            if (navigator.clipboard) {
                return navigator.clipboard.writeText(url).then(function () {
                    if (window.vananToast) window.vananToast('Đã sao chép link live');
                }).catch(function () { });
            }
            return Promise.resolve();
        },

        destroy: function (videoEl) {
            if (_instance) {
                try { _instance.destroy(); } catch (e) { /* noop */ }
                _instance = null;
            }
            if (videoEl) {
                try { videoEl.pause(); videoEl.removeAttribute('src'); videoEl.load(); } catch (e) { /* noop */ }
            }
        }
    };
})();
