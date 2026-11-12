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

export function initializeOtp(root) {
    const digitsFor = input => [...input.closest('.recovery-otp-group').querySelectorAll('[data-otp-digit]')];
    const distribute = (input, text) => {
        const digits = digitsFor(input);
        const start = digits.indexOf(input);
        const values = text.replace(/[^0-9]/g, '').slice(0, digits.length - start);
        if (!values) { input.value = ''; return; }
        [...values].forEach((value, offset) => { digits[start + offset].value = value; });
        digits[Math.min(start + values.length, digits.length - 1)].focus();
    };
    root.addEventListener('input', event => {
        if (event.target.matches('[data-otp-digit]') && event.target.value)
            distribute(event.target, event.target.value);
    });
    root.addEventListener('paste', event => {
        if (!event.target.matches('[data-otp-digit]') || event.target.readOnly) return;
        event.preventDefault();
        distribute(event.target, event.clipboardData.getData('text'));
    });
    root.addEventListener('keydown', event => {
        if (!event.target.matches('[data-otp-digit]')) return;
        const digits = digitsFor(event.target);
        const index = digits.indexOf(event.target);
        if (event.key === 'Backspace' && !event.target.value && index > 0) {
            event.preventDefault(); digits[index - 1].value = ''; digits[index - 1].focus();
        } else if (event.key === 'ArrowLeft' && index > 0) {
            event.preventDefault(); digits[index - 1].focus();
        } else if (event.key === 'ArrowRight' && index < digits.length - 1) {
            event.preventDefault(); digits[index + 1].focus();
        }
    });
}

export async function submit(form, action) {
    if (!['start', 'resend', 'verify', 'reset'].includes(action) || !(form instanceof HTMLFormElement))
        return { code: 'connection-error' };
    if (!form.reportValidity()) return { code: 'native-validation' };
    const otpDigits = action === 'verify' ? [...form.querySelectorAll('[data-otp-digit]')] : [];
    if (action === 'verify' && (otpDigits.length !== 6 || otpDigits.some(input => !/^[0-9]$/.test(input.value))))
        return { code: 'native-validation' };
    const body = new URLSearchParams();
    for (const [name, value] of new FormData(form)) if (typeof value === 'string') body.append(name, value);
    if (action === 'verify') body.append('otp', otpDigits.map(input => input.value).join(''));
    // Passwords and OTPs travel directly over HTTP, never through component state or SignalR.
    const result = await request(action, body);
    for (const input of form.querySelectorAll('[data-otp-digit], input[autocomplete="new-password"]')) input.value = '';
    return result;
}

export function focus(root, id) {
    root?.querySelector(`#${CSS.escape(id)}`)?.focus({ preventScroll: false });
}
