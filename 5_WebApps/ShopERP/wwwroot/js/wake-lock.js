// A3-C: Screen Wake Lock — giữ màn hình quầy thu ngân không tắt để TTS
// "đã nhận Xđ" luôn kêu được khi ShopERP PWA đang mở (Payment_Announce_Enabled).
// Wake lock tự mất khi tab ẩn → re-request khi visible trở lại (spec bắt buộc
// request khi document visible; gọi release() khi feature tắt/dispose).

window.vananWakeLock = (function () {
    let sentinel = null;
    let wanted = false;

    function isSupported() {
        return 'wakeLock' in navigator;
    }

    async function request() {
        wanted = true;
        if (!isSupported() || document.visibilityState !== 'visible') return false;
        try {
            sentinel = await navigator.wakeLock.request('screen');
            sentinel.addEventListener('release', function () { sentinel = null; });
            console.log('WakeLock: screen kept awake');
            return true;
        } catch (e) {
            console.warn('WakeLock request failed:', e);
            return false;
        }
    }

    async function release() {
        wanted = false;
        try { if (sentinel) await sentinel.release(); } catch (e) { /* ignore */ }
        sentinel = null;
    }

    // Spec: lock auto-releases on hide → re-acquire when user returns.
    document.addEventListener('visibilitychange', function () {
        if (wanted && sentinel === null && document.visibilityState === 'visible') {
            request();
        }
    });

    return { isSupported: isSupported, request: request, release: release };
})();
