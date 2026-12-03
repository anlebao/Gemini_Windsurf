// F4: IndexedDB cho GuardApp — lưu JSON string để tránh lệch serialization C#/JS.
// Stores: sessions (id, json), tokens (id, json), meta (key, value).
window.vananGuardDb = {
    _db: null,

    _open() {
        if (this._db) return Promise.resolve(this._db);

        return new Promise((resolve, reject) => {
            const request = indexedDB.open('VanAnGuard', 1);

            request.onupgradeneeded = event => {
                const db = event.target.result;
                if (!db.objectStoreNames.contains('sessions')) db.createObjectStore('sessions', { keyPath: 'id' });
                if (!db.objectStoreNames.contains('tokens')) db.createObjectStore('tokens', { keyPath: 'id' });
                if (!db.objectStoreNames.contains('meta')) db.createObjectStore('meta', { keyPath: 'key' });
            };

            request.onsuccess = event => {
                this._db = event.target.result;
                resolve(this._db);
            };

            request.onerror = event => reject(event.target.error);
        });
    },

    async _store(name, mode) {
        const db = await this._open();
        return db.transaction(name, mode).objectStore(name);
    },

    async putSession(id, json) {
        const store = await this._store('sessions', 'readwrite');
        return new Promise((resolve, reject) => {
            const request = store.put({ id, json });
            request.onsuccess = () => resolve(true);
            request.onerror = () => reject(request.error);
        });
    },

    async getSession(id) {
        const store = await this._store('sessions', 'readonly');
        return new Promise((resolve, reject) => {
            const request = store.get(id);
            request.onsuccess = () => resolve(request.result ? request.result.json : null);
            request.onerror = () => reject(request.error);
        });
    },

    async allSessions() {
        const store = await this._store('sessions', 'readonly');
        return new Promise((resolve, reject) => {
            const request = store.getAll();
            request.onsuccess = () => resolve((request.result || []).map(row => row.json));
            request.onerror = () => reject(request.error);
        });
    },

    async pendingSessions(max) {
        const all = await this.allSessions();

        return all
            .filter(json => {
                try {
                    return JSON.parse(json).syncStatus === 0;
                } catch {
                    return false;
                }
            })
            .sort((a, b) => {
                const left = JSON.parse(a).issuedAtLocal || '';
                const right = JSON.parse(b).issuedAtLocal || '';
                return left.localeCompare(right);
            })
            .slice(0, max);
    },

    async deleteSession(id) {
        const store = await this._store('sessions', 'readwrite');
        return new Promise((resolve, reject) => {
            const request = store.delete(id);
            request.onsuccess = () => resolve(true);
            request.onerror = () => reject(request.error);
        });
    },

    async putTokens(items) {
        const store = await this._store('tokens', 'readwrite');

        return new Promise((resolve, reject) => {
            if (!items || items.length === 0) {
                resolve(true);
                return;
            }

            let completed = 0;
            items.forEach(item => {
                const request = store.put(item);
                request.onsuccess = () => {
                    completed += 1;
                    if (completed === items.length) resolve(true);
                };
                request.onerror = () => reject(request.error);
            });
        });
    },

    async takeToken() {
        const db = await this._open();

        return new Promise((resolve, reject) => {
            const tx = db.transaction('tokens', 'readwrite');
            const store = tx.objectStore('tokens');
            let result = null;

            const request = store.getAll();
            request.onsuccess = () => {
                const first = (request.result || [])[0];
                if (!first) {
                    result = null;
                    return;
                }

                result = first.json;
                store.delete(first.id);
            };
            request.onerror = () => reject(request.error);

            tx.oncomplete = () => resolve(result);
            tx.onerror = () => reject(tx.error);
        });
    },

    async remaining() {
        const store = await this._store('tokens', 'readonly');
        return new Promise((resolve, reject) => {
            const request = store.count();
            request.onsuccess = () => resolve(request.result);
            request.onerror = () => reject(request.error);
        });
    },

    async clearAll() {
        const db = await this._open();

        return new Promise((resolve, reject) => {
            const tx = db.transaction(['sessions', 'tokens', 'meta'], 'readwrite');
            tx.objectStore('sessions').clear();
            tx.objectStore('tokens').clear();
            tx.objectStore('meta').clear();
            tx.oncomplete = () => resolve(true);
            tx.onerror = () => reject(tx.error);
        });
    }
};
