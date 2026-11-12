// Blazor collocated ES module. All listeners are scoped to one component root.
const instances = new WeakMap();
const navigationGuards = new WeakMap();
export { loadSession, saveSession } from '/js/atlas-session.js?v=2';

export function setExpanded(root, expanded) {
    const state = navigationGuards.get(root);
    if (!state) return;
    if (expanded && !state.scrollLock) {
        state.scrollLock = { html: document.documentElement.style.overflow, body: document.body.style.overflow };
        document.documentElement.style.overflow = 'hidden';
        document.body.style.overflow = 'hidden';
        state.background = [];
        let current = root;
        while (current.parentElement && current.parentElement !== document.documentElement) {
            const parent = current.parentElement;
            for (const sibling of parent.children) {
                if (sibling !== current && 'inert' in sibling) {
                    state.background.push({ element: sibling, inert: sibling.inert });
                    sibling.inert = true;
                }
            }
            if (parent === document.body) break;
            current = parent;
        }
    } else if (!expanded && state.scrollLock) {
        document.documentElement.style.overflow = state.scrollLock.html;
        document.body.style.overflow = state.scrollLock.body;
        for (const item of state.background ?? []) item.element.inert = item.inert;
        state.background = [];
        state.scrollLock = null;
    }
    requestAnimationFrame(() => root.querySelector('[data-expand-toggle]')?.focus({ preventScroll: true }));
}

function nearBottom(transcript) {
    return transcript.scrollHeight - transcript.clientHeight - transcript.scrollTop < 96;
}

function resizeComposer(state) {
    const textarea = state.root.querySelector('textarea');
    if (!textarea) return;
    textarea.style.height = 'auto';
    const height = Math.min(180, Math.max(44, textarea.scrollHeight));
    textarea.style.height = `${height}px`;
    textarea.style.overflowY = textarea.scrollHeight > 180 ? 'auto' : 'hidden';
}

function updateScrollButton(state) {
    const button = state.root.querySelector('[data-scroll-bottom]');
    if (button) button.hidden = nearBottom(state.transcript);
}

function scrollToBottom(state, smooth = false) {
    state.transcript.scrollTo({
        top: state.transcript.scrollHeight,
        behavior: smooth && !window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'smooth' : 'auto'
    });
    state.stickToBottom = true;
    updateScrollButton(state);
}

export function init(root) {
    if (!root) return;
    if (!navigationGuards.has(root)) {
        // Back/Forward can restore the old account label and circuit from a browser snapshot.
        // Fetch a fresh page using the current authentication cookie before reusing Atlas.
        const onPageShow = event => {
            if (event.persisted && root.isConnected) window.location.reload();
        };
        const viewport = window.visualViewport;
        const onViewportChange = () => {
            root.style.setProperty('--atlas-viewport-height', `${viewport.height}px`);
        };
        window.addEventListener('pageshow', onPageShow);
        if (viewport) {
            viewport.addEventListener('resize', onViewportChange);
            onViewportChange();
        }
        navigationGuards.set(root, { onPageShow, viewport, onViewportChange });
    }
    if (instances.has(root)) return;
    const transcript = root.querySelector('[data-chat-transcript]');
    const textarea = root.querySelector('textarea');
    if (!transcript || !textarea) return;
    const state = { root, transcript, stickToBottom: nearBottom(transcript), frame: 0 };
    const schedule = () => {
        cancelAnimationFrame(state.frame);
        state.frame = requestAnimationFrame(() => {
            resizeComposer(state);
            if (state.stickToBottom) scrollToBottom(state);
            updateScrollButton(state);
        });
    };
    state.onInput = () => resizeComposer(state);
    state.onKeyDown = event => {
        // Shift+Enter inserts a newline. Ignore IME composition and modifier keys.
        if (event.key !== 'Enter' || event.shiftKey || event.ctrlKey || event.metaKey || event.altKey || event.isComposing || event.keyCode === 229) return;
        event.preventDefault();
        const button = root.querySelector('[data-chat-send]');
        const form = root.querySelector('form.atlas-composer');
        if (textarea.disabled || !textarea.value.trim() || !button || button.disabled || !form) return;
        form.requestSubmit(button);
    };
    state.onScroll = () => {
        state.stickToBottom = nearBottom(transcript);
        updateScrollButton(state);
    };
    state.onJump = () => scrollToBottom(state, true);
    textarea.addEventListener('input', state.onInput);
    textarea.addEventListener('keydown', state.onKeyDown);
    transcript.addEventListener('scroll', state.onScroll, { passive: true });
    state.jumpButton = root.querySelector('[data-scroll-bottom]');
    state.jumpButton?.addEventListener('click', state.onJump);
    state.observer = new MutationObserver(schedule);
    state.observer.observe(transcript, { childList: true, subtree: true, characterData: true });
    state.resizeObserver = new ResizeObserver(schedule);
    state.resizeObserver.observe(transcript);
    instances.set(root, state);
    resizeComposer(state);
    updateScrollButton(state);
}

export function sync(root, forceScroll = false) {
    const state = instances.get(root);
    if (!state) return;
    cancelAnimationFrame(state.frame);
    state.frame = requestAnimationFrame(() => {
        resizeComposer(state);
        if (forceScroll || state.stickToBottom) scrollToBottom(state);
        updateScrollButton(state);
    });
}

export function focusComposer(root) {
    const state = instances.get(root);
    if (!state) return;
    state.frame = requestAnimationFrame(() => {
        resizeComposer(state);
        const textarea = root.querySelector('textarea');
        if (!textarea || textarea.disabled) return;
        textarea.focus({ preventScroll: true });
        const placeholder = textarea.value.indexOf('project name');
        textarea.setSelectionRange(
            placeholder >= 0 ? placeholder : textarea.value.length,
            placeholder >= 0 ? placeholder + 'project name'.length : textarea.value.length);
    });
}

export function focusHistory(root, open) {
    root.querySelector('[data-history-toggle]')
        ?.focus({ preventScroll: true });
}

export async function copyText(text) {
    try {
        if (!navigator.clipboard?.writeText) return false;
        await navigator.clipboard.writeText(text);
        return true;
    } catch {
        return false;
    }
}

export function dispose(root) {
    const guard = navigationGuards.get(root);
    if (guard) {
        setExpanded(root, false);
        window.removeEventListener('pageshow', guard.onPageShow);
        guard.viewport?.removeEventListener('resize', guard.onViewportChange);
        navigationGuards.delete(root);
    }
    const state = instances.get(root);
    if (!state) return;
    cancelAnimationFrame(state.frame);
    state.observer.disconnect();
    state.resizeObserver.disconnect();
    const textarea = root.querySelector('textarea');
    textarea?.removeEventListener('input', state.onInput);
    textarea?.removeEventListener('keydown', state.onKeyDown);
    state.transcript.removeEventListener('scroll', state.onScroll);
    state.jumpButton?.removeEventListener('click', state.onJump);
    instances.delete(root);
}
