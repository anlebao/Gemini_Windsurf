// F3: Guard device token storage — AES-GCM với key derive từ PIN (PBKDF2).
// Token KHÔNG lưu plaintext; localStorage chỉ chứa {salt, iv, cipher}.
window.vananGuardAuth = {
    _key: 'guard_device_token_v1',

    hasToken() {
        return !!localStorage.getItem(this._key);
    },

    async save(token, pin) {
        const salt = crypto.getRandomValues(new Uint8Array(16));
        const iv = crypto.getRandomValues(new Uint8Array(12));
        const key = await this._derive(pin, salt);
        const cipher = await crypto.subtle.encrypt(
            { name: 'AES-GCM', iv },
            key,
            new TextEncoder().encode(token));

        localStorage.setItem(this._key, JSON.stringify({
            salt: this._b64(salt),
            iv: this._b64(iv),
            data: this._b64(new Uint8Array(cipher))
        }));
    },

    async load(pin) {
        const raw = localStorage.getItem(this._key);
        if (!raw) return null;

        try {
            const payload = JSON.parse(raw);
            const key = await this._derive(pin, this._fromB64(payload.salt));
            const plain = await crypto.subtle.decrypt(
                { name: 'AES-GCM', iv: this._fromB64(payload.iv) },
                key,
                this._fromB64(payload.data));
            return new TextDecoder().decode(plain);
        } catch {
            return null;
        }
    },

    clear() {
        localStorage.removeItem(this._key);
    },

    async _derive(pin, salt) {
        const base = await crypto.subtle.importKey(
            'raw',
            new TextEncoder().encode(pin),
            'PBKDF2',
            false,
            ['deriveKey']);

        return crypto.subtle.deriveKey(
            { name: 'PBKDF2', salt, iterations: 100000, hash: 'SHA-256' },
            base,
            { name: 'AES-GCM', length: 256 },
            false,
            ['encrypt', 'decrypt']);
    },

    _b64(bytes) {
        return btoa(String.fromCharCode.apply(null, bytes));
    },

    _fromB64(value) {
        return Uint8Array.from(atob(value), c => c.charCodeAt(0));
    }
};
