// ProjectDetail.razor.js — scroll reveals, animated counters, sliding tab indicator

let observer = null;
let tabsEl = null;
let onResize = null;

function animateCount(el) {
    const target = Number(el.dataset.count || 0);
    if (!target) { el.textContent = '0'; return; }

    const duration = 900;
    const start = performance.now();

    const step = (now) => {
        const t = Math.min((now - start) / duration, 1);
        const eased = 1 - Math.pow(1 - t, 3);
        el.textContent = Math.round(target * eased).toString();
        if (t < 1) requestAnimationFrame(step);
    };

    requestAnimationFrame(step);
}

function moveInk() {
    if (!tabsEl) return;
    const ink = tabsEl.querySelector('.pd-tabs__ink');
    const active = tabsEl.querySelector('.pd-tab.active');
    if (!ink || !active) return;

    ink.style.width = `${active.offsetWidth}px`;
    ink.style.transform = `translateX(${active.offsetLeft}px)`;
}

export function init(root) {
    if (!root) return;

    // 1. Scroll reveals
    if (observer) observer.disconnect();
    observer = new IntersectionObserver((entries) => {
        entries.forEach((entry) => {
            if (!entry.isIntersecting) return;
            entry.target.classList.add('is-visible');
            entry.target.querySelectorAll('[data-count]').forEach(animateCount);
            observer.unobserve(entry.target);
        });
    }, { threshold: 0.15 });

    root.querySelectorAll('.reveal').forEach((el) => observer.observe(el));

    // Counters outside reveal wrappers (e.g. hero ring)
    root.querySelectorAll('.pd-ring [data-count]').forEach(animateCount);

    // 2. Sliding tab indicator
    tabsEl = root.querySelector('.pd-tabs');
    if (tabsEl) {
        requestAnimationFrame(moveInk);
        tabsEl.addEventListener('click', () => requestAnimationFrame(moveInk));
        tabsEl.addEventListener('scroll', moveInk, { passive: true });

        onResize = () => moveInk();
        window.addEventListener('resize', onResize);
    }
}

export function dispose() {
    if (observer) { observer.disconnect(); observer = null; }
    if (onResize) { window.removeEventListener('resize', onResize); onResize = null; }
    tabsEl = null;
}
