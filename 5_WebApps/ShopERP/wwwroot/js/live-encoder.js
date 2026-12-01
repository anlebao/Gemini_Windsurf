// LIVESTREAM encoder onboarding: "mở app Larix / cài app" một chạm.
// Web không check được app đã cài (browser chặn vì privacy) — dùng pattern
// deep-link + fallback store:
//  - Android: intent:// với S.browser_fallback_url — Chrome tự xử lý: có app
//    thì mở app (kèm grove config), chưa có thì nhảy thẳng Play Store.
//  - iOS: gọi larix:// → nếu ~2s trang vẫn visible (app không mở) → App Store.
//  - Desktop/khác: trả 'desktop' — Blazor hiện link store thủ công.
window.vananLiveEncoder = {
    LARIX_ANDROID_PKG: 'com.wmspanel.larix_broadcaster',
    LARIX_ANDROID_STORE: 'https://play.google.com/store/apps/details?id=com.wmspanel.larix_broadcaster',
    LARIX_IOS_STORE: 'https://apps.apple.com/app/id1042474385',

    isMobile: function () {
        return /Android|iPhone|iPad|iPod/i.test(navigator.userAgent || '');
    },

    // Trả 'android-intent' | 'ios-deeplink' | 'desktop' — Blazor quyết UI theo kết quả.
    openOrInstall: function (groveUrl) {
        var ua = navigator.userAgent || '';

        if (/android/i.test(ua)) {
            // intent://set/v1/?...#Intent;scheme=larix;package=...;S.browser_fallback_url=...;end
            var intentUrl = groveUrl.replace(/^larix:/i, 'intent:') +
                '#Intent;scheme=larix;package=' + this.LARIX_ANDROID_PKG +
                ';S.browser_fallback_url=' + encodeURIComponent(this.LARIX_ANDROID_STORE) +
                ';end';
            // In-app WebView (Zalo…) có thể không xử lý intent:// → vẫn foreground sau
            // 2s → tự đi Play Store. App mở được → page hidden → huỷ fallback.
            this._storeFallback(this.LARIX_ANDROID_STORE);
            window.location.href = intentUrl;
            return 'android-intent';
        }

        if (/iPad|iPhone|iPod/.test(ua) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1)) {
            this._storeFallback(this.LARIX_IOS_STORE);
            window.location.href = groveUrl;
            return 'ios-deeplink';
        }

        return 'desktop';
    },

    // Sau ~2s vẫn foreground (app/deep-link không mở được) → nhảy store. App mở
    // được → page hidden → huỷ fallback.
    _storeFallback: function (storeUrl) {
        var start = Date.now();
        var timer = setTimeout(function () {
            if (!document.hidden && Date.now() - start < 3000) {
                window.location.href = storeUrl;
            }
        }, 2000);
        var onHide = function () {
            if (document.hidden) {
                clearTimeout(timer);
                document.removeEventListener('visibilitychange', onHide);
            }
        };
        document.addEventListener('visibilitychange', onHide);
    }
};
