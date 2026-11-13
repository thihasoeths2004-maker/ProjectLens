// ProjectList.razor.js
// - Slash focuses search
// - Scroll reveal animations
// - Animated stat counters

let root = null;
let keyHandler = null;
let observer = null;
let cleanups = [];


export function init(element) {
    dispose();

    root = element;

    if (!root) return;

    setupSearchShortcut(root);
    setupReveal(root);
    setupCounters(root);
    setupGridHeight(root);
}

function setupGridHeight(element) {
    const main = element.closest("main");
    const grid = element.querySelector(".project-list-grid");
    if (!main || !grid) return;

    let frame = 0;
    const schedule = () => {
        if (frame) return;
        frame = requestAnimationFrame(() => {
            frame = 0;
            const contentPadding = parseFloat(getComputedStyle(element.parentElement).paddingBottom);
            // Measure in main's scroll coordinates so scrolling cannot change the target height.
            const page = element.getBoundingClientRect();
            const gridBounds = grid.getBoundingClientRect();
            const spaceOutsideGrid = page.bottom - gridBounds.height
                - main.getBoundingClientRect().top - main.clientTop + main.scrollTop;
            const height = Math.max(0, Math.floor(main.clientHeight - contentPadding - spaceOutsideGrid));
            grid.style.setProperty("--project-list-grid-height", `${height}px`);

            const panel = grid.querySelector(".project-search-empty .project-empty-state");
            const data = panel?.closest(".rz-data-grid-data");
            if (!data) return;

            const panelTop = panel.getBoundingClientRect().top
                - data.getBoundingClientRect().top - data.clientTop + data.scrollTop;
            const cellPadding = parseFloat(getComputedStyle(panel.closest("td")).paddingBottom);
            const panelHeight = Math.max(0, Math.floor(data.clientHeight - panelTop - cellPadding));
            panel.style.setProperty("--project-search-empty-height", `${panelHeight}px`);
        });
    };

    const resizeObserver = new ResizeObserver(schedule);
    resizeObserver.observe(main);
    resizeObserver.observe(element);

    const mutationObserver = new MutationObserver(schedule);
    mutationObserver.observe(element, { childList: true, subtree: true });
    schedule();

    cleanups.push(() => {
        cancelAnimationFrame(frame);
        resizeObserver.disconnect();
        mutationObserver.disconnect();
    });
}


/* =========================================================
   Search shortcut
   Press "/" to focus the project search
   ========================================================= */

function setupSearchShortcut(root) {

    keyHandler = (event) => {

        if (
            event.key !== '/' ||
            event.altKey ||
            event.ctrlKey ||
            event.metaKey
        ) {
            return;
        }

        const target = event.target;

        if (
            target instanceof HTMLElement &&
            (
                target.isContentEditable ||
                target.closest(
                    'input, textarea, select, [contenteditable="true"]'
                )
            )
        ) {
            return;
        }

        const search =
            root?.querySelector('.holiday-search input');

        if (search) {
            event.preventDefault();
            search.focus();
        }
    };

    document.addEventListener('keydown', keyHandler);
}


/* =========================================================
   Scroll reveal animation
   ========================================================= */

function setupReveal(root) {

    const items = root.querySelectorAll('.reveal');

    if (!items.length) return;


    // Fallback for browsers without IntersectionObserver
    if (!('IntersectionObserver' in window)) {

        items.forEach(el => {
            el.classList.add('is-in');
        });

        return;
    }


    observer = new IntersectionObserver(
        (entries, obs) => {

            entries.forEach(entry => {

                if (!entry.isIntersecting) return;

                entry.target.classList.add('is-in');

                obs.unobserve(entry.target);
            });

        },
        {
            threshold: 0.08,
            rootMargin: '0px 0px -40px 0px'
        }
    );


    items.forEach(el => {

        if (!el.classList.contains('is-in')) {
            observer.observe(el);
        }

    });
}


/* =========================================================
   Animated stat counters
   Looks for:

   .pcf-stat__value[data-count]

   Example:
   <span class="pcf-stat__value" data-count="25">0</span>

   If your ProjectList uses a different class, change the
   selector below.
   ========================================================= */

function setupCounters(root) {

    root
        .querySelectorAll('.pcf-stat__value[data-count]')
        .forEach(el => {

            const target =
                parseInt(el.dataset.count || '0', 10);


            // Don't animate the same counter twice
            if (
                el.dataset.animated === String(target)
            ) {
                return;
            }

            el.dataset.animated = String(target);


            // Respect accessibility setting
            if (
                window.matchMedia(
                    '(prefers-reduced-motion: reduce)'
                ).matches ||
                target === 0
            ) {
                el.textContent = String(target);
                return;
            }


            const duration = 650;
            const start = performance.now();


            const step = (now) => {

                const progress =
                    Math.min(
                        (now - start) / duration,
                        1
                    );


                // Ease-out cubic
                const eased =
                    1 - Math.pow(1 - progress, 3);


                el.textContent =
                    String(
                        Math.round(target * eased)
                    );


                if (progress < 1) {
                    requestAnimationFrame(step);
                }

            };


            requestAnimationFrame(step);

        });
}


/* =========================================================
   Dispose
   ========================================================= */

export function dispose() {

    if (observer) {
        observer.disconnect();
        observer = null;
    }


    if (keyHandler) {
        document.removeEventListener(
            'keydown',
            keyHandler
        );

        keyHandler = null;
    }


    cleanups.forEach(fn => {

        try {
            fn();
        }
        catch {
            // noop
        }

    });

    cleanups = [];

    root = null;
}
