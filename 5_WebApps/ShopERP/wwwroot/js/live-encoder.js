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

    PENDING_KEY: 'vananLivePending',
    _grovePending: null,
    _attemptAt: 0,

    // Trả 'android-intent' | 'ios-deeplink' | 'desktop' — Blazor quyết UI theo kết quả.
    // fromResume=true (auto-retry sau khi quay lại từ store): không đánh dấu lại
    // pending — tránh bounce vòng nếu user về tab mà vẫn chưa cài app.
    openOrInstall: function (groveUrl, fromResume) {
        var ua = navigator.userAgent || '';
        this._grovePending = fromResume ? null : groveUrl;
        this._attemptAt = Date.now();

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

// AUTO-RESUME sau khi cài app. Phân biệt 2 trường hợp sau khi bấm nút:
//  - Đi cài app: tab navigate tới store → pagehide (page unload).
//  - Mở app OK: app chiếm foreground nhưng page KHÔNG unload — chỉ hidden.
// Chỉ mark pending khi pagehide trong 30s sau attempt → quay lại tab (pageshow,
// gồm cả back-forward cache lẫn reload) sẽ tự thử mở app lại đúng 1 lần để nạp
// grove config. Seller cài xong app chỉ cần quay lại tab — không bấm gì thêm.
window.addEventListener('pagehide', function () {
    var enc = window.vananLiveEncoder;
    if (enc && enc._grovePending && Date.now() - enc._attemptAt < 30000) {
        try { sessionStorage.setItem(enc.PENDING_KEY, enc._grovePending); } catch (e) { }
    }
});
window.addEventListener('pageshow', function () {
    var enc = window.vananLiveEncoder;
    var u = null;
    try {
        u = sessionStorage.getItem(enc.PENDING_KEY);
        if (u) sessionStorage.removeItem(enc.PENDING_KEY);
    } catch (e) { }
    if (enc && u) enc.openOrInstall(u, true);
});
