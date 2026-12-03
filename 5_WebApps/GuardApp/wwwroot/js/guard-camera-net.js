// T2 BrowserDirect: probe/capture camera IP LAN trực tiếp từ browser.
// Credential camera KHÔNG bao giờ rời thiết bị — vault chỉ chứa ciphertext.
window.vananGuardCam = {
    _credPrefix: 'guard_cam_cred_',
    _cfgKey: 'guard_cam_cfg_v1',

    support() {
        const ua = navigator.userAgent || '';
        const isIos = /iPad|iPhone|iPod/.test(ua) ||
            (navigator.platform === 'MacIntel' && (navigator.maxTouchPoints || 0) > 1);
        return {
            isSecureContext: window.isSecureContext === true,
            isIos: isIos,
            pageScheme: (location.protocol || 'https:').replace(':', '')
        };
    },

    // Lớp 1: Image() no-cors — chứng minh host + endpoint sống (không đọc được bytes).
    loadImage(url, timeoutMs) {
        return new Promise(resolve => {
            const img = new Image();
            let done = false;
            const finish = loaded => {
                if (done) return;
                done = true;
                clearTimeout(timer);
                img.onload = img.onerror = null;
                resolve({ loaded: loaded });
            };
            const timer = setTimeout(() => finish(false), timeoutMs);
            img.onload = () => finish(true);
            img.onerror = () => finish(false);
            img.src = url;
        });
    },

    // Lớp 2: fetch() — bị CORS; phân loại outcome cho CameraProbe.
    async fetchHead(url, timeoutMs) {
        const ctrl = new AbortController();
        const timer = setTimeout(() => ctrl.abort(), timeoutMs);
        try {
            const res = await fetch(url, { method: 'GET', signal: ctrl.signal });
            return res.ok
                ? { outcome: 'ok', status: res.status, contentType: res.headers.get('content-type') }
                : { outcome: 'httpError', status: res.status, contentType: null };
        } catch (e) {
            return e && e.name === 'AbortError'
                ? { outcome: 'timeout', status: null, contentType: null }
                : { outcome: 'typeError', status: null, contentType: null };
        } finally {
            clearTimeout(timer);
        }
    },

    // Capture: fetch bytes → base64 (JPEG verify ở C#).
    async fetchBytes(url, timeoutMs) {
        const ctrl = new AbortController();
        const timer = setTimeout(() => ctrl.abort(), timeoutMs);
        try {
            const res = await fetch(url, { method: 'GET', signal: ctrl.signal });
            if (!res.ok)
                return { outcome: 'httpError', status: res.status, contentType: null, base64: null };
            const buf = new Uint8Array(await res.arrayBuffer());
            let bin = '';
            for (let i = 0; i < buf.length; i += 0x8000)
                bin += String.fromCharCode.apply(null, buf.subarray(i, i + 0x8000));
            return {
                outcome: 'ok',
                status: res.status,
                contentType: res.headers.get('content-type'),
                base64: btoa(bin)
            };
        } catch (e) {
            return e && e.name === 'AbortError'
                ? { outcome: 'timeout', status: null, contentType: null, base64: null }
                : { outcome: 'typeError', status: null, contentType: null, base64: null };
        } finally {
            clearTimeout(timer);
        }
    },

    // Credential vault persistence — value là cipher blob JSON (AES-GCM, C# side).
    vaultGet(key) {
        return localStorage.getItem(this._credPrefix + key);
    },

    vaultSet(key, blobJson) {
        localStorage.setItem(this._credPrefix + key, blobJson);
    },

    vaultRemove(key) {
        localStorage.removeItem(this._credPrefix + key);
    },

    // Camera config metadata (KHÔNG chứa credential).
    cfgLoad() {
        return localStorage.getItem(this._cfgKey);
    },

    cfgSave(json) {
        localStorage.setItem(this._cfgKey, json);
    }
};
