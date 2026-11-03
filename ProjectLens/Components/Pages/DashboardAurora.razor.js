// Four CSS transforms do the motion. JS only reacts to visibility/preference changes.
const registrations = new Map();
const anchors = new WeakMap();
let nextId = 0;

export function observe(anchor) {
    const group = anchor?.closest('.dashboard-kpis');
    // Interop may arrive after navigation has already removed the component.
    if (!anchor?.isConnected || !group?.isConnected || !document.body ||
        typeof MutationObserver !== 'function') return 0;
    if (anchors.has(anchor)) return anchors.get(anchor);
    const cards = [...group.querySelectorAll('.dashboard-kpi')];
    if (!cards.length) return 0;

    const id = ++nextId;
    let active = true;
    const visible = new Set();
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce), (prefers-reduced-transparency: reduce)');
    const update = () => {
        if (!active) return;
        for (const card of cards) {
            const state = !document.hidden && !reduced.matches && visible.has(card) ? 'running' : 'paused';
            if (card.dataset.auroraMotion !== state) card.dataset.auroraMotion = state;
        }
    };
    // Unsupported observers retain the static design rather than animating off-screen.
    const observer = typeof IntersectionObserver === 'function' ? new IntersectionObserver(entries => {
        if (!active) return;
        for (const entry of entries) {
            if (entry.isIntersecting) visible.add(entry.target);
            else visible.delete(entry.target);
        }
        update();
    }) : null;

    // Observing the body also catches removal of any ancestor of the KPI group.
    const removal = new MutationObserver(() => {
        if (!anchor.isConnected || !group.isConnected || !group.contains(anchor) ||
            cards.some(card => !group.contains(card))) release(id);
    });
    registrations.set(id, () => {
        active = false;
        removal.disconnect();
        observer?.disconnect();
        document.removeEventListener('visibilitychange', update);
        reduced.removeEventListener('change', update);
        cards.forEach(card => delete card.dataset.auroraMotion);
        visible.clear();
        anchors.delete(anchor);
    });
    anchors.set(anchor, id);
    removal.observe(document.body, { childList: true, subtree: true });
    cards.forEach(card => observer?.observe(card));
    document.addEventListener('visibilitychange', update);
    reduced.addEventListener('change', update);
    update();
    return id;
}

export function release(id) {
    const cleanup = registrations.get(id);
    registrations.delete(id);
    cleanup?.();
}
