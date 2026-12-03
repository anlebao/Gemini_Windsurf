// F4: render QR local (Kazuhiko Arase qrcode.js) — không cần server.
window.vananGuardQr = {
    render(elementId, text, size) {
        const element = document.getElementById(elementId);
        if (!element) return false;

        element.innerHTML = '';
        if (!text) return false;

        const qr = qrcode(0, 'M');
        qr.addData(text);
        qr.make();

        const target = size || 220;
        const cell = Math.max(2, Math.floor(target / qr.getModuleCount()));
        element.innerHTML = qr.createImgTag(cell, 8);

        const img = element.querySelector('img');
        if (img) {
            img.style.width = target + 'px';
            img.style.height = target + 'px';
            img.alt = 'QR vé giữ xe';
        }

        return true;
    }
};
