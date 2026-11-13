const prefix = 'projectlens.atlas.v1:';
const logoutSignal = 'projectlens.atlas.logout';
const maxBytes = 5 * 1024 * 1024;
let signedOut = false;

export function clearAtlasSessions(broadcast = true) {
    signedOut = true;
    try {
        for (let i = sessionStorage.length - 1; i >= 0; i--) {
            const key = sessionStorage.key(i);
            if (key?.startsWith(prefix)) sessionStorage.removeItem(key);
        }
    } catch { }
    if (broadcast) {
        try { localStorage.setItem(logoutSignal, crypto.randomUUID()); } catch { }
    }
}

function pruneOtherSessions(key) {
    for (let i = sessionStorage.length - 1; i >= 0; i--) {
        const other = sessionStorage.key(i);
        if (other?.startsWith(prefix) && other !== key) sessionStorage.removeItem(other);
    }
}

export function loadSession(key) {
    // InvokeAsync<IJSStreamReference> wraps this raw Blob automatically.
    // Do NOT call DotNet.createJSStreamReference here: that would double-wrap it.
    // A raw JSON-null Blob also handles a first visit without returning a null
    // JS value, which cannot itself be converted to a JS stream reference.
    const empty = () => new Blob(['null'], { type: 'application/json' });
    if (signedOut || !key?.startsWith(prefix)) return empty();
    try {
        pruneOtherSessions(key);
        const value = sessionStorage.getItem(key);
        if (!value) return empty();
        const blob = new Blob([value], { type: 'application/json' });
        if (blob.size > maxBytes) { sessionStorage.removeItem(key); return empty(); }
        // Streaming avoids SignalR's incoming message-size limit for large replies.
        return blob;
    } catch { return empty(); }
}

export async function saveSession(key, stream) {
    if (signedOut || !key?.startsWith(prefix)) return false;
    try {
        const bytes = await stream.arrayBuffer();
        if (signedOut || bytes.byteLength > maxBytes) return false;
        pruneOtherSessions(key);
        sessionStorage.setItem(key, new TextDecoder().decode(bytes));
        return true;
    } catch { return false; }
}

// Header loads this on every workspace page, including when logout happens away from Atlas.
document.addEventListener('submit', event => {
    const form = event.target;
    if (form instanceof HTMLFormElement && new URL(form.action, location.href).pathname === '/auth/logout')
        clearAtlasSessions();
}, true);
window.addEventListener('storage', event => {
    if (event.key === logoutSignal) clearAtlasSessions(false);
});
