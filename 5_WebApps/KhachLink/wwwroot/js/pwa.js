// Van An PWA JavaScript Helper - Phase 2.5.1
// Handles PWA installation, notifications, and offline capabilities

window.vananPWA = {
    // Service Worker registration
    async registerServiceWorker() {
        if ('serviceWorker' in navigator) {
            try {
                const registration = await navigator.serviceWorker.register('/service-worker.js');
                console.log('Service Worker registered successfully:', registration);
                
                // Check for updates
                registration.addEventListener('updatefound', () => {
                    const newWorker = registration.installing;
                    if (newWorker) {
                        newWorker.addEventListener('statechange', () => {
                            if (newWorker.state === 'installed' && navigator.serviceWorker.controller) {
                                // New service worker available
                                this.notifyServiceWorkerUpdated();
                            }
                        });
                    }
                });

                // SW update handler: auto-reload when Blazor hasn't booted (SRI deadlock fix),
                // show toast when Blazor is already running (silent update UX preserved).
                //
                // SRI Deadlock scenario (v17-sri-deadlock-fix, 2026-08-05):
                //   1. User has old SW with stale _framework/* cache from previous deploy
                //   2. New deploy → user visits → old SW serves stale wasm → fresh blazor.boot.json
                //      has new integrity hashes → SRI check fails → Blazor never boots → page stuck
                //      on loading screen
                //   3. New SW downloads in background → installs (skipWaiting) → activates
                //      (clients.claim) → deletes old caches
                //   4. controllerchange fires → loading screen still visible → auto-reload
                //   5. After reload, new SW (network-first for _framework/*) serves fresh wasm
                //      → SRI passes → Blazor boots
                //
                // Without auto-reload, user is stuck on loading screen with a toast they may not
                // see or understand. With auto-reload, the page self-heals within seconds.
                //
                // Loop guard: sessionStorage timestamp prevents infinite reload if new SW is also
                // broken (SRI still fails after reload → controllerchange fires again → but
                // timestamp check blocks second reload → user sees error, not a loop).
                if (navigator.serviceWorker.controller) {
                    navigator.serviceWorker.addEventListener('controllerchange', () => {
                        console.log('Service Worker controller changed — new version active');

                        // Check if Blazor has booted: loading screen removed means Blazor started.
                        // If loading screen is still in DOM → Blazor failed to start (SRI deadlock).
                        var loadingScreen = document.getElementById('vanan-loading-screen');
                        var blazorNotBooted = loadingScreen && loadingScreen.parentNode;

                        if (blazorNotBooted) {
                            // SRI deadlock: Blazor never started. Auto-reload to get fresh assets
                            // from the new SW. Guard against infinite loop with sessionStorage.
                            var lastReload = sessionStorage.getItem('sw-sri-reload-at');
                            var now = Date.now();
                            if (!lastReload || (now - parseInt(lastReload, 10)) > 10000) {
                                console.log('SRI deadlock detected — auto-reloading to fetch fresh WASM');
                                sessionStorage.setItem('sw-sri-reload-at', now.toString());
                                window.location.reload();
                                return;
                            }
                            console.warn('SRI deadlock persists after auto-reload — not reloading again (loop guard)');
                        }

                        // Normal case: Blazor is running. Show subtle toast (silent update UX).
                        if (window.vananPWA && window.vananPWA.dotNetRef) {
                            window.vananPWA.dotNetRef.invokeMethodAsync('HandleServiceWorkerUpdated')
                                .catch(() => { /* Blazor not ready — silent */ });
                        }
                        var toast = document.createElement('div');
                        toast.id = 'vanan-sw-update-toast';
                        toast.style.cssText = 'position:fixed;bottom:20px;left:50%;transform:translateX(-50%);background:rgba(139,69,19,0.95);color:white;padding:10px 20px;border-radius:24px;font-size:14px;z-index:99999;box-shadow:0 4px 16px rgba(0,0,0,0.3);cursor:pointer;transition:opacity 0.3s;';
                        toast.textContent = 'App đã cập nhật — nhấn để tải lại';
                        toast.onclick = function() { window.location.reload(); };
                        document.body.appendChild(toast);
                        // Auto-dismiss after 8s if user doesn't click
                        setTimeout(function() {
                            if (toast && toast.parentNode) {
                                toast.style.opacity = '0';
                                setTimeout(function() { if (toast.parentNode) toast.remove(); }, 300);
                            }
                        }, 8000);
                    });
                }
                
                return registration;
            } catch (error) {
                console.error('Service Worker registration failed:', error);
                throw error;
            }
        }
    },

    // PWA Installation
    deferredPrompt: null,
    isInstalled: false,

    // Function wrapper for Blazor JSInterop (InvokeAsync expects a function, not a property)
    isInstalledFunc() {
        return this.checkInstallStatus();
    },

    checkInstallStatus() {
        // Check if running in standalone mode
        this.isInstalled = window.matchMedia('(display-mode: standalone)').matches ||
                         window.navigator.standalone === true ||
                         document.referrer.includes('android-app://');
        // Loyalty-C WS-B: If standalone mode detected (user already installed PWA, e.g., iOS Add to Home Screen),
        // notify backend to award PWAInstall mission points. Fire-and-forget — silent on failure.
        if (this.isInstalled) {
            this.notifyPwaInstalledBackend();
        }
        return this.isInstalled;
    },

    // Loyalty-C WS-B: Notify backend that PWA is installed (triggers PWAInstall mission — one-time reward).
    // Fire-and-forget: silent on no-token, network error, or already-awarded (backend is idempotent).
    async notifyPwaInstalledBackend() {
        try {
            var token = localStorage.getItem('customer_token');
            if (!token) return; // Not logged in — mission will trigger on next login + install detection
            var resp = await fetch('/api/customer-profile/pwa-installed', {
                method: 'POST',
                headers: { 'X-Customer-Token': token }
            });
            if (resp.ok) {
                var data = await resp.json();
                if (data && data.pointsAwarded > 0) {
                    console.log('PWA install mission awarded: +' + data.pointsAwarded + ' points');
                    // Show subtle toast for points reward
                    if (window.vananPWA && window.vananPWA.showPointsToast) {
                        window.vananPWA.showPointsToast(data.pointsAwarded);
                    }
                }
            }
        } catch (e) {
            console.warn('notifyPwaInstalledBackend failed (non-blocking):', e);
        }
    },

    // Loyalty-C WS-B: Show subtle toast for awarded mission points.
    showPointsToast(points) {
        var toast = document.createElement('div');
        toast.style.cssText = 'position:fixed;bottom:20px;left:50%;transform:translateX(-50%);background:rgba(34,139,34,0.95);color:white;padding:10px 20px;border-radius:24px;font-size:14px;z-index:99999;box-shadow:0 4px 16px rgba(0,0,0,0.3);';
        toast.textContent = '🎉 +' + points + ' điểm thưởng!';
        document.body.appendChild(toast);
        setTimeout(function() {
            if (toast && toast.parentNode) {
                toast.style.opacity = '0';
                toast.style.transition = 'opacity 0.4s';
                setTimeout(function() { if (toast.parentNode) toast.remove(); }, 400);
            }
        }, 3500);
    },

    async showInstallPrompt() {
        if (this.isInstalled) {
            // Explicit feedback: user tapped install on an already-installed app.
            this._showInstallStatusToast('installed');
            return false;
        }

        // D3 (2026-10-24): in-app browsers (Zalo/Messenger/Facebook WebView) can NEVER
        // install a PWA — no point scheduling an auto-prompt. Explicit message instead.
        if (this._isInAppBrowser()) {
            this._showInstallStatusToast('inapp');
            return false;
        }

        // Android/Desktop Chrome: use beforeinstallprompt
        if (this.deferredPrompt) {
            try {
                const result = await this.deferredPrompt.prompt();
                const outcome = await result.userChoice;

                if (outcome === 'accepted') {
                    this.isInstalled = true;
                    console.log('PWA installation accepted');
                    this._clearInstallRequested();
                    // In-progress toast now; the definitive "thành công"
                    // confirmation fires on the 'appinstalled' event below.
                    this._showInstallStatusToast('pending');
                    // Loyalty-C WS-B: Notify backend to award PWAInstall mission points.
                    this.notifyPwaInstalledBackend();
                    return true;
                } else {
                    console.log('PWA installation dismissed');
                    // User actively declined — clear the retry flag (don't nag).
                    this._clearInstallRequested();
                    // Clear deferredPrompt — Chrome only allows prompt() once per event.
                    // Next page load may fire beforeinstallprompt again (if engagement heuristic met).
                    this.deferredPrompt = null;
                    // Explicit feedback: user cancelled — never silent.
                    this._showInstallStatusToast('dismissed');
                    return false;
                }
            } catch (error) {
                console.error('Failed to show install prompt:', error);
                // prompt() can be blocked without a user gesture — RESTORE the
                // flag so the next visit retries automatically (the flag must
                // not be consumed by a prompt that never appeared).
                try { localStorage.setItem('vanan_install_requested', '1'); } catch (e) {}
                this.deferredPrompt = null;
                // Explicit feedback: prompt could not be shown — tell the user
                // what to do instead of failing silently.
                this._showInstallStatusToast('blocked');
                return false;
            }
        }

        // iOS Safari: no beforeinstallprompt support — show instructions
        const isIOS = /iPad|iPhone|iPod/.test(navigator.userAgent) && !window.MSStream;
        if (isIOS) {
            this.showInstallHelpToast('iOS', 'Nhấn nút Share → "Thêm vào Màn hình chính"');
            return false;
        }

        // Android/Desktop: beforeinstallprompt hasn't fired yet (Chrome engagement
        // heuristic: needs a tap + ~30s of use) or was already consumed.
        // Frictionless flow (2026-10-16): persist an install-requested flag →
        // the native prompt AUTO-FIRES on the next visit. No complex browser
        // steps (no chrome://settings data clearing needed).
        await this._handlePromptUnavailable();
        return false;
    },

    // D2 (2026-10-24): before showing the generic "blocked / not ready" guidance,
    // check whether this app is ALREADY installed (WebAPK). Clearing site data does
    // NOT uninstall a WebAPK — in that state beforeinstallprompt never fires and the
    // user would otherwise loop "không cài được" forever. Requires
    // related_applications(platform=webapp) in the manifest (Gateway serves it).
    async _isInstalledWebApp() {
        try {
            if (!navigator.getInstalledRelatedApps) return false;
            var apps = await navigator.getInstalledRelatedApps();
            return !!(apps && apps.length > 0);
        } catch (e) {
            return false;
        }
    },

    async _handlePromptUnavailable() {
        if (await this._isInstalledWebApp()) {
            this._showInstallStatusToast('installed');
            return;
        }
        this.requestInstallOnNextVisit();
    },

    // D3 (2026-10-24): embedded WebViews (Zalo / Messenger / Facebook / Line...) —
    // detected via UA tokens. Install is impossible there; the explicit toast
    // tells the user to open the link in Chrome (with a copy-link button).
    _isInAppBrowser() {
        var ua = navigator.userAgent || '';
        return /Zalo|FBAN|FBAV|FBBV|FB_IAB|FBAN\/Messenger|Messenger|Line\/|Instagram/i.test(ua);
    },

    // D6 (2026-10-24): diagnostic summary appended to the blocked toast —
    // screenshotable evidence (same pattern as directory-pwa.js). Technical
    // state only — no personal data.
    _diagState() {
        var chromeMajor = 0;
        var m = /Chrome\/(\d+)/.exec(navigator.userAgent || '');
        if (m) chromeMajor = parseInt(m[1], 10);
        var displayMode = window.matchMedia('(display-mode: standalone)').matches
            ? 'standalone' : 'browser';
        var swCtrl = !!(navigator.serviceWorker && navigator.serviceWorker.controller);
        return 'diag: bip=' + !!this.deferredPrompt + ' · swCtrl=' + swCtrl +
            ' · display=' + displayMode + ' · chrome=' + (chromeMajor || '?') +
            ' · installed=' + this.isInstalled;
    },

    // Frictionless install (2026-10-16): Chrome only fires beforeinstallprompt
    // after the engagement heuristic is met (user tapped the page + viewed ~30s).
    // If the user taps install before that, persist a flag — on the NEXT visit the
    // native prompt auto-fires, so the user never has to clear site data or use
    // the browser menu.
    _clearInstallRequested() {
        try { localStorage.removeItem('vanan_install_requested'); } catch (e) {}
    },

    requestInstallOnNextVisit() {
        var alreadyRequested = false;
        try {
            alreadyRequested = localStorage.getItem('vanan_install_requested') === '1';
            localStorage.setItem('vanan_install_requested', '1');
        } catch (e) { /* storage unavailable — fall back to toast only */ }
        // Repeat request with the flag already set = Chrome is NOT firing
        // beforeinstallprompt at all (app already installed, or prompt
        // suppressed). Show real guidance instead of looping the same toast.
        this.showInstallHelpToast('Android', null, alreadyRequested);
        return false;
    },

    // Show non-blocking toast with install help.
    // When hint is null, shows clear-site-data instructions (Chrome suppressed prompt).
    showInstallHelpToast(platform, hint, isBlocked) {
        // Remove any existing toast
        var existing = document.getElementById('vanan-install-help-toast');
        if (existing) existing.remove();

        var toast = document.createElement('div');
        toast.id = 'vanan-install-help-toast';
        toast.style.cssText = 'position:fixed;bottom:20px;left:50%;transform:translateX(-50%);background:rgba(139,69,19,0.95);color:white;padding:16px 20px;border-radius:16px;font-size:14px;z-index:99999;box-shadow:0 4px 16px rgba(0,0,0,0.3);max-width:92vw;text-align:center;line-height:1.5;';

        if (isBlocked) {
            // Repeated install request but beforeinstallprompt never fires —
            // the app is probably already installed (home-icon removal does
            // NOT uninstall the WebAPK) or Chrome suppressed the prompt.
            toast.innerHTML =
                '<div style="font-weight:600;margin-bottom:8px;font-size:15px;">Chrome chưa cho phép cài tự động</div>' +
                '<div style="opacity:0.9;margin-bottom:10px;font-size:13px;line-height:1.6;text-align:left;">' +
                'Có thể app <b>đã được cài đặt trước đó</b> — kiểm tra trong <b>Cài đặt → Ứng dụng</b> trên điện thoại ' +
                '(xóa icon màn hình KHÔNG gỡ app). Nếu app đã cài, mở trực tiếp từ danh sách ứng dụng.<br><br>' +
                'Nếu chưa cài: menu trình duyệt <b>⋮ → "Thêm vào Màn hình chính"</b>.' +
                '</div>' +
                '<div style="margin-top:8px;padding-top:8px;border-top:1px solid rgba(255,255,255,0.25);font-size:11px;opacity:0.8;text-align:left;">' + this._diagState() + '</div>' +
                '<button onclick="var t=document.getElementById(\'vanan-install-help-toast\'); if(t) t.remove();" style="background:white;color:#8B4513;border:none;padding:8px 16px;border-radius:8px;font-weight:600;cursor:pointer;font-size:13px;">Đã hiểu</button>';
        } else if (hint) {
            // iOS: show Share → Add to Home Screen instructions
            toast.innerHTML = '<div style="font-weight:600;margin-bottom:8px;">Cài đặt Vạn An App</div>' +
                '<div style="opacity:0.9;margin-bottom:12px;">' + hint + '</div>' +
                '<button onclick="window.location.reload()" style="background:white;color:#8B4513;border:none;padding:8px 16px;border-radius:8px;font-weight:600;cursor:pointer;font-size:13px;">Đã hiểu</button>';
        } else {
            // Android/Desktop: prompt not ready (engagement heuristic ~30s) or Chrome
            // suppressed it. Frictionless: the native prompt auto-fires next visit.
            toast.innerHTML =
                '<div style="font-weight:600;margin-bottom:8px;font-size:15px;">App đang chuẩn bị cài đặt</div>' +
                '<div style="opacity:0.9;margin-bottom:10px;font-size:13px;line-height:1.5;">Hộp thoại cài đặt sẽ <b>tự động hiện</b> ở lần mở app kế tiếp — bạn không cần làm gì thêm.</div>' +
                '<div style="background:rgba(255,255,255,0.15);border-radius:8px;padding:10px;margin-bottom:12px;text-align:left;font-size:12px;line-height:1.6;">' +
                'Nếu hộp thoại không hiện: mở menu trình duyệt <b>⋮ → "Thêm vào Màn hình chính"</b>.<br>' +
                'Chrome yêu cầu dùng app khoảng <b>30 giây</b> trước khi cho phép cài (quy định của Chrome).' +
                '</div>' +
                '<button onclick="var t=document.getElementById(\'vanan-install-help-toast\'); if(t) t.remove();" style="background:white;color:#8B4513;border:none;padding:8px 16px;border-radius:8px;font-weight:600;cursor:pointer;font-size:13px;">Đã hiểu</button>';
        }
        document.body.appendChild(toast);

        // Auto-dismiss after 30s (longer for reading instructions)
        setTimeout(function() {
            if (toast && toast.parentNode) {
                toast.style.opacity = '0';
                toast.style.transition = 'opacity 0.3s';
                setTimeout(function() { if (toast.parentNode) toast.remove(); }, 300);
            }
        }, 30000);
    },

    // Explicit install-outcome feedback (2026-10-24): every terminal state of
    // the install flow surfaces a visible result — in-progress, success,
    // cancelled, blocked/error, or already-installed. Reuses the same toast
    // element id as showInstallHelpToast so messages replace instead of stack.
    _showInstallStatusToast(kind) {
        var existing = document.getElementById('vanan-install-help-toast');
        if (existing) existing.remove();

        var configs = {
            pending: {
                bg: 'rgba(139,69,19,0.97)',
                html: '<div style="font-weight:600;font-size:15px;">Đang cài đặt app…</div>' +
                      '<div style="opacity:0.92;margin-top:4px;font-size:13px;">Vui lòng chờ trong giây lát.</div>',
                ms: 12000
            },
            success: {
                bg: 'rgba(34,139,34,0.97)',
                html: '<div style="font-weight:600;font-size:15px;">Cài đặt thành công!</div>' +
                      '<div style="opacity:0.92;margin-top:4px;font-size:13px;">App đã được thêm vào thiết bị — mở từ màn hình chính hoặc danh sách ứng dụng.</div>',
                ms: 9000
            },
            dismissed: {
                bg: 'rgba(90,90,90,0.95)',
                html: '<div style="font-weight:600;font-size:15px;">Bạn đã chọn chưa cài đặt</div>' +
                      '<div style="opacity:0.92;margin-top:4px;font-size:13px;">Có thể cài lại bất cứ lúc nào bằng nút "Cài đặt" trên app.</div>',
                ms: 8000
            },
            blocked: {
                bg: 'rgba(160,40,40,0.97)',
                html: '<div style="font-weight:600;font-size:15px;">Chrome chưa mở được hộp thoại cài đặt</div>' +
                      '<div style="opacity:0.92;margin-top:4px;font-size:13px;line-height:1.6;">Chrome yêu cầu thao tác bấm để mở hộp thoại.<br>' +
                      'Bấm lại nút <b>"Cài đặt"</b> trên app, hoặc dùng menu trình duyệt <b>⋮ → "Cài đặt ứng dụng"</b>.</div>' +
                      '<div style="margin-top:8px;padding-top:8px;border-top:1px solid rgba(255,255,255,0.25);font-size:11px;opacity:0.8;text-align:left;">' + this._diagState() + '</div>',
                ms: 15000
            },
            ready: {
                bg: 'rgba(44,95,45,0.97)',
                html: '<div style="font-weight:600;font-size:15px;">App sẵn sàng để cài đặt</div>' +
                      '<div style="opacity:0.92;margin-top:4px;font-size:13px;">Chrome đã cho phép cài — bấm nút <b>"Cài đặt"</b> trên app để mở hộp thoại cài đặt.</div>',
                ms: 12000
            },
            installed: {
                bg: 'rgba(34,139,34,0.95)',
                html: '<div style="font-weight:600;font-size:15px;">App đã được cài đặt</div>' +
                      '<div style="opacity:0.92;margin-top:4px;font-size:13px;line-height:1.6;">Mở app từ màn hình chính hoặc danh sách ứng dụng trên thiết bị.<br>' +
                      'Muốn cài lại từ đầu: <b>Cài đặt → Ứng dụng</b> → gỡ cài đặt app này trước ' +
                      '(xóa icon hoặc dữ liệu trình duyệt KHÔNG gỡ được app).</div>',
                ms: 12000
            },
            inapp: {
                bg: 'rgba(120,60,20,0.97)',
                html: '<div style="font-weight:600;font-size:15px;">Không thể cài app từ trình duyệt nhúng</div>' +
                      '<div style="opacity:0.92;margin-top:4px;font-size:13px;line-height:1.6;text-align:left;">Bạn đang mở link bên trong app khác (Zalo/Messenger...).<br>' +
                      'Hãy mở bằng trình duyệt <b>Chrome</b> rồi bấm cài lại.</div>' +
                      '<button onclick="try{navigator.clipboard.writeText(window.location.href);this.textContent=\'Đã sao chép link!\';}catch(e){}" ' +
                      'style="margin-top:10px;background:white;color:#783c14;border:none;padding:7px 14px;border-radius:20px;font-weight:600;cursor:pointer;font-size:13px;">Sao chép link</button>',
                ms: 20000
            }
        };
        var cfg = configs[kind];
        if (!cfg) return;

        var toast = document.createElement('div');
        toast.id = 'vanan-install-help-toast';
        toast.style.cssText = 'position:fixed;bottom:20px;left:50%;transform:translateX(-50%);background:' + cfg.bg + ';color:white;padding:14px 20px;border-radius:16px;font-size:14px;z-index:99999;box-shadow:0 4px 16px rgba(0,0,0,0.3);max-width:92vw;text-align:center;line-height:1.5;';
        toast.innerHTML = cfg.html +
            '<button onclick="var t=document.getElementById(\'vanan-install-help-toast\'); if(t) t.remove();" style="margin-top:10px;background:white;color:#333;border:none;padding:7px 18px;border-radius:20px;font-weight:600;cursor:pointer;font-size:13px;">Đã hiểu</button>';
        document.body.appendChild(toast);

        setTimeout(function() {
            if (toast && toast.parentNode) {
                toast.style.opacity = '0';
                toast.style.transition = 'opacity 0.3s';
                setTimeout(function() { if (toast.parentNode) toast.remove(); }, 300);
            }
        }, cfg.ms);
    },

    // Detect if running on iOS (no beforeinstallprompt support)
    isIOS() {
        return /iPad|iPhone|iPod/.test(navigator.userAgent) && !window.MSStream;
    },

    // Check if beforeinstallprompt is available (Android/Desktop)
    canInstallNative() {
        return this.deferredPrompt !== null;
    },

    // Notifications
    async requestNotificationPermission() {
        if ('Notification' in window) {
            const permission = await Notification.requestPermission();
            return permission;
        }
        return 'denied';
    },

    async showNotification(title, body, icon = '/icons/icon-192x192.png') {
        if ('Notification' in window && Notification.permission === 'granted') {
            try {
                const notification = new Notification(title, {
                    body: body,
                    icon: icon,
                    badge: '/icons/badge-72x72.png',
                    vibrate: [100, 50, 100],
                    tag: 'vanan-notification',
                    renotify: true
                });

                // Auto-close after 5 seconds
                setTimeout(() => {
                    notification.close();
                }, 5000);

                return true;
            } catch (error) {
                console.error('Failed to show notification:', error);
                return false;
            }
        }
        return false;
    },

    // PU3: check push support (SW + PushManager). iOS Safari → false (no web push).
    isPushSupported() {
        return 'serviceWorker' in navigator && 'PushManager' in window;
    },

    // Push Notifications - ENABLED in Wave 9 (KhachLink-W4)
    async subscribeToPush() {
        if ('serviceWorker' in navigator && 'PushManager' in window) {
            try {
                const registration = await navigator.serviceWorker.ready;
                const subscription = await registration.pushManager.subscribe({
                    userVisibleOnly: true,
                    applicationServerKey: this.urlB64ToUint8Array('BJIeg2XokT35UrNdXV26uTiMa0CxwbRI5Fmb9j4djeSdXO74U1wS6BD15MlnvYppLtDx2Rbm01TSkcVcf7p58RE')
                });

                console.log('Push subscription successful:', subscription);
                return JSON.stringify(subscription);
            } catch (error) {
                console.error('Failed to subscribe to push:', error);
                return null;
            }
        }
        console.warn('Push notifications not supported in this browser');
        return null;
    },

    // Phase 5: Unsubscribe from push (browser side — removes PushSubscription from SW)
    async unsubscribeFromPush() {
        if ('serviceWorker' in navigator && 'PushManager' in window) {
            try {
                const registration = await navigator.serviceWorker.ready;
                const subscription = await registration.pushManager.getSubscription();
                if (subscription) {
                    await subscription.unsubscribe();
                    console.log('Push subscription removed (browser side)');
                }
            } catch (error) {
                console.error('Failed to unsubscribe from push:', error);
            }
        }
    },

    // ─── Phase 5 Session 10 (5.10): Notification alerts — bell sound + vibration ───
    // Prefs stored in Cache API (SW-accessible at push time; localStorage is NOT).
    // Default: sound=true, vibrate=true (ON when customer grants notification permission).

    // Cache key for notification prefs (shared between page and SW).
    _prefsCacheName: 'vanan-notification-prefs',
    _prefsCacheKey: 'prefs',

    // Set notification prefs (sound + vibrate). Called by Profile.razor toggle.
    // Writes JSON { sound: bool, vibrate: bool } into Cache API so the service worker
    // can read it synchronously when a push event arrives.
    async setNotificationPrefs(sound, vibrate) {
        if (!('caches' in window)) {
            console.warn('Cache API unavailable — notification prefs not persisted');
            return false;
        }
        try {
            const cache = await caches.open(this._prefsCacheName);
            const payload = JSON.stringify({ sound: !!sound, vibrate: !!vibrate });
            const response = new Response(payload, {
                headers: { 'Content-Type': 'application/json' }
            });
            await cache.put(this._prefsCacheKey, response);
            console.log('[PWA] Notification prefs saved:', { sound, vibrate });
            return true;
        } catch (error) {
            console.error('[PWA] Failed to save notification prefs:', error);
            return false;
        }
    },

    // Get notification prefs. Returns { sound: bool, vibrate: bool } with defaults
    // { sound: true, vibrate: true } if Cache miss (first run / cache cleared).
    async getNotificationPrefs() {
        const defaults = { sound: true, vibrate: true };
        if (!('caches' in window)) return defaults;
        try {
            const cache = await caches.open(this._prefsCacheName);
            const response = await cache.match(this._prefsCacheKey);
            if (!response) return defaults;
            const prefs = await response.json();
            return {
                sound: prefs.sound !== false,
                vibrate: prefs.vibrate !== false
            };
        } catch (error) {
            console.error('[PWA] Failed to read notification prefs — using defaults:', error);
            return defaults;
        }
    },

    // Play bell sound using Web Audio API (no asset file needed — cross-platform).
    // Generates a pleasant two-tone bell using OscillatorNode. Called when SW
    // postMessage({ type: 'play-bell' }) arrives AND sound pref is ON.
    // iOS: requires user gesture for first AudioContext; subsequent plays work
    // while app is foregrounded. Background push on iOS = OS default sound only.
    playBellSound() {
        try {
            const AudioCtx = window.AudioContext || window.webkitAudioContext;
            if (!AudioCtx) {
                console.warn('[PWA] Web Audio API not supported — bell skipped');
                return;
            }
            const ctx = new AudioCtx();
            const now = ctx.currentTime;
            // Two-tone bell: 880Hz then 660Hz, 150ms each, with exponential decay.
            const tones = [
                { freq: 880, start: 0,    dur: 0.18 },
                { freq: 660, start: 0.12, dur: 0.25 }
            ];
            tones.forEach(t => {
                const osc = ctx.createOscillator();
                const gain = ctx.createGain();
                osc.type = 'sine';
                osc.frequency.value = t.freq;
                gain.gain.setValueAtTime(0.0001, now + t.start);
                gain.gain.exponentialRampToValueAtTime(0.3, now + t.start + 0.02);
                gain.gain.exponentialRampToValueAtTime(0.0001, now + t.start + t.dur);
                osc.connect(gain);
                gain.connect(ctx.destination);
                osc.start(now + t.start);
                osc.stop(now + t.start + t.dur + 0.05);
            });
            // Close context after bell finishes to free resources.
            setTimeout(() => { try { ctx.close(); } catch (e) { /* already closed */ } }, 600);
            console.log('[PWA] Bell sound played (Web Audio API)');
        } catch (error) {
            console.error('[PWA] Failed to play bell sound:', error);
        }
    },

    // Setup SW→page message listener for foreground bell. Called once during
    // setupEventListeners. When SW receives a push and app is foregrounded, it
    // postMessage({ type: 'play-bell' }) to all clients; this listener plays the bell.
    _bellListenerInstalled: false,
    setupBellMessageListener() {
        if (this._bellListenerInstalled) return;
        if (!('serviceWorker' in navigator)) return;
        navigator.serviceWorker.addEventListener('message', async (event) => {
            if (event.data && event.data.type === 'play-bell') {
                const prefs = await this.getNotificationPrefs();
                if (prefs.sound) {
                    this.playBellSound();
                }
            }
        });
        this._bellListenerInstalled = true;
        console.log('[PWA] Bell message listener installed (SW→page)');
    },

    // Network status
    isOnline() {
        return navigator.onLine;
    },

    // Standalone mode detection
    isStandalone() {
        return window.matchMedia('(display-mode: standalone)').matches ||
               window.navigator.standalone === true ||
               document.referrer.includes('android-app://');
    },

    // Cache management
    async clearCaches() {
        if ('caches' in window) {
            try {
                const cacheNames = await caches.keys();
                await Promise.all(
                    cacheNames.map(cacheName => caches.delete(cacheName))
                );
                console.log('All caches cleared');
                return true;
            } catch (error) {
                console.error('Failed to clear caches:', error);
                return false;
            }
        }
        return false;
    },

    // Event listeners setup
    dotNetRef: null,

    setupEventListeners(dotNetRef) {
        this.dotNetRef = dotNetRef;

        // beforeinstallprompt + appinstalled listeners are registered at bottom of file
        // (immediately on script load) to avoid race condition where Chrome fires
        // beforeinstallprompt before Blazor WASM boots and calls setupEventListeners().

        // Network status events
        window.addEventListener('online', () => {
            console.log('Network connection restored');
            if (this.dotNetRef) {
                this.dotNetRef.invokeMethodAsync('HandleOnlineStateChanged', true);
            }
        });

        window.addEventListener('offline', () => {
            console.log('Network connection lost');
            if (this.dotNetRef) {
                this.dotNetRef.invokeMethodAsync('HandleOnlineStateChanged', false);
            }
        });

        // Service worker messages
        if ('serviceWorker' in navigator) {
            navigator.serviceWorker.addEventListener('message', (event) => {
                if (event.data && event.data.type === 'NOTIFICATION') {
                    if (this.dotNetRef) {
                        this.dotNetRef.invokeMethodAsync('HandleNotificationReceived', event.data.message);
                    }
                }
                // #134-fix: Clear stale instance config cache (old format without IsActive field)
                if (event.data && event.data.type === 'CLEAR_INSTANCE_CONFIG_CACHE') {
                    console.log('[PWA] Clearing stale instance config localStorage cache');
                    try {
                        // Remove old cache key (v1 format — no IsActive field)
                        localStorage.removeItem('khachlink_instance_config');
                        localStorage.removeItem('khachlink_instance_config_v2');
                    } catch (e) {
                        console.warn('[PWA] Failed to clear instance config cache:', e);
                    }
                }
            });
        }

        // Phase 5 Session 10: Install bell message listener (SW→page foreground bell)
        this.setupBellMessageListener();

        // Page visibility for background sync
        document.addEventListener('visibilitychange', () => {
            if (!document.hidden && this.dotNetRef) {
                // Page became visible, could trigger data sync
                this.dotNetRef.invokeMethodAsync('HandlePageVisible');
            }
        });
    },

    // Utility methods
    urlB64ToUint8Array(base64String) {
        const padding = '='.repeat((4 - base64String.length % 4) % 4);
        const base64 = (base64String + padding)
            .replace(/-/g, '+')
            .replace(/_/g, '/');

        const rawData = window.atob(base64);
        const outputArray = new Uint8Array(rawData.length);

        for (let i = 0; i < rawData.length; ++i) {
            outputArray[i] = rawData.charCodeAt(i);
        }
        return outputArray;
    },

    // Background sync simulation
    async syncData(data) {
        if ('serviceWorker' in navigator) {
            try {
                const registration = await navigator.serviceWorker.ready;
                
                // Store data for background sync
                const db = await this.openDB();
                const tx = db.transaction('sync-queue', 'readwrite');
                const store = tx.objectStore('sync-queue');
                await store.add({
                    id: Date.now(),
                    data: data,
                    timestamp: new Date().toISOString()
                });
                
                console.log('Data queued for background sync');
                return true;
            } catch (error) {
                console.error('Failed to queue data for sync:', error);
                return false;
            }
        }
        return false;
    },

    // IndexedDB helper for offline storage
    async openDB() {
        return new Promise((resolve, reject) => {
            const request = indexedDB.open('VanAnPWA', 1);
            
            request.onerror = () => reject(request.error);
            request.onsuccess = () => resolve(request.result);
            
            request.onupgradeneeded = (event) => {
                const db = event.target.result;
                
                if (!db.objectStoreNames.contains('sync-queue')) {
                    const store = db.createObjectStore('sync-queue', { keyPath: 'id', autoIncrement: true });
                    store.createIndex('timestamp', 'timestamp', { unique: false });
                }
                
                if (!db.objectStoreNames.contains('offline-data')) {
                    const store = db.createObjectStore('offline-data', { keyPath: 'id' });
                    store.createIndex('type', 'type', { unique: false });
                }
            };
        });
    },

    // Notify service worker update
    notifyServiceWorkerUpdated() {
        if (this.dotNetRef) {
            this.dotNetRef.invokeMethodAsync('HandleServiceWorkerUpdated');
        }
    },

    // W17-T5: Get current GPS position for Store Finder
    // Rejects with a proper Error carrying a user-friendly message based on
    // GeolocationPositionError.code. Rejecting with the raw error object makes
    // Blazor's JSRuntime surface "[object GeolocationPositionError]" as the
    // exception message (NearbyProducts GPS error bug).
    getCurrentPosition() {
        return new Promise((resolve, reject) => {
            if (!navigator.geolocation) {
                reject(new Error('Trình duyệt không hỗ trợ định vị GPS.'));
                return;
            }
            navigator.geolocation.getCurrentPosition(
                (pos) => resolve({ lat: pos.coords.latitude, lng: pos.coords.longitude }),
                (err) => {
                    let msg = 'Không lấy được vị trí GPS.';
                    // GeolocationPositionError.code: 1=PERMISSION_DENIED, 2=POSITION_UNAVAILABLE, 3=TIMEOUT
                    switch (err && err.code) {
                        case 1: msg = 'Quyền truy cập vị trí bị từ chối. Vui lòng cấp quyền GPS cho trang web.'; break;
                        case 2: msg = 'Không xác định được vị trí. Vui lòng bật GPS và thử lại ở nơi có tín hiệu tốt hơn.'; break;
                        case 3: msg = 'Hết thời gian chờ GPS. Vui lòng thử lại.'; break;
                    }
                    reject(new Error(msg));
                },
                { timeout: 8000, maximumAge: 60000, enableHighAccuracy: false }
            );
        });
    },

    // PR6E CI-C: non-prompting position — chỉ trả vị trí khi quyền geolocation đã granted.
    // null khi chưa cấp quyền/denied/lỗi — banner geofence KHÔNG được prompt quyền (SRS: hiện
    // khi trong geofence, tức cần biết vị trí trước mà không làm phiền khách).
    getPositionIfGranted: async function () {
        try {
            if (!navigator.permissions || !navigator.geolocation) return null;
            var perm = await navigator.permissions.query({ name: 'geolocation' });
            if (perm.state !== 'granted') return null;
            var pos = await new Promise(function (resolve, reject) {
                navigator.geolocation.getCurrentPosition(resolve, reject,
                    { timeout: 5000, maximumAge: 60000, enableHighAccuracy: false });
            });
            return { lat: pos.coords.latitude, lng: pos.coords.longitude };
        } catch (e) { return null; }
    },

    // CC-S3 (Sprint 3): Scroll a container to bottom (for chat auto-scroll)
    scrollToSection(elementId) {
        const el = document.getElementById(elementId);
        if (el) el.scrollIntoView({ behavior: 'smooth', block: 'start' });
    },
    scrollToBottom(elementId) {
        const el = document.getElementById(elementId);
        if (el) el.scrollTop = el.scrollHeight;
    },

    // CC-W4 (FR-VS-3): geofence check-in — khách mở trang shop khi đang ở gần cửa hàng.
    // Chỉ gửi khi: đã đăng nhập (customer_token) + GPS đã cấp quyền sẵn (không prompt)
    // + shop có tọa độ + khoảng cách <= 500m. Fire-and-forget, lỗi → bỏ lặng.
    checkIn: {
        _done: false,
        _maxMeters: 500,
        tryCheckIn: async function (shopLat, shopLng) {
            try {
                if (this._done) return;
                this._done = true;
                var token = null, deviceId = null;
                try {
                    token = localStorage.getItem('customer_token');
                    deviceId = localStorage.getItem('customer_device_id');
                } catch (e) { return; }
                if (!token || shopLat == null || shopLng == null) return;
                if (!navigator.permissions || !navigator.geolocation) return;
                var perm = await navigator.permissions.query({ name: 'geolocation' });
                if (perm.state !== 'granted') return;
                var pos = await new Promise(function (resolve, reject) {
                    navigator.geolocation.getCurrentPosition(resolve, reject,
                        { timeout: 5000, maximumAge: 60000, enableHighAccuracy: false });
                });
                if (vananCheckInDist(pos.coords.latitude, pos.coords.longitude, shopLat, shopLng) > this._maxMeters) return;
                var headers = { 'Content-Type': 'application/json', 'X-Customer-Token': token };
                if (deviceId) headers['X-Customer-Device-Id'] = deviceId;
                await fetch('/api/customer-context/me/check-in', {
                    method: 'POST',
                    headers: headers,
                    body: JSON.stringify({ latitude: pos.coords.latitude, longitude: pos.coords.longitude })
                });
            } catch (e) { /* check-in best-effort — never break storefront */ }
        }
    },
};

