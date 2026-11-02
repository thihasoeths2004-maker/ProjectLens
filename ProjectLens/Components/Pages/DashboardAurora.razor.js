// Four CSS transforms do the motion. JS only reacts to visibility/preference changes.
const registrations = new Map();
let nextId = 0;

export function observe(anchor) {
    const cards = [...(anchor?.closest('.dashboard-kpis')?.querySelectorAll('.dashboard-kpi') ?? [])];
    if (!cards.length) return 0;

    const visible = new Set();
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce), (prefers-reduced-transparency: reduce)');
    const update = () => {
        for (const card of cards) {
            const state = !document.hidden && !reduced.matches && visible.has(card) ? 'running' : 'paused';
            if (card.dataset.auroraMotion !== state) card.dataset.auroraMotion = state;
        }
    };
    // Unsupported observers retain the static design rather than animating off-screen.
    const observer = typeof IntersectionObserver === 'function' ? new IntersectionObserver(entries => {
        for (const entry of entries) {
            if (entry.isIntersecting) visible.add(entry.target);
            else visible.delete(entry.target);
        }
        update();
    }) : null;

    cards.forEach(card => observer?.observe(card));
    document.addEventListener('visibilitychange', update);
    reduced.addEventListener('change', update);
    update();

    const id = ++nextId;
    registrations.set(id, () => {
        observer?.disconnect();
        document.removeEventListener('visibilitychange', update);
        reduced.removeEventListener('change', update);
        cards.forEach(card => delete card.dataset.auroraMotion);
    });
    return id;
}

export function release(id) {
    registrations.get(id)?.();
    registrations.delete(id);
}
