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
        _url: null,
        _retryTimer: null,

        // Gắn stream vào <video>. Trả true nếu attach được (hls.js hoặc native).
        init: function (videoEl, url) {
            if (!videoEl || !url) return Promise.resolve(false);
            this.destroy(videoEl);
            this._url = url;
            var self = this;
            if (videoEl.canPlayType('application/vnd.apple.mpegurl')) {
                videoEl.src = url; // Safari native HLS
                // Safari: manifest 404 trong interrupt gap (publisher rớt mạng) →
                // video.error và không tự phục hồi — poll nạp lại src cho tới khi play.
                this._retryTimer = setInterval(function () {
                    if (!self._url) { self._clearRetry(); return; }
                    if (videoEl.error || videoEl.readyState === 0) {
                        try {
                            videoEl.src = self._url;
                            videoEl.load();
                            videoEl.play().catch(function () { });
                        } catch (e) { self._clearRetry(); }
                    }
                }, 5000);
                return Promise.resolve(true);
            }
            return loadHls().then(function () {
                if (!window.Hls || !window.Hls.isSupported()) return false;
                var hls = new window.Hls({ lowLatencyMode: true, backBufferLength: 30 });
                _instance = hls;
                hls.on(window.Hls.Events.ERROR, function (event, data) {
                    if (!data || !data.fatal) return;
                    if (data.type === window.Hls.ErrorTypes.MEDIA_ERROR) {
                        hls.recoverMediaError();
                        return;
                    }
                    // NETWORK_ERROR — manifest 404 khi publisher rớt mạng trong grace
                    // window. hls.js mặc định bỏ cuộc → màn đen vĩnh viễn dù stream quay
                    // lại; retry loadSource định kỳ — publisher reconnect là tự hồi phục.
                    self._scheduleRetry();
                });
                hls.loadSource(url);
                hls.attachMedia(videoEl);
                return true;
            }).catch(function () { return false; });
        },

        _scheduleRetry: function () {
            if (this._retryTimer) return;
            var self = this;
            this._retryTimer = setInterval(function () {
                if (!_instance || !self._url) { self._clearRetry(); return; }
                try {
                    _instance.loadSource(self._url);
                    _instance.startLoad();
                } catch (e) { self._clearRetry(); }
            }, 4000);
        },

        _clearRetry: function () {
            if (this._retryTimer) {
                clearInterval(this._retryTimer);
                this._retryTimer = null;
            }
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
            this._clearRetry();
            this._url = null;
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