// ============================================================================
// BADGE-01: PWA Badging API — số thông báo chưa đọc trên icon app (kiểu Zalo).
// Called from Blazor (Notifications.razor / MainLayout) để đồng bộ badge với
// unread count thật sau khi user đọc / đánh dấu đã đọc.
// Support: Chrome/Edge installed PWA (Android + desktop), iOS ≥16.4 home-screen.
// No-op trên browser không hỗ trợ — guard 'setAppBadge' in navigator.
// ============================================================================
window.vananBadge = {
    // Đặt badge = n (0 → clear). Trả Promise — Blazor await được.
    set(n) {
        if (!('setAppBadge' in navigator)) return Promise.resolve(false);
        const count = Math.max(0, Math.floor(Number(n) || 0));
        const p = count > 0 ? navigator.setAppBadge(count) : navigator.clearAppBadge();
        return p.then(() => true).catch(err => {
            console.warn('[PWA] setAppBadge failed:', err);
            return false;
        });
    },
    clear() {
        if (!('clearAppBadge' in navigator)) return Promise.resolve(false);
        return navigator.clearAppBadge().then(() => true).catch(() => false);
    }
};

// Utility functions called from Blazor components
window.updatePageTitle = (title) => { document.title = title; };
window.applyThemeClass = (themeClass) => {
    const body = document.body;
    body.classList.forEach(c => { if (c.startsWith('theme-')) body.classList.remove(c); });
    body.classList.add(themeClass);
};

