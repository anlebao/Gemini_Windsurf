// T1 Kiosk: device camera (getUserMedia) + kiosk mode (fullscreen + wake lock).
// Port logic từ ShopERP guard-camera.js: facing 'environment' exact → ideal fallback,
// compress qua canvas (maxDimension + jpegQuality).
window.vananGuardDeviceCam = {
    _stream: null,

    isSupported() {
        return !!(navigator.mediaDevices && navigator.mediaDevices.getUserMedia);
    },

    // R-BACK-CAM (port): camera sau — guard chụp biển từ phía sau xe.
    async start(videoElementId, facingMode, width, height) {
        if (this._stream) return;
        const video = document.getElementById(videoElementId);
        if (!video) throw new Error('video element not found: ' + videoElementId);

        const constraints = {
            video: { facingMode: { exact: facingMode }, width: { ideal: width }, height: { ideal: height } },
            audio: false
        };
        try {
            this._stream = await navigator.mediaDevices.getUserMedia(constraints);
        } catch (e) {
            console.warn('[DeviceCam] exact ' + facingMode + ' failed, trying ideal:', e && e.message);
            this._stream = await navigator.mediaDevices.getUserMedia({
                video: { facingMode: { ideal: facingMode }, width: { ideal: width }, height: { ideal: height } },
                audio: false
            });
        }
        video.srcObject = this._stream;
        video.muted = true;
        video.setAttribute('playsinline', '');
        await video.play();
    },

    // canvas capture + resize/compress → JPEG base64 (không prefix data:).
    async capture(videoElementId, maxDimension, jpegQuality) {
        const video = document.getElementById(videoElementId);
        if (!video || !video.videoWidth) throw new Error('camera not started');

        let w = video.videoWidth;
        let h = video.videoHeight;
        const scale = Math.min(1, (maxDimension || 1024) / Math.max(w, h));
        w = Math.round(w * scale);
        h = Math.round(h * scale);

        const canvas = document.createElement('canvas');
        canvas.width = w;
        canvas.height = h;
        canvas.getContext('2d').drawImage(video, 0, 0, w, h);

        const dataUrl = canvas.toDataURL('image/jpeg', jpegQuality || 0.8);
        return {
            base64: dataUrl.substring(dataUrl.indexOf(',') + 1),
            width: w,
            height: h
        };
    },

    stop() {
        if (this._stream) {
            this._stream.getTracks().forEach(t => t.stop());
            this._stream = null;
        }
    }
};

// Kiosk mode: fullscreen + screen wake lock (chống sleep gác cổng).
// enterFullscreen cần user gesture — gọi từ click handler.
window.vananGuardKiosk = {
    _wakeLock: null,

    async enterFullscreen() {
        if (!document.fullscreenElement && document.documentElement.requestFullscreen)
            await document.documentElement.requestFullscreen();
    },

    async requestWakeLock() {
        if (!('wakeLock' in navigator)) return;
        try {
            this._wakeLock = await navigator.wakeLock.request('screen');
            // Re-acquire khi tab visible trở lại (wake lock tự mất khi hidden).
            document.addEventListener('visibilitychange', () => {
                if (document.visibilityState === 'visible' && !this._wakeLock)
                    this.requestWakeLock();
            });
        } catch (e) {
            console.warn('[Kiosk] wake lock failed:', e && e.message);
        }
    },

    async exit() {
        if (this._wakeLock) {
            try { await this._wakeLock.release(); } catch (e) { }
            this._wakeLock = null;
        }
        if (document.fullscreenElement && document.exitFullscreen)
            await document.exitFullscreen();
    }
};
