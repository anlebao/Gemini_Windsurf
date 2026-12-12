// DIR-QR (task_dir_qr_scan.md §3.2): lazy-load chain cho QR scanner.
// ES module — Blazor import() on-demand; KHÔNG đăng ký global script tag.
// Chain: qr-scanner.js (~8KB) → BarcodeDetector native (0 lib) → jsQR (267KB) → html5-qrcode (375KB).
const SRC = {
    core: './js/qr-scanner.js',
    jsqr: './js/lib/qr/jsQR.js',
    html5: './js/lib/qr/html5-qrcode.min.js'
};

function inject(src) {
    return new Promise((resolve, reject) => {
        const s = document.createElement('script');
        s.src = src;
        s.onload = resolve;
        s.onerror = () => reject(new Error('Failed to load ' + src));
        document.head.appendChild(s);
    });
}

// Ensure scanner globals available. Idempotent — gọi nhiều lần an toàn.
export async function ensure() {
    if (typeof window.startQRScanner === 'undefined') {
        await inject(SRC.core);
    }
    // Chrome/Edge: BarcodeDetector native → không cần lib nào (0 byte).
    if ('BarcodeDetector' in window) return;
    // iOS/Safari + browser cũ: jsQR fallback.
    if (typeof jsQR === 'undefined') {
        try { await inject(SRC.jsqr); } catch (e) { console.warn('jsQR load failed:', e); }
    }
    // Fallback cuối: html5-qrcode (chỉ khi jsQR cũng không load được).
    if (typeof jsQR === 'undefined' && typeof Html5Qrcode === 'undefined') {
        try { await inject(SRC.html5); } catch (e) { console.warn('html5-qrcode load failed:', e); }
    }
}
