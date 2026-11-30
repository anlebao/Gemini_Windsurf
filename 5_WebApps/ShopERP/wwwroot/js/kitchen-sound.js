// CAFE TAKE-AWAY W4-4b (FR-S4): âm thanh đơn mới trên kitchen board.
// WebAudio chime (không cần asset file) + settings per-board lưu localStorage:
//   enabled (bật/tắt chuông), volume (0-1), repeat (số lần lặp, -1 = lặp đến khi ack).
window.kitchenSound = {
    _ctx: null,
    _repeatTimer: null,
    _repeatLeft: 0,
    KEY: 'kitchen-sound-settings',

    _defaults: function () { return { enabled: true, volume: 0.7, repeat: 0, rushThreshold: 5, etaPad: 5 }; },

    getSettings: function () {
        try {
            var raw = localStorage.getItem(this.KEY);
            if (raw) {
                var s = JSON.parse(raw);
                var d = this._defaults();
                return {
                    enabled: typeof s.enabled === 'boolean' ? s.enabled : d.enabled,
                    volume: typeof s.volume === 'number' ? s.volume : d.volume,
                    repeat: typeof s.repeat === 'number' ? s.repeat : d.repeat,
                    rushThreshold: typeof s.rushThreshold === 'number' ? s.rushThreshold : d.rushThreshold,
                    etaPad: typeof s.etaPad === 'number' ? s.etaPad : d.etaPad
                };
            }
        } catch (e) { /* localStorage unavailable */ }
        return this._defaults();
    },

    saveSettings: function (enabled, volume, repeat, rushThreshold, etaPad) {
        try {
            localStorage.setItem(this.KEY, JSON.stringify({
                enabled: !!enabled, volume: +volume, repeat: +repeat,
                rushThreshold: rushThreshold == null ? 5 : +rushThreshold,
                etaPad: etaPad == null ? 5 : +etaPad
            }));
        } catch (e) { /* ignore */ }
    },

    _ctxOrNull: function () {
        try {
            if (!this._ctx) {
                var AC = window.AudioContext || window.webkitAudioContext;
                if (!AC) return null;
                this._ctx = new AC();
            }
            if (this._ctx.state === 'suspended') this._ctx.resume();
            return this._ctx;
        } catch (e) { return null; }
    },

    // Hai nốt ngắn (ding-ding) — nghe rõ trong bếp, không phụ thuộc file asset.
    _chime: function (volume) {
        var ctx = this._ctxOrNull();
        if (!ctx) return;
        var now = ctx.currentTime;
        var notes = [880, 1174.66]; // A5, D6
        for (var i = 0; i < notes.length; i++) {
            var osc = ctx.createOscillator();
            var gain = ctx.createGain();
            osc.type = 'sine';
            osc.frequency.value = notes[i];
            var t = now + i * 0.18;
            gain.gain.setValueAtTime(0.0001, t);
            gain.gain.exponentialRampToValueAtTime(Math.max(volume, 0.001), t + 0.02);
            gain.gain.exponentialRampToValueAtTime(0.0001, t + 0.5);
            osc.connect(gain);
            gain.connect(ctx.destination);
            osc.start(t);
            osc.stop(t + 0.55);
        }
    },

    // Gọi khi phát hiện đơn mới (diff trên board). repeat = số lần lặp thêm sau chime đầu.
    alertNewOrder: function () {
        var s = this.getSettings();
        if (!s.enabled) return;
        this.stopRepeat();
        this._chime(s.volume);
        // repeat: 0 = không lặp, n>0 = lặp n lần mỗi 8s, -1 = lặp đến khi ack
        if (s.repeat !== 0) {
            this._repeatLeft = s.repeat < 0 ? -1 : s.repeat;
            var self = this;
            this._repeatTimer = setInterval(function () {
                if (self._repeatLeft === 0) { self.stopRepeat(); return; }
                var cfg = self.getSettings();
                if (!cfg.enabled) { self.stopRepeat(); return; }
                self._chime(cfg.volume);
                if (self._repeatLeft > 0) self._repeatLeft--;
            }, 8000);
        }
    },

    // Ack — dừng lặp (staff đã thấy/chạm đơn mới).
    stopRepeat: function () {
        if (this._repeatTimer) { clearInterval(this._repeatTimer); this._repeatTimer = null; }
        this._repeatLeft = 0;
    },

    // Nút "thử âm thanh" trong settings panel.
    test: function () {
        var s = this.getSettings();
        this._chime(s.volume);
    }
};
