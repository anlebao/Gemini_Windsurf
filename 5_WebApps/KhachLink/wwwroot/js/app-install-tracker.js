// CC-S4 (Sprint 4): App-install attribution tracker.
// Listens for PWA 'appinstalled' event + manual trigger.
// On install: reads referralCode from localStorage + POST to Gateway /api/community/app-install/attributed.

window.vananAppInstall = {
    // Initialize — register event listeners
    init: function () {
        // Listen for PWA install event
        window.addEventListener('appinstalled', function (event) {
            console.log('[vananAppInstall] PWA installed — attributing...');
            window.vananAppInstall.attribute();
        });

        // Also listen for beforeinstallprompt to know install is available
        window.addEventListener('beforeinstallprompt', function (event) {
            console.log('[vananAppInstall] Install prompt available');
            window.vananAppInstall._deferredPrompt = event;
        });

        console.log('[vananAppInstall] Initialized — listening for appinstalled event');
    },

    // Attribute the install to a salesman via referral code
    attribute: function () {
        var referralCode = localStorage.getItem('vanan_referral_code');
        if (!referralCode) {
            console.log('[vananAppInstall] No referral code in localStorage — skipping attribution');
            return;
        }

        var customerToken = localStorage.getItem('customerToken') || localStorage.getItem('customer_token');
        if (!customerToken) {
            console.log('[vananAppInstall] No customer token — cannot attribute');
            return;
        }

        // Collect fingerprint if available
        var fingerprintHash = null;
        var fingerprintSignals = null;
        if (window.fingerprint && typeof window.fingerprint.collect === 'function') {
            try {
                var fp = window.fingerprint.collect();
                fingerprintHash = fp.hash || null;
                fingerprintSignals = JSON.stringify(fp.signals || {});
            } catch (e) {
                console.warn('[vananAppInstall] Fingerprint collection failed:', e);
            }
        }

        // Get device token from localStorage or generate
        var deviceToken = localStorage.getItem('vanan_device_token') || null;

        var body = {
            referralCode: referralCode,
            fingerprintHash: fingerprintHash,
            fingerprintSignals: fingerprintSignals,
            deviceToken: deviceToken
        };

        // Determine Gateway base URL
        var gatewayUrl = window.vananAppInstall._getGatewayUrl();

        fetch(gatewayUrl + '/api/community/app-install/attributed', {
            method: 'POST',
            headers: {
                'Content-Type': 'application/json',
                'X-Customer-Token': customerToken
            },
            body: JSON.stringify(body)
        }).then(function (resp) {
            if (resp.ok) {
                console.log('[vananAppInstall] Attribution successful');
                localStorage.removeItem('vanan_referral_code');
            } else if (resp.status === 409) {
                console.log('[vananAppInstall] Already attributed — clearing referral code');
                localStorage.removeItem('vanan_referral_code');
            } else {
                console.warn('[vananAppInstall] Attribution failed:', resp.status);
            }
        }).catch(function (err) {
            console.error('[vananAppInstall] Attribution error:', err);
        });
    },

    // Save referral code — composite "{code}|{productShort}" (scanned QR) or a bare
    // salesman code from a storefront share link (?ref=CODE, PU5). Bare codes are
    // resolved to a composite server-side at checkout.
    saveReferralCode: function (compositeCode) {
        if (!compositeCode) return false;
        if (compositeCode.indexOf('|') === -1 && !/^[A-Za-z0-9_-]{4,30}$/.test(compositeCode)) return false;
        localStorage.setItem('vanan_referral_code', compositeCode);
        console.log('[vananAppInstall] Saved referral code:', compositeCode);
        return true;
    },

    // Get saved referral code (for UI display)
    getReferralCode: function () {
        return localStorage.getItem('vanan_referral_code') || null;
    },

    // Clear referral code
    clearReferralCode: function () {
        localStorage.removeItem('vanan_referral_code');
    },

    // Determine Gateway URL from current host (dynamic — supports api2, api3, api4...)
    // Rule: subdomain number suffix maps 1:1 to Gateway (diemthuong2 → api2, app3 → api3)
    // No suffix = Oracle VPS (diemthuong → api)
    _getGatewayUrl: function () {
        var host = window.location.hostname;
        var match = host.match(/^([a-z]+)(\d*)\.khachvip\.online$/);
        if (match) {
            var suffix = match[2] || '';  // '' for Oracle, '2'/'3'/'4' for GCP
            return 'https://api' + suffix + '.khachvip.online';
        }
        return 'https://localhost:5001'; // dev fallback
    },

    _deferredPrompt: null
};

// Auto-init on script load
window.vananAppInstall.init();