// ============================================================================
// SF-W2 (B5): scroll-reveal micro-motion — IntersectionObserver adds `revealed`
// to `.reveal-on-scroll` elements when they enter the viewport. Vanilla IO, no
// lib. FOUC-safe: elements are only hidden after JS marks them `reveal-armed`
// (no JS / no IO / reduced-motion → everything stays visible).
// ============================================================================
window.vananReveal = {
    _observer: null,
    _reduced() {
        return !!(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
    },
    _ensureObserver() {
        if (this._observer || !('IntersectionObserver' in window)) return;
        const self = this;
        this._observer = new IntersectionObserver(function (entries) {
            entries.forEach(function (entry) {
                if (entry.isIntersecting) {
                    entry.target.classList.add('revealed');
                    self._observer.unobserve(entry.target);
                }
            });
        }, { threshold: 0.12, rootMargin: '0px 0px -8% 0px' });
    },
    // Arm + observe every .reveal-on-scroll element currently in the DOM.
    // Safe to call again after Blazor re-renders — armed/revealed elements skip.
    scan(root) {
        const scope = root || document;
        const els = scope.querySelectorAll('.reveal-on-scroll:not(.revealed):not(.reveal-armed)');
        if (!els.length) return;
        // Reduced motion or no IO support → reveal immediately, never hide.
        if (this._reduced() || !('IntersectionObserver' in window)) {
            els.forEach(function (el) { el.classList.add('revealed'); });
            return;
        }
        this._ensureObserver();
        const observer = this._observer;
        const vh = window.innerHeight;
        const doc = document.documentElement;
        const maxScrollTop = Math.max(0, Math.max(doc.scrollHeight, document.body.scrollHeight) - vh);
        els.forEach(function (el) {
            // Bottom-anchored edge case (RV 2026-11-07): an element pinned so close
            // to the document bottom that it can never rise above the shrunken
            // root line (rootMargin -8% + threshold 0.12 of itself) would stay
            // invisible forever → reveal it eagerly instead.
            const docTop = el.getBoundingClientRect().top + window.scrollY;
            const topAtMaxScroll = docTop - maxScrollTop;
            if (topAtMaxScroll + 0.12 * el.offsetHeight >= vh * 0.92) {
                el.classList.add('revealed');
                return;
            }
            el.classList.add('reveal-armed');
            observer.observe(el);
        });
    }
};

// ============================================================================
// IMMEDIATE EVENT LISTENERS — registered on script load, NOT waiting for Blazor.
// Race condition fix: Chrome fires `beforeinstallprompt` right after evaluating
// manifest.json (during page load), but Blazor WASM takes 3-5s to boot before
// calling setupEventListeners(). By then the event is already gone.
// These listeners capture the event immediately and store it in deferredPrompt.
// ============================================================================

window.addEventListener('beforeinstallprompt', (e) => {
    e.preventDefault();
    window.vananPWA.deferredPrompt = e;
    console.log('[PWA] beforeinstallprompt FIRED — app is installable, deferredPrompt captured');
    console.log('[PWA] platforms:', e.platforms, 'userChoice result:', e.userChoice);

    // Frictionless install (2026-10-16): if the user tapped "Cài app" on a previous
    // visit before Chrome was ready (engagement heuristic), auto-fire the native
    // prompt now — no data clearing / browser menu steps required.
    // 2026-10-24: the flag is consumed INSIDE showInstallPrompt (only on
    // 'accepted'/'dismissed' outcomes) — a silently-blocked auto-prompt (no
    // user gesture) restores the flag instead of stranding the flow. The
    // Blazor install button is also surfaced as a gesture-based fallback.
    // 2026-10-24 (v29): Chrome REJECTS prompt() without a user gesture
    // (NotAllowedError) → auto-prompt failed on real devices and showed a
    // scary red toast on every entry. Gesture-based: surface the button +
    // a gentle "ready" hint; the user's tap IS the gesture that opens the
    // native dialog.
    var installRequested = false;
    try { installRequested = localStorage.getItem('vanan_install_requested') === '1'; } catch (err) {}
    if (installRequested) {
        if (window.vananPWA.dotNetRef) {
            window.vananPWA.dotNetRef.invokeMethodAsync('HandleBeforeInstallPromptFired')
                .catch(() => { /* Blazor not ready yet */ });
        }
        window.vananPWA._showInstallStatusToast('ready');
        return;
    }

    // Notify Blazor so it can show the install button at the right time
    // (only when the browser confirms the app is installable)
    if (window.vananPWA.dotNetRef) {
        window.vananPWA.dotNetRef.invokeMethodAsync('HandleBeforeInstallPromptFired')
            .catch(() => { /* Blazor not ready yet — prompt will show on next render */ });
    }
});

// Debug: log if beforeinstallprompt did NOT fire after 5s (helps diagnose install issues)
setTimeout(() => {
    if (!window.vananPWA.deferredPrompt && !window.vananPWA.isInstalled) {
        console.log('[PWA] beforeinstallprompt did NOT fire after 5s — possible causes:');
        console.log('[PWA]   1. Chrome suppressed prompt (user dismissed too many times)');
        console.log('[PWA]   2. App already installed (check matchMedia standalone)');
        console.log('[PWA]   3. Engagement heuristic not met (visit + interact more)');
        console.log('[PWA]   4. Chrome version too old (need Chrome 70+)');
        console.log('[PWA] Fix: tap "Cài app" once → native prompt auto-fires on the next visit (no data clearing needed)');
    }
}, 5000);

window.addEventListener('appinstalled', () => {
    window.vananPWA.isInstalled = true;
    console.log('[PWA] appinstalled fired (immediate listener)');
    // Definitive install-success signal — fires for EVERY install path
    // (native prompt, browser menu, auto-prompt). Replaces the "đang cài" toast.
    window.vananPWA._showInstallStatusToast('success');
    if (window.vananPWA.dotNetRef) {
        window.vananPWA.dotNetRef.invokeMethodAsync('HandleInstallStateChanged', true);
    }
});

// Initialize PWA on page load
document.addEventListener('DOMContentLoaded', () => {
    // Check install status
    window.vananPWA.checkInstallStatus();
    
    // Setup network status indicator
    if (!navigator.onLine) {
        document.body.classList.add('offline');
    }
});

// CC-W4: haversine distance (meters) cho geofence check-in.
function vananCheckInDist(lat1, lng1, lat2, lng2) {
    var R = 6371000, rad = Math.PI / 180;
    var dLat = (lat2 - lat1) * rad, dLng = (lng2 - lng1) * rad;
    var a = Math.sin(dLat / 2) * Math.sin(dLat / 2)
        + Math.cos(lat1 * rad) * Math.cos(lat2 * rad) * Math.sin(dLng / 2) * Math.sin(dLng / 2);
    return 2 * R * Math.asin(Math.sqrt(a));
}
