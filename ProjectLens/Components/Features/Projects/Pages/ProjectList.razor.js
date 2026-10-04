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
            root?.querySelector('.project-list__search input');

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