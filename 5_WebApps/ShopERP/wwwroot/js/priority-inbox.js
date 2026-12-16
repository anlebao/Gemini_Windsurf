// PR2B (task card §4.2): staff push subscription helpers for /priority/inbox.
// Explicit toggle only — no auto-prompt. Returns the raw PushSubscription JSON
// (endpoint + keys) which ShopERP stores encrypted server-side.
window.vananPriorityPush = (function () {
  function b64ToUint8(base64) {
    const padding = '='.repeat((4 - (base64.length % 4)) % 4);
    const b64 = (base64 + padding).replace(/-/g, '+').replace(/_/g, '/');
    const raw = atob(b64);
    const out = new Uint8Array(raw.length);
    for (let i = 0; i < raw.length; i++) out[i] = raw.charCodeAt(i);
    return out;
  }

  async function reg() {
    if (!('serviceWorker' in navigator) || !('PushManager' in window)) return null;
    return await navigator.serviceWorker.ready;
  }

  return {
    isSubscribed: async function () {
      try {
        const r = await reg();
        if (!r) return false;
        return !!(await r.pushManager.getSubscription());
      } catch (e) { return false; }
    },

    subscribe: async function (vapidPublicKey) {
      try {
        const r = await reg();
        if (!r) return null;
        const perm = await Notification.requestPermission();
        if (perm !== 'granted') return null;
        let sub = await r.pushManager.getSubscription();
        if (!sub) {
          sub = await r.pushManager.subscribe({
            userVisibleOnly: true,
            applicationServerKey: vapidPublicKey ? b64ToUint8(vapidPublicKey) : undefined
          });
        }
        return JSON.stringify(sub.toJSON ? sub.toJSON() : sub);
      } catch (e) { return null; }
    },

    unsubscribe: async function () {
      try {
        const r = await reg();
        if (!r) return null;
        const sub = await r.pushManager.getSubscription();
        if (!sub) return null;
        const endpoint = sub.endpoint;
        await sub.unsubscribe();
        return endpoint;
      } catch (e) { return null; }
    }
  };
})();
