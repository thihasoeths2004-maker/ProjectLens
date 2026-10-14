const allowedCodes = new Set([
    'email', 'verify', 'reset', 'expired', 'requested', 'verified', 'unavailable',
    'company-email-required', 'email-not-registered', 'invalid-or-expired-code', 'invalid-or-expired-session',
    'password-rules', 'confirmation', 'form-expired', 'invalid-form', 'rate-limit'
]);

async function request(action, body) {
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), 25000);
    try {
        const url = new URL(`auth/recovery/${action}`, document.baseURI);
        if (url.origin !== window.location.origin) throw new Error('Invalid recovery origin');
        const response = await fetch(url, {
            method: body ? 'POST' : 'GET', credentials: 'same-origin', cache: 'no-store',
            headers: { Accept: 'application/json' }, body, signal: controller.signal,
            redirect: 'error', referrerPolicy: 'no-referrer'
        });
        const data = await response.json();
        return {
            code: allowedCodes.has(data.code) ? data.code : 'connection-error',
            expiresAtUtc: typeof data.expiresAtUtc === 'string' ? data.expiresAtUtc : null,
            retryAfterSeconds: Math.max(0, Math.min(900, Number(response.headers.get('Retry-After')) || 0))
        };
    } catch {
        return { code: 'connection-error', expiresAtUtc: null, retryAfterSeconds: 0 };
    } finally {
        clearTimeout(timeout);
    }
}

export function getState() { return request('state'); }

export async function submit(form, action) {
    if (!['start', 'resend', 'verify', 'reset'].includes(action) || !(form instanceof HTMLFormElement))
        return { code: 'connection-error' };
    if (!form.reportValidity()) return { code: 'native-validation' };
    const body = new URLSearchParams();
    for (const [name, value] of new FormData(form)) if (typeof value === 'string') body.append(name, value);
    // Passwords and OTPs travel directly over HTTP, never through component state or SignalR.
    const result = await request(action, body);
    for (const input of form.querySelectorAll('input[name="otp"], input[autocomplete="new-password"]')) input.value = '';
    return result;
}

export function focus(root, id) {
    root?.querySelector(`#${CSS.escape(id)}`)?.focus({ preventScroll: false });
}
